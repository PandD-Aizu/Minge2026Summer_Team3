using System;
using Controller;
using _Project.Scripts.Core;
using InventoryData;
using Quota;
using R3;
using UnityEngine;
using VContainer;
using VContainer.Unity;
using System.Collections.Generic;
using Fishing;
using FishLampLogic;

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
        private readonly FishLampService _fishLamp;
        private readonly Upgrades.UpgradeService _upgrades;
        private IDisposable _nightSubscription;
        private GameplaySaveData _loadedCurrent;
        private GameplaySaveData _weekStartState;
        private int _lastNightAutosaveDay = int.MinValue;
        private float _nightRetryAt;
        private bool _hasQuota;
        private int _quotaWeek = -1;
        private float _quotaDeadline;
        private bool _initialized;
        private bool _disposed;
        private bool _committingFishLamp;
        private bool _restoringClock;
        private bool _gameCleared;
        public float SeabirdCooldownRemaining { get; private set; } = 30f;

        public bool HasPlayableSave => _loadedCurrent != null && !_loadedCurrent.gameCleared;
        public bool HasWeekStartCheckpoint => _hasQuota && _quotaWeek > 0 && _weekStartState?.quotaWeek == _quotaWeek;
        internal bool HasTutorialCheckpoint => _hasQuota && _quotaWeek == 0 && _weekStartState?.quotaWeek == 0;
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
            QuotaService quota, QuotaData[] quotaData, WeeklyRuleService rules = null, FishLampService fishLamp = null,
            Upgrades.UpgradeService upgrades = null)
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
            _fishLamp = fishLamp;
            _upgrades = upgrades;
        }

        /// <summary>起動時に保存済みの朝を復元し、以後の朝確認を自動保存へ接続する</summary>
        /// <example>Root Scopeの初期化時にVContainerが呼ぶ</example>
        public void Initialize()
        {
            if (_disposed || _initialized) return;
            _initialized = true;
            if (_fishLamp != null) _fishLamp.Accumulated += SaveFishLamp;
            _dayStart.MorningConfirmed += SaveMorning;
            if (_rules != null) { _rules.SelectionConfirmed += SaveRules; _rules.ProgressChanged += SaveRules; }

            var data = _save.LoadSaveData();
            if (data == null)
            {
                if (_save.Exists) Debug.LogError("セーブを読み込めないため続きからを無効にした");
            }
            else
            {
                MigrateSpecialQuota(data.gameplay);
                MigrateSpecialQuota(data.weekStart);
                _weekStartState = data.hasWeekStart ? Clone(data.weekStart) : null;
                if (data.hasGameplay && data.gameplay != null)
                {
                    // 旧版で期限超過後の蓄積が保存された場合は、同じノルマの有効な出発点だけを使う
                    // この時点では元ファイルへ書き戻さない
                    var current = data.gameplay;
                if (current.hasQuota && !current.pendingFishingResult && !current.gameCleared && current.progress != null
                        && current.progress.gameSeconds > current.quotaDeadlineSeconds
                        && _weekStartState?.hasQuota == true && _weekStartState.quotaWeek == current.quotaWeek
                        && _weekStartState.quotaDeadlineSeconds == current.quotaDeadlineSeconds
                        && IsValidSnapshot(_weekStartState, out _)
                        && _weekStartState.progress.gameSeconds < current.quotaDeadlineSeconds)
                    {
                        data.gameplay = Clone(_weekStartState);
                        Debug.LogWarning("期限切れの保存データを同じノルマの再挑戦地点から復元した");
                    }

                    if (!TryApplySnapshot(data.gameplay, out var error))
                    {
                        Debug.LogError($"ゲームのセーブを復元できない: {error}");
                        _weekStartState = null;
                    }
                    else
                    {
                        _loadedCurrent = Clone(data.gameplay);
                        // 練習の出発記録がない旧セーブと、前週の記録が残ったセーブを補う
                        if (_hasQuota && (_weekStartState == null || !_weekStartState.hasQuota
                            || _weekStartState.quotaWeek != _quotaWeek
                            || _weekStartState.quotaDeadlineSeconds != _quotaDeadline))
                            RecoverRetryPoint();
                        // 旧形式では通常保存と週初めの両方に同じ候補を移行する
                        if (_rules != null && _weekStartState != null && _weekStartState.quotaWeek > 0
                            && (_weekStartState.weeklyRules == null || _weekStartState.weeklyRules.week == 0)
                            && _weekStartState.quotaWeek == data.gameplay.quotaWeek)
                            _weekStartState.weeklyRules = _rules.Capture();
                    }
                }
            }

            // 読み込みと全状態の復元後に購読し、ロード途中の一時状態を保存しない
            _inventory.SaveNetProgress = SaveNetProgress;
            float lastObservedSeconds = _progress.CapturePersistentData().gameSeconds;
            _nightSubscription = _progress.GameSeconds.Subscribe(seconds =>
            {
                if (_restoringClock || seconds < lastObservedSeconds)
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
        public bool SaveManual() => !IsQuotaDue && SaveCurrent();

        // 結果待ちの旧ノルマで直前の保存を上書きしない
        // 期限前に始まった釣りの確定処理は通常の手動・自動保存と区別する
        private bool IsQuotaDue => _hasQuota && _progress.GameSeconds.CurrentValue >= _quotaDeadline;

        /// <summary>釣り場の岸と水面を対応付け、集魚灯を保存して設置する</summary>
        /// <param name="player">足元を調べる主人公</param>
        /// <returns>設置と保存に成功した場合true</returns>
        public bool TryPlaceFishLamp(CharacterController player)
        {
            if (_fishLamp == null || !_fishLamp.Armed || player == null || !player.isGrounded
                || !StagePlacements.TryGetGroundPose(player, out var pose)) return false;
            var scene = player.gameObject.scene;
            var scope = UnityEngine.Object.FindFirstObjectByType<LifetimeScopes.FishingSceneLifetimeScope>();
            if (scope == null || scope.gameObject.scene != scene) return false;

            FishingTargetProvider nearest = null;
            Vector3 water = default;
            float best = float.PositiveInfinity;
            List<int> ids = null;
            foreach (var provider in UnityEngine.Object.FindObjectsByType<FishingTargetProvider>(FindObjectsSortMode.None))
            {
                if (provider.gameObject.scene != scene || provider.FishCandidates == null) continue;
                var spot = provider.GetComponent<_Project.Scripts.Fishing.FishingSpot>();
                if (spot == null) continue;
                // 泳いでいる魚影の位置に左右されないようスポットの固定中心を使う
                Vector3 point = spot.transform.position;
                Vector3 delta = point - pose.position;
                if (!FishLampPlacementRules.IsCloserCandidate(delta.x, delta.y, delta.z, best)) continue;
                var candidates = new List<int>();
                foreach (var fish in provider.FishCandidates)
                    if (fish != null && _fishLamp.IsFish(fish.ItemId) && !candidates.Contains(fish.ItemId))
                        candidates.Add(fish.ItemId);
                if (candidates.Count == 0) continue;
                float distance = delta.x * delta.x + delta.z * delta.z;
                best = distance;
                nearest = provider;
                water = point;
                ids = candidates;
            }

            if (nearest == null) return false;
            // 魚影の寄り先は海底寄りにあるため、描画用の海面があればその高さを使う
            foreach (var surface in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (surface.gameObject.scene != scene || surface.name != "Water Surface") continue;
                var bounds = surface.bounds;
                if (water.x < bounds.min.x || water.x > bounds.max.x
                    || water.z < bounds.min.z || water.z > bounds.max.z) continue;
                water.y = surface.transform.position.y + 0.16f;
                break;
            }
            string id = scene.path;
            for (var t = nearest.transform; t != null; t = t.parent) id += "/" + t.GetSiblingIndex();
            return _fishLamp.TryPlace(id, pose, water, ids, SaveCurrent);
        }

        /// <summary>未回収魚を所持品、ノルマ、掟と同じ保存にまとめる</summary>
        /// <returns>回収を保存できた場合true</returns>
        public bool TryCollectFishLamp() => TryCollectFishLamp(0);

        /// <summary>指定した灯りの魚を所持品、ノルマ、掟と同時に保存する</summary>
        public bool TryCollectFishLamp(int index)
        {
            if (_fishLamp == null) return false;
            return _fishLamp.TryCollect(index, fish =>
            {
                var counts = new Dictionary<int, int>();
                foreach (int id in fish) counts[id] = counts.TryGetValue(id, out int count) ? count + 1 : 1;
                var progress = _progress.CreateSnapshot();
                var quota = _quota.CurrentQuota;
                int quotaProgress = _quota.Progress;
                var rules = _rules?.Capture();
                return _inventory.TryAddCatch(counts, () =>
                {
                    bool committed = false;
                    try
                    {
                        _committingFishLamp = true;
                        foreach (int id in fish) _progress.RecordFishCaught(id);
                        return committed = SaveCurrent();
                    }
                    finally
                    {
                        _committingFishLamp = false;
                        if (!committed)
                        {
                            _progress.RestoreSnapshot(progress);
                            if (quota != null) _quota.TryRestoreProgress(quota, quotaProgress);
                            if (rules != null) _rules.Restore(rules);
                        }
                    }
                });
            });
        }

        /// <summary>時計で魚が集まった状態を自動保存する</summary>
        private void SaveFishLamp()
        {
            // 結果待ちの蓄積はメモリに残し、達成時は次週の開始状態に含める
            if (IsQuotaDue) return;
            if (!SaveCurrent()) Debug.LogError("集魚灯の蓄積を保存できない");
        }

        /// <summary>海鳥の残り時間を更新し、次の通常保存に含める</summary>
        /// <param name="seconds">次の出発までの実時間秒数</param>
        /// <example>FishingStageの更新から呼ぶ</example>
        public void SetSeabirdCooldown(float seconds)
        {
            if (float.IsNaN(seconds) || float.IsInfinity(seconds)) return;
            SeabirdCooldownRemaining = Mathf.Clamp(seconds, 0f, 30f);
        }

        /// <summary>海鳥の運搬物と魚の進行を一括保存する</summary>
        /// <param name="items">魚と空き缶のID別個数</param>
        /// <param name="fishIds">魚だけのIDを獲得数分含む一覧</param>
        /// <returns>保存まで成功した場合true</returns>
        /// <example>出発時に確定した運搬物を渡す</example>
        public bool TryDeliverSeabirds(IReadOnlyDictionary<int, int> items, IReadOnlyList<int> fishIds)
        {
            if (_disposed || items == null || fishIds == null) return false;
            var progress = _progress.CreateSnapshot();
            var quota = _quota.CurrentQuota;
            int quotaProgress = _quota.Progress;
            var rules = _rules?.Capture();
            return _inventory.TryAddCatch(items, () =>
            {
                bool committed = false;
                try
                {
                    _committingFishLamp = true;
                    foreach (int fishId in fishIds) _progress.RecordFishCaught(fishId);
                    return committed = SaveCurrent();
                }
                finally
                {
                    _committingFishLamp = false;
                    if (!committed)
                    {
                        _progress.RestoreSnapshot(progress);
                        if (quota != null) _quota.TryRestoreProgress(quota, quotaProgress);
                        if (rules != null) _rules.Restore(rules);
                    }
                }
            });
        }

        /// <summary>影の一匹を所持品・ノルマ・掟とともに保存する</summary>
        /// <param name="fishId">釣り上げた魚のID</param>
        /// <returns>すべて保存できた場合true</returns>
        public bool TrySaveShadowCatch(int fishId) => TrySaveSingleCatch(fishId);

        /// <summary>主人公の竿の釣果と発見履歴をまとめて保存する</summary>
        public bool TrySaveRodCatch(IReadOnlyDictionary<int, int> items, int mainId, IEnumerable<int> extras)
            => TrySaveRodCatch(items, mainId, extras, out _);

        /// <summary>竿の釣果と宝の追加報酬を同じ保存に含め、実際の入金額を渡す</summary>
        /// <param name="items">魚種ごとの匹数</param><param name="mainId">主な魚のID</param>
        /// <param name="extras">分裂竿で得た魚のID</param><param name="bonus">保存できた追加の貝</param>
        /// <returns>保存成功時にtrue</returns><example>釣果画面で入金額も表示する場合に呼ぶ</example>
        public bool TrySaveRodCatch(IReadOnlyDictionary<int, int> items, int mainId, IEnumerable<int> extras, out int bonus)
        {
            bonus = 0;
            if (_disposed) return false;
            var progress = _progress.CreateSnapshot();
            var quota = _quota.CurrentQuota;
            int quotaProgress = _quota.Progress;
            var rules = _rules?.Capture();
            int reward = _rules?.RollMoney() == true ? Math.Min(int.MaxValue - _inventory.Balance, _rules.GetActiveRule(RuleType.Treasure).requireCount) : 0;
            bool saved = _inventory.TryAddCatch(items, () =>
            {
                bool committed = false;
                try
                {
                    _committingFishLamp = true;
                    _progress.DiscoverFish(mainId);
                    foreach (int id in extras) _progress.DiscoverFish(id);
                    _rules?.RecordRodCatch();
                    foreach (int id in extras)
                        for (int i = 0; i < items[id]; i++) _progress.RecordFishCaught(id);
                    for (int i = 0; i < items[mainId]; i++) _progress.RecordFishCaught(mainId);
                    return committed = SaveCurrent(0, rodCatch: true);
                }
                finally
                {
                    _committingFishLamp = false;
                    if (!committed)
                    {
                        _progress.RestoreSnapshot(progress);
                        if (quota != null) _quota.TryRestoreProgress(quota, quotaProgress);
                        if (rules != null) _rules.Restore(rules);
                    }
                }
            }, reward);
            if (saved) bonus = reward;
            return saved;
        }

        /// <summary>補助釣果1匹を所持品・ノルマ・掟と一緒に保存する</summary>
        /// <param name="fishId">獲得した魚のID</param>
        /// <returns>保存成功時はtrue</returns>
        public bool TrySaveSingleCatch(int fishId, bool discover = false)
        {
            if (_disposed || fishId <= 0) return false;
            var progress = _progress.CreateSnapshot();
            var quota = _quota.CurrentQuota;
            int quotaProgress = _quota.Progress;
            var rules = _rules?.Capture();

            return _inventory.TryAddCatch(new System.Collections.Generic.Dictionary<int, int> { [fishId] = 1 }, () =>
            {
                bool committed = false;
                try
                {
                    _committingFishLamp = true;
                    // 購読先の進行更新を含む状態を一度に書き込む
                    if (discover) _progress.DiscoverFish(fishId);
                    _progress.RecordFishCaught(fishId);
                    return committed = SaveCurrent();
                }
                finally
                {
                    _committingFishLamp = false;
                    if (!committed)
                    {
                        _progress.RestoreSnapshot(progress);
                        if (quota != null) _quota.TryRestoreProgress(quota, quotaProgress);
                        if (rules != null) _rules.Restore(rules);
                    }
                }
            });
        }

        /// <summary>最終ノルマの専用魚とクリア状態を一度の保存で確定する</summary>
        /// <param name="fish">専用スポットで釣り上げた魚</param>
        /// <returns>期限内に保存できた場合true</returns>
        public bool TrySaveFinalCatch(_Project.Scripts.Data.Fish.FishDefinition fish)
        {
            if (_disposed || _gameCleared || _upgrades?.LargeFishingGearEnabled != true || fish == null || !_hasQuota || _quotaWeek != 4
                || _quota.CurrentQuota == null || _quota.CurrentQuota.Type != QuotaData.QuotaType.CatchSpecialFish
                || _quota.CurrentQuota.FishDefinition != fish || _quota.Progress >= _quota.CurrentQuota.QuotaAmount
                || _progress.GameSeconds.CurrentValue >= _quotaDeadline) return false;

            var progress = _progress.CreateSnapshot();
            var quota = _quota.CurrentQuota;
            int previous = _quota.Progress;
            var rules = _rules?.Capture();
            return _inventory.TryAddCatch(new Dictionary<int, int> { [fish.ItemId] = 1 }, () =>
            {
                bool committed = false;
                try
                {
                    _committingFishLamp = true;
                    _gameCleared = true;
                    _progress.DiscoverFish(fish.ItemId);
                    _progress.RecordFishCaught(fish.ItemId);
                    return committed = SaveCurrent();
                }
                finally
                {
                    _committingFishLamp = false;
                    if (!committed)
                    {
                        _gameCleared = false;
                        _progress.RestoreSnapshot(progress);
                        _quota.TryRestoreProgress(quota, previous);
                        if (rules != null) _rules.Restore(rules);
                    }
                }
            });
        }

        /// <summary>旧4週目の進捗を新しい専用魚の条件へ移行する</summary>
        private static void MigrateSpecialQuota(GameplaySaveData data)
        {
            if (data == null || data.specialQuotaVersion >= 1) return;
            if (data.hasQuota && data.quotaWeek == 4) data.quotaProgress = 0;
            data.specialQuotaVersion = 1;
            data.gameCleared = false;
        }

        /// <summary>朝のラジオ確認が終わった時点を自動保存する</summary>
        /// <param name="morningId">確認した朝を示すDayStartControllerの番号</param>
        /// <example>DayStartController.MorningConfirmedから呼ばれる</example>
        private void SaveMorning(int morningId)
        {
            if (IsQuotaDue) return;
            if (!SaveCurrent()) Debug.LogError($"朝の自動保存に失敗した: morning={morningId}");
        }

        /// <summary>掟の確定直後に候補と選択結果を保存する</summary>
        /// <example>WeeklyRuleServiceの確定通知から呼ぶ</example>
        private void SaveRules()
        {
            if (_committingFishLamp || IsQuotaDue) return;
            if (!SaveCurrent()) Debug.LogError("掟の選択を保存できない");
        }

        /// <summary>夜に入った時だけ日付ごとに一度進行を自動保存する</summary>
        /// <param name="gameSeconds">ゲーム開始からの累積秒数</param>
        /// <example>GameProgress.GameSecondsが19時または夜中に入った時に呼ばれる</example>
        private void SaveAtNightTime(float gameSeconds)
        {
            const float secondsPerDay = 24f * 3600f;
            if (float.IsNaN(gameSeconds) || float.IsInfinity(gameSeconds) || IsQuotaDue) return;
            int hour = (int)(gameSeconds % secondsPerDay / 3600f);
            if (hour >= 4 && hour < 19) return;

            int nightDay = (int)Math.Floor(gameSeconds / secondsPerDay);
            if (hour < 4) nightDay--;
            if (_lastNightAutosaveDay == nightDay || gameSeconds < _nightRetryAt) return;

            // 失敗時はゲーム内5分待ち、同じ夜に再試行する
            if (!SaveCurrent())
            {
                _nightRetryAt = gameSeconds + 300f;
                Debug.LogError("夜の自動保存に失敗した");
                return;
            }
            _lastNightAutosaveDay = nightDay;
            _nightRetryAt = 0f;
        }

        /// <summary>現在の進行と経済を一つのGameDataへ保存する</summary>
        /// <returns>保存できた場合はtrue</returns>
        /// <example>手動保存、朝の自動保存、週初めの記録に使う</example>
        private bool SaveCurrent() => SaveCurrent(0);

        /// <summary>所持品に仮反映した売上をノルマと一緒に保存する</summary>
        /// <param name="revenue">今回の売上額</param>
        /// <returns>期限前に売却を保存できた場合true</returns>
        /// <example>交換所の売上通知より前に呼ぶ</example>
        internal bool TrySaveSale(int revenue) => revenue > 0 && !IsQuotaDue && SaveCurrent(revenue);

        /// <summary>網の更新と捕獲時刻を同じ保存点に記録する</summary>
        /// <param name="economy">確定前の網と所持品</param>
        /// <returns>保存に成功した場合true</returns>
        /// <example>自動網の捕獲周期が進んだときに呼ぶ</example>
        private bool SaveNetProgress(EconomySnapshotData economy)
            => !_restoringClock && !IsQuotaDue && SaveCurrent(0, economy: economy);

        /// <summary>通知前の売上を含む進行を一度の書き込みで確定する</summary>
        /// <param name="revenue">未通知の売上、通常保存では0</param>
        /// <param name="rodCatch">竿の釣果確定時だけ初回昼の帰還を反映する</param>
        /// <param name="economy">網の更新時に使う確定前の経済状態</param>
        /// <returns>保存に成功した場合true</returns>
        /// <example>通常保存ではSaveCurrent(0)を呼ぶ</example>
        private bool SaveCurrent(int revenue, bool rodCatch = false, EconomySnapshotData economy = null)
        {
            if (_disposed) return false;
            var data = _save.LoadSaveData();
            if (data == null && _save.Exists) return false;
            data ??= new GameData { useDefaultAudioSettings = true };

            var gameplay = CaptureSnapshot(economy);
            // 期限前に開始した釣りだけは、期限後の釣果を含めて再開時に判定する
            gameplay.pendingFishingResult = rodCatch && IsQuotaDue;
            if (rodCatch) _tutorial.PrepareFirstCatchSave(gameplay);
            if (revenue > 0 && gameplay.hasQuota && _quota.CurrentQuota?.Type == QuotaData.QuotaType.EarnMoney)
                gameplay.quotaProgress = (int)Math.Min(int.MaxValue, (long)gameplay.quotaProgress + revenue);
            data.hasGameplay = true;
            data.gameplay = gameplay;
            data.hasWeekStart = _weekStartState != null;
            data.weekStart = Clone(_weekStartState);
            CopyEconomyToGameData(data, gameplay.economy);
            if (!_save.WriteSaveData(data)) return false;

            _loadedCurrent = Clone(gameplay);
            return true;
        }

        /// <summary>出発記録が欠けた旧セーブの現在進行から再挑戦地点を補う</summary>
        /// <example>初回夜の途中で保存した旧形式を読み込んだときに呼ぶ</example>
        private void RecoverRetryPoint()
        {
            // 旧形式では出発時の所持品を復元できないため、読み込んだ時点の所持品を保つ
            _weekStartState = CaptureSnapshot();
            if (_quotaWeek != 0) return;

            var start = _weekStartState;
            start.progress.gameSeconds = Math.Max(0f, _quotaDeadline - 12f * 3600f);
            start.progress.captureReturnPending = false;
            start.tutorial.step = (int)TutorialStep.GoNightFishing;
            start.tutorial.nightFishingQuotaProgress = 0;
            start.quotaProgress = 0;
        }

        /// <summary>練習を0週目として、本編と同じ保存欄に最初の出発を記録する</summary>
        /// <returns>出発記録を保持または保存できた場合true</returns>
        /// <example>練習ノルマの発行直後に呼ぶ</example>
        internal bool CaptureTutorialStart()
        {
            if (!_hasQuota || _quotaWeek != 0) return false;
            if (HasTutorialCheckpoint) return true;
            _weekStartState = CaptureSnapshot();
            return SaveCurrent();
        }

        /// <summary>新しい週のノルマ発行直後を再挑戦点として保存する</summary>
        /// <returns>週初めの状態を記録できた場合はtrue</returns>
        /// <example>QuotaPresenterが1〜4週目の目標を発行した直後に呼ぶ</example>
        public bool CaptureWeekStart()
        {
            if (!_hasQuota || _quotaWeek < 1) return false;

            _rules?.BeginWeek(_quotaWeek);
            // 書き込みに失敗しても、次の保存で前週の記録を使わない
            _weekStartState = CaptureSnapshot();
            return SaveCurrent();
        }

        /// <summary>週開始の保存点をディスクへ確定してから全ゲーム状態へ戻す</summary>
        /// <param name="error">保存点がない、壊れている、または保存できない理由</param>
        /// <returns>保存点へ戻せた場合はtrue</returns>
        /// <example>週末の未達成からCampStageを再読み込みする前に呼ぶ</example>
        public bool TryRestoreWeekStart(out string error)
            => TryRestoreCheckpoint(false, out error);

        /// <summary>初回夜の出発時点を保存してから復元する</summary>
        /// <param name="error">失敗の理由</param>
        /// <returns>練習の復元に成功した場合true</returns>
        /// <example>練習ノルマ未達の再挑戦時に呼ぶ</example>
        internal bool TryRestoreTutorialStart(out string error)
            => TryRestoreCheckpoint(true, out error);

        /// <summary>現在のノルマと一致する再挑戦地点だけを適用する</summary>
        /// <param name="tutorial">初回夜ならtrue、本編ならfalse</param>
        /// <param name="error">失敗の理由</param>
        /// <returns>保存と復元に成功した場合true</returns>
        /// <example>週初めまたは初回夜へ戻すときに呼ぶ</example>
        private bool TryRestoreCheckpoint(bool tutorial, out string error)
        {
            error = "現在のノルマに対応する再挑戦地点がない";
            var checkpoint = _weekStartState;
            if (!(tutorial ? HasTutorialCheckpoint : HasWeekStartCheckpoint)
                || !checkpoint.hasQuota || checkpoint.pendingFishingResult || checkpoint.quotaDeadlineSeconds != _quotaDeadline)
                return false;
            if (!IsValidSnapshot(checkpoint, out error)) return false;
            var data = _save.LoadSaveData();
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
                error = "再挑戦地点の復元を保存できない";
                return false;
            }

            if (!TryApplySnapshot(checkpoint, out error))
            {
                Debug.LogError($"保存済みの再挑戦地点を適用できない: {error}");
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
            _fishLamp?.Restore(null);
            _dayStart.RestoreConfirmedMorning(int.MinValue);
            _quota.StartQuota(null);
            _rules?.Reset();
            _hasQuota = false;
            _quotaWeek = -1;
            _quotaDeadline = 0f;
            _weekStartState = null;
            _loadedCurrent = null;
            _gameCleared = false;
            _lastNightAutosaveDay = int.MinValue;
            _nightRetryAt = 0f;
            SeabirdCooldownRemaining = 30f;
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

            // 時計の復元通知で以前の灯りが蓄積・保存されるのを防ぐ
            _fishLamp?.Restore(null);
            // 時計が変わる前に保存点の網へ戻して、捕獲処理に復元前の網を渡さない
            if (!_inventory.TryRestorePersistentData(data.economy, out error)) return false;
            // 時計の復元時に復元前の日次違反を新しい所持品へ適用しない
            _rules?.Reset();
            // 復元通知で網の周期が進んでも、掟やノルマが揃うまで書き込まない
            _restoringClock = true;
            try
            {
                if (!_progress.TryRestorePersistentData(data.progress, out error)) return false;
            }
            finally { _restoringClock = false; }
            if (!_tutorial.TryRestorePersistentData(data.tutorial, false, out error)) return false;
            if (!_effects.TryRestorePersistentData(data))
            {
                error = "消耗品の保存値が無効";
                return false;
            }
            SeabirdCooldownRemaining = data.hasSeabirdCooldown ? data.seabirdCooldownRemaining : 30f;
            if (data.fishLamps != null) _fishLamp?.RestoreAll(data.fishLamps);
            else _fishLamp?.Restore(data.hasFishLamp ? data.fishLamp : null);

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
            _gameCleared = data.gameCleared;
            _lastNightAutosaveDay = int.MinValue;
            _nightRetryAt = 0f;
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
                || _rules?.CanRestore(data.weeklyRules) == false
                || !ConsumableEffects.IsValidPersistentData(data))
                return false;
            if (data.pendingFishingResult && (!data.hasQuota || data.progress.gameSeconds < data.quotaDeadlineSeconds))
                return false;
            if (data.hasSeabirdCooldown && (float.IsNaN(data.seabirdCooldownRemaining)
                || float.IsInfinity(data.seabirdCooldownRemaining)
                || data.seabirdCooldownRemaining < 0f || data.seabirdCooldownRemaining > 30f)) return false;
            if (data.fishLamps != null)
            {
                if (_fishLamp == null || data.fishLamps.Exists(lamp => lamp == null || !_fishLamp.IsValid(lamp))) return false;
            }
            else if (data.hasFishLamp && (data.fishLamp == null || _fishLamp == null || !_fishLamp.IsValid(data.fishLamp))) return false;

            if (data.hasQuota)
            {
                if (data.quotaWeek < 0 || data.quotaWeek >= _quotaData.Length
                    || _quotaData[data.quotaWeek] == null || data.quotaProgress < 0
                    || float.IsNaN(data.quotaDeadlineSeconds) || float.IsInfinity(data.quotaDeadlineSeconds)
                    || (!data.pendingFishingResult && data.quotaDeadlineSeconds < data.progress.gameSeconds))
                {
                    error = "保存されたノルマの週、進捗、期限が無効";
                    return false;
                }
            }

            error = null;
            return true;
        }

        /// <summary>各サービスの現状を同じ時点のGameplaySaveDataへ複製する</summary>
        /// <param name="economy">網の更新時は確定前の状態、通常は現在の所持品を使う</param>
        /// <returns>保存と週初め復元で使う新しいデータ</returns>
        /// <example>SaveCurrentとCaptureWeekStartから呼ぶ</example>
        private GameplaySaveData CaptureSnapshot(EconomySnapshotData economy = null)
        {
            var data = new GameplaySaveData
            {
                specialQuotaVersion = 1,
                gameCleared = _gameCleared,
                progress = _progress.CapturePersistentData(),
                tutorial = _tutorial.CapturePersistentData(),
                economy = economy ?? _inventory.CapturePersistentData(),
                confirmedMorning = _dayStart.CaptureConfirmedMorning(),
                hasQuota = _hasQuota,
                quotaWeek = _hasQuota ? _quotaWeek : -1,
                quotaProgress = _hasQuota ? _quota.Progress : 0,
                quotaDeadlineSeconds = _hasQuota ? _quotaDeadline : 0f
            };
            data.hasSeabirdCooldown = true;
            data.seabirdCooldownRemaining = SeabirdCooldownRemaining;
            data.weeklyRules = _rules?.Capture();
            data.fishLamps = _fishLamp?.CaptureAll();
            data.fishLamp = null;
            data.hasFishLamp = data.fishLamps != null && data.fishLamps.Count > 0;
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
            _inventory.SaveNetProgress = null;
            _dayStart.MorningConfirmed -= SaveMorning;
            if (_rules != null) { _rules.SelectionConfirmed -= SaveRules; _rules.ProgressChanged -= SaveRules; }
            if (_fishLamp != null) _fishLamp.Accumulated -= SaveFishLamp;
            _nightSubscription?.Dispose();
            _nightSubscription = null;
            SessionReset = null;
        }
    }
}
