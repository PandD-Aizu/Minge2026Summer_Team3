using System;
using Controller;
using _Project.Scripts.Core;
using InventoryData;
using Quota;
using R3;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace SaveSettings
{
    /// <summary>進行、経済、ノルマを同じ保存時点で扱う</summary>
    public sealed class GameSaveCoordinator : IInitializable, IDisposable
    {
        private readonly SaveService _save;
        private readonly GameProgress _progress;
        private readonly TutorialController _tutorial;
        private readonly DayStartController _dayStart;
        private readonly Inventory _inventory;
        private readonly ConsumableEffects _effects;
        private readonly QuotaService _quota;
        private readonly QuotaData[] _quotaData;
        private readonly WeeklyRuleService _rules;
        private IDisposable _nightSubscription;
        private GameplaySaveData _loadedCurrent;
        private GameplaySaveData _weekStartState;
        private int _lastNightAutosaveDay = int.MinValue;
        private bool _hasQuota;
        private int _quotaWeek = -1;
        private float _quotaDeadline;
        private bool _initialized;
        private bool _disposed;

        public bool HasPlayableSave => _loadedCurrent != null;
        public bool HasWeekStartCheckpoint => _weekStartState != null;
        public event Action SessionReset;

        /// <summary>共有進行、経済、ノルマ、朝の通知と保存先を受け取る</summary>
        /// <param name="save">既存設定も保持するJSON保存サービス</param>
        /// <param name="progress">時刻、日付、本編開始日、物語フラグ</param>
        /// <param name="tutorial">チュートリアル段階と初回ノルマ進捗</param>
        /// <param name="dayStart">朝のラジオ確認状態</param>
        /// <param name="inventory">所持品、残高、強化</param>
        /// <param name="effects">消耗品の効果期限</param>
        /// <param name="quota">現在の週ノルマと進捗</param>
        /// <param name="quotaData">0番が練習、1番以降が本編週の設定</param>
        /// <example>GameLifetimeScopeでSingletonのEntryPointとして生成する</example>
        [Inject]
        public GameSaveCoordinator(SaveService save, GameProgress progress, TutorialController tutorial,
            DayStartController dayStart, Inventory inventory, ConsumableEffects effects,
            QuotaService quota, QuotaData[] quotaData, WeeklyRuleService rules = null)
        {
            _save = save;
            _progress = progress;
            _tutorial = tutorial;
            _dayStart = dayStart;
            _inventory = inventory;
            _effects = effects;
            _quota = quota;
            _quotaData = quotaData;
            _rules = rules;
        }

        /// <summary>起動時に保存済みの朝を復元し、以後の朝確認を自動保存へ接続する</summary>
        /// <example>Root Scopeの初期化時にVContainerが呼ぶ</example>
        public void Initialize()
        {
            if (_disposed || _initialized) return;
            _initialized = true;
            _dayStart.MorningConfirmed += SaveMorning;
            if (_rules != null) { _rules.SelectionConfirmed += SaveRules; _rules.ProgressChanged += SaveRules; }

            var data = _save.LoadSaveData();
            if (data == null)
            {
                if (_save.Exists) Debug.LogError("セーブを読み込めないため続きからを無効にした");
            }
            else
            {
                _weekStartState = data.hasWeekStart ? Clone(data.weekStart) : null;
                if (data.hasGameplay && data.gameplay != null)
                {
                    if (!TryApplySnapshot(data.gameplay, out var error))
                    {
                        Debug.LogError($"ゲームのセーブを復元できない: {error}");
                        _weekStartState = null;
                    }
                    else
                    {
                        _loadedCurrent = Clone(data.gameplay);
                        // 旧形式では通常保存と週初めの両方に同じ候補を移行する
                        if (_rules != null && _weekStartState != null && _weekStartState.quotaWeek > 0
                            && (_weekStartState.weeklyRules == null || _weekStartState.weeklyRules.week == 0)
                            && _weekStartState.quotaWeek == data.gameplay.quotaWeek)
                            _weekStartState.weeklyRules = _rules.Capture();
                    }
                }
            }

            // 読み込みと全状態の復元後に購読し、ロード途中の一時状態を保存しない
            float lastObservedSeconds = _progress.CapturePersistentData().gameSeconds;
            _nightSubscription = _progress.GameSeconds.Subscribe(seconds =>
            {
                if (seconds < lastObservedSeconds)
                {
                    lastObservedSeconds = seconds;
                    return;
                }
                if (seconds == lastObservedSeconds) return;
                lastObservedSeconds = seconds;
                SaveAtNightTime(seconds);
            });
        }

        /// <summary>有効な現在進行を一時ファイル経由で保存する</summary>
        /// <returns>保存できた場合はtrue</returns>
        /// <example>ポーズ画面の保存ボタンから呼ぶ</example>
        public bool SaveManual() => SaveCurrent();

        /// <summary>朝のラジオ確認が終わった時点を自動保存する</summary>
        /// <param name="morningId">確認した朝を示すDayStartControllerの番号</param>
        /// <example>DayStartController.MorningConfirmedから呼ばれる</example>
        private void SaveMorning(int morningId)
        {
            if (!SaveCurrent()) Debug.LogError($"朝の自動保存に失敗した: morning={morningId}");
        }

        /// <summary>掟の確定直後に候補と選択結果を保存する</summary>
        /// <example>WeeklyRuleServiceの確定通知から呼ぶ</example>
        private void SaveRules()
        {
            if (!SaveCurrent()) Debug.LogError("掟の選択を保存できない");
        }

        /// <summary>夜に入った時だけ日付ごとに一度進行を自動保存する</summary>
        /// <param name="gameSeconds">ゲーム開始からの累積秒数</param>
        /// <example>GameProgress.GameSecondsが19時または夜中に入った時に呼ばれる</example>
        private void SaveAtNightTime(float gameSeconds)
        {
            const float secondsPerDay = 24f * 3600f;
            if (float.IsNaN(gameSeconds) || float.IsInfinity(gameSeconds)) return;
            int hour = (int)(gameSeconds % secondsPerDay / 3600f);
            if (hour >= 4 && hour < 19) return;

            int nightDay = (int)Math.Floor(gameSeconds / secondsPerDay);
            if (hour < 4) nightDay--;
            if (_lastNightAutosaveDay == nightDay) return;
            _lastNightAutosaveDay = nightDay;

            if (!SaveCurrent())
                Debug.LogError("夜の自動保存に失敗した");
        }

        /// <summary>現在の進行と経済を一つのGameDataへ保存する</summary>
        /// <returns>保存できた場合はtrue</returns>
        /// <example>手動保存、朝の自動保存、週初めの記録に使う</example>
        private bool SaveCurrent()
        {
            if (_disposed) return false;
            var data = _save.LoadSaveData();
            if (data == null && _save.Exists) return false;
            data ??= new GameData { useDefaultAudioSettings = true };

            var gameplay = CaptureSnapshot();
            data.hasGameplay = true;
            data.gameplay = gameplay;
            data.hasWeekStart = _weekStartState != null;
            data.weekStart = Clone(_weekStartState);
            CopyEconomyToGameData(data, gameplay.economy);
            if (!_save.WriteSaveData(data)) return false;

            _loadedCurrent = Clone(gameplay);
            return true;
        }

        /// <summary>新しい週のノルマ発行直後を再挑戦点として保存する</summary>
        /// <returns>週初めの状態を記録できた場合はtrue</returns>
        /// <example>QuotaPresenterが1〜4週目の目標を発行した直後に呼ぶ</example>
        public bool CaptureWeekStart()
        {
            if (!_hasQuota || _quotaWeek < 1) return false;

            _rules?.BeginWeek(_quotaWeek);
            var checkpoint = CaptureSnapshot();
            var data = _save.LoadSaveData();
            if (data == null && _save.Exists) return false;
            data ??= new GameData { useDefaultAudioSettings = true };
            data.hasGameplay = true;
            data.hasWeekStart = true;
            data.gameplay = Clone(checkpoint);
            data.weekStart = Clone(checkpoint);
            CopyEconomyToGameData(data, checkpoint.economy);
            if (!_save.WriteSaveData(data)) return false;

            _weekStartState = Clone(checkpoint);
            _loadedCurrent = Clone(checkpoint);
            return true;
        }

        /// <summary>週開始の保存点をディスクへ確定してから全ゲーム状態へ戻す</summary>
        /// <param name="error">保存点がない、壊れている、または保存できない理由</param>
        /// <returns>保存点へ戻せた場合はtrue</returns>
        /// <example>週末の未達成からCampStageを再読み込みする前に呼ぶ</example>
        public bool TryRestoreWeekStart(out string error)
        {
            error = "週の開始時点が保存されていない";
            var data = _save.LoadSaveData();
            var checkpoint = _weekStartState ?? (data?.hasWeekStart == true ? data.weekStart : null);
            if (checkpoint == null || !checkpoint.hasQuota || checkpoint.quotaWeek < 1)
                return false;
            if (!IsValidSnapshot(checkpoint, out error)) return false;
            if (data == null && _save.Exists)
            {
                error = "既存セーブを読み込めない";
                return false;
            }
            data ??= new GameData { useDefaultAudioSettings = true };

            // 先にディスクを復元し、保存が失敗した場合は実行中の状態を変更しない
            data.hasGameplay = true;
            data.hasWeekStart = true;
            data.gameplay = Clone(checkpoint);
            data.weekStart = Clone(checkpoint);
            CopyEconomyToGameData(data, checkpoint.economy);
            if (!_save.WriteSaveData(data))
            {
                error = "週初めの復元を保存できない";
                return false;
            }

            if (!TryApplySnapshot(checkpoint, out error))
            {
                Debug.LogError($"保存済み週初めを適用できない: {error}");
                return false;
            }

            _weekStartState = Clone(checkpoint);
            _loadedCurrent = Clone(checkpoint);
            return true;
        }

        /// <summary>新規開始用の初期状態を保存し、既存音量と会話履歴を維持する</summary>
        /// <returns>新規開始状態を保存できた場合はtrue</returns>
        /// <example>タイトルのスタートボタンから呼ぶ</example>
        public bool BeginNewGame()
        {
            if (!_inventory.CanRestorePersistentData) return false;
            var data = _save.LoadSaveData();
            if (data == null && _save.Exists) return false;
            data ??= new GameData { useDefaultAudioSettings = true };
            data.hasEconomy = true;
            data.balance = 100;
            data.autoNets = null;
            data.ownedItems = new System.Collections.Generic.List<OwnedItemData>();
            data.upgradeLevels = new System.Collections.Generic.List<UpgradeLevelData>();
            data.gameplay = null;
            data.weekStart = null;
            data.hasGameplay = false;
            data.hasWeekStart = false;
            if (!_save.WriteSaveData(data)) return false;

            if (!_inventory.ResetForNewGame()) return false;
            _progress.ResetForNewGame();
            _tutorial.ResetForNewGame();
            _effects.ResetForNewGame();
            _dayStart.RestoreConfirmedMorning(int.MinValue);
            _quota.StartQuota(null);
            _rules?.Reset();
            _hasQuota = false;
            _quotaWeek = -1;
            _quotaDeadline = 0f;
            _weekStartState = null;
            _loadedCurrent = null;
            SessionReset?.Invoke();
            return true;
        }

        /// <summary>ノルマの発行・進捗・期限を朝保存へ反映する</summary>
        /// <param name="week">練習は0、本編は1〜4、未発行は-1</param>
        /// <param name="deadline">期限の累積ゲーム秒数</param>
        /// <param name="hasQuota">現在ノルマが発行中ならtrue</param>
        /// <example>QuotaPresenterが発行時と進捗変更時に呼ぶ</example>
        public void UpdateQuotaState(int week, double deadline, bool hasQuota)
        {
            _hasQuota = hasQuota;
            _quotaWeek = hasQuota ? week : -1;
            _quotaDeadline = hasQuota && !double.IsNaN(deadline) && !double.IsInfinity(deadline)
                ? (float)deadline : 0f;
        }

        /// <summary>現在読み込んだ保存からノルマの週、進捗、期限を返す</summary>
        /// <param name="week">保存されたノルマ週</param>
        /// <param name="progress">保存された進捗</param>
        /// <param name="deadline">保存された期限</param>
        /// <returns>ノルマを復元済みならtrue</returns>
        /// <example>QuotaPresenter.Initializeが結果を再発表せず画面へ戻す</example>
        public bool TryGetRestoredQuota(out int week, out int progress, out float deadline)
        {
            week = -1;
            progress = 0;
            deadline = 0f;
            if (_loadedCurrent == null || !_loadedCurrent.hasQuota) return false;
            week = _loadedCurrent.quotaWeek;
            progress = _loadedCurrent.quotaProgress;
            deadline = _loadedCurrent.quotaDeadlineSeconds;
            return true;
        }

        /// <summary>有効なゲーム保存状態を依存先へ反映する</summary>
        /// <param name="data">進行、所持品、ノルマを同時点で持つデータ</param>
        /// <param name="error">復元に失敗した理由</param>
        /// <returns>全データを復元できた場合はtrue</returns>
        /// <example>起動時と週初めの再挑戦で使う</example>
        private bool TryApplySnapshot(GameplaySaveData data, out string error)
        {
            if (!IsValidSnapshot(data, out error)) return false;

            // 時計が変わる前に保存点の網へ戻して、捕獲処理に復元前の網を渡さない
            if (!_inventory.TryRestorePersistentData(data.economy, out error)) return false;
            if (!_progress.TryRestorePersistentData(data.progress, out error)) return false;
            if (!_tutorial.TryRestorePersistentData(data.tutorial, false, out error)) return false;
            if (!_effects.TryRestorePersistentData(data))
            {
                error = "消耗品の保存値が無効";
                return false;
            }

            if (_rules != null)
            {
                if (!_rules.Restore(data.weeklyRules))
                {
                    error = "保存された掟の状態が無効";
                    return false;
                }
                // 旧形式の本編セーブには掟がないため、保存週の候補を一度だけ作る
                if ((data.weeklyRules == null || data.weeklyRules.week == 0) && data.hasQuota && data.quotaWeek > 0)
                    _rules.BeginWeek(data.quotaWeek);
            }

            _dayStart.RestoreConfirmedMorning(data.confirmedMorning);
            if (data.hasQuota)
            {
                _quota.StartQuota(_quotaData[data.quotaWeek]);
                if (!_quota.TryRestoreProgress(_quotaData[data.quotaWeek], data.quotaProgress))
                {
                    error = "ノルマの進捗を復元できない";
                    return false;
                }
            }
            else
            {
                _quota.StartQuota(null);
            }

            _hasQuota = data.hasQuota;
            _quotaWeek = data.hasQuota ? data.quotaWeek : -1;
            _quotaDeadline = data.hasQuota ? data.quotaDeadlineSeconds : 0f;
            error = null;
            return true;
        }

        /// <summary>保存された状態間の参照、期限、ノルマ、経済値を副作用なしで検査する</summary>
        /// <param name="data">検査するゲーム保存状態</param>
        /// <param name="error">無効な項目があれば理由</param>
        /// <returns>安全に復元できる場合はtrue</returns>
        /// <example>ロードや週初めの保存確定前に呼ぶ</example>
        private bool IsValidSnapshot(GameplaySaveData data, out string error)
        {
            error = "保存されたゲーム状態が無効";
            if (data == null || !GameProgress.IsValidPersistentData(data.progress)
                || !TutorialController.IsValidPersistentData(data.tutorial)
                || !_inventory.CanRestoreEconomy(data.economy)
                || !ConsumableEffects.IsValidPersistentData(data))
                return false;

            if (data.hasQuota)
            {
                if (data.quotaWeek < 0 || data.quotaWeek >= _quotaData.Length
                    || _quotaData[data.quotaWeek] == null || data.quotaProgress < 0
                    || float.IsNaN(data.quotaDeadlineSeconds) || float.IsInfinity(data.quotaDeadlineSeconds)
                    || data.quotaDeadlineSeconds < data.progress.gameSeconds)
                {
                    error = "保存されたノルマの週、進捗、期限が無効";
                    return false;
                }
            }

            error = null;
            return true;
        }

        /// <summary>各サービスの現状を同じ時点のGameplaySaveDataへ複製する</summary>
        /// <returns>保存と週初め復元で使う新しいデータ</returns>
        /// <example>SaveCurrentとCaptureWeekStartから呼ぶ</example>
        private GameplaySaveData CaptureSnapshot()
        {
            var data = new GameplaySaveData
            {
                progress = _progress.CapturePersistentData(),
                tutorial = _tutorial.CapturePersistentData(),
                economy = _inventory.CapturePersistentData(),
                confirmedMorning = _dayStart.CaptureConfirmedMorning(),
                hasQuota = _hasQuota,
                quotaWeek = _hasQuota ? _quotaWeek : -1,
                quotaProgress = _hasQuota ? _quota.Progress : 0,
                quotaDeadlineSeconds = _hasQuota ? _quotaDeadline : 0f
            };
            data.weeklyRules = _rules?.Capture();
            _effects.CapturePersistentData(data);
            return data;
        }

        /// <summary>経済保存領域と同じ所持品・残高・強化・網をGameDataへ反映する</summary>
        /// <param name="data">既存音量と会話履歴を含むGameData</param>
        /// <param name="economy">一つの保存時点の経済状態</param>
        /// <example>保存状態を書き込む直前に呼ぶ</example>
        private static void CopyEconomyToGameData(GameData data, EconomySnapshotData economy)
        {
            data.hasEconomy = true;
            data.balance = economy.balance;
            if (economy.hasAutoNets) data.autoNets = economy.autoNets;
            data.ownedItems = new System.Collections.Generic.List<OwnedItemData>();
            foreach (var item in economy.ownedItems)
                data.ownedItems.Add(new OwnedItemData { itemId = item.itemId, count = item.count });
            data.upgradeLevels = new System.Collections.Generic.List<UpgradeLevelData>();
            foreach (var upgrade in economy.upgradeLevels)
                data.upgradeLevels.Add(new UpgradeLevelData { upgradeId = upgrade.upgradeId, level = upgrade.level });
        }

        /// <summary>保存データのネストしたリストを共有しないコピーを作る</summary>
        /// <param name="data">コピー元の状態</param>
        /// <returns>JsonUtilityで複製した独立データ</returns>
        /// <example>メモリ上の週初め保存点をロード済み状態から分離する</example>
        private static GameplaySaveData Clone(GameplaySaveData data)
        {
            return data == null ? null : JsonUtility.FromJson<GameplaySaveData>(JsonUtility.ToJson(data));
        }

        /// <summary>朝通知と一時状態を解放する</summary>
        /// <example>Root Scopeの破棄時にVContainerが呼ぶ</example>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _dayStart.MorningConfirmed -= SaveMorning;
            if (_rules != null) { _rules.SelectionConfirmed -= SaveRules; _rules.ProgressChanged -= SaveRules; }
            _nightSubscription?.Dispose();
            _nightSubscription = null;
            SessionReset = null;
        }
    }
}
