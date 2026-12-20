using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using _Project.Scripts.Core;
using _Project.Scripts.Fishing;
using Controller;
using Cysharp.Threading.Tasks;
using InventoryData;
using LifetimeScopes;
using Quota;
using R3;
using SaveSettings;
using SceneLoadServices;
using UnityEditor;
using UnityEngine;
using Upgrades;
using VContainer;

/// <summary>再生中の実シーンを一時セーブで検証する</summary>
public static class ShadowFishingPlayChecks
{
    private static IObjectResolver _root;
    private static GameProgress _progress;
    private static InventoryData.Inventory _inventory;
    private static GameSaveCoordinator _save;
    private static WeeklyRuleService _rules;
    private static QuotaService _quota;
    private static SceneLoadService _scenes;
    private static Task<bool> _load;
    private static int _phase;
    private static double _deadline;
    private static int _fishCount;
    private static int _quotaCount;
    private static int _ruleCount;
    private static string _path;
    private static IDisposable _playerReservation;
    private static ShadowFishingActor _actor;
    private static FishingSpot _spot;
    private static IDisposable _pause;
    private static FishingSpot.ShadowReservation _leavingLease;
    private static float _pausedRemaining;
    private static float _pausedCastElapsed;
    private static bool _sawCast;
    private static bool _sawLanding;
    private static bool _sawRetrieve;
    private static double _pauseUntil;
    private static GameplaySaveData _resumeSnapshot;
    private static string _result = "未実行";
    public static string Result => _result;

    /// <summary>タイトルの再生中に検証を開始し、実セーブを隔離する</summary>
    [MenuItem("Tools/Validation/Shadow Fishing Play Check")]
    public static void Run()
    {
        if (!EditorApplication.isPlaying || _phase != 0) throw new InvalidOperationException("再生中のタイトルから一度だけ実行する");
        var scope = UnityEngine.Object.FindFirstObjectByType<GameLifetimeScope>();
        if (scope == null) throw new InvalidOperationException("Root Scopeが見つからない");
        _root = scope.Container;
        var storage = _root.Resolve<SaveService>();
        _path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "shadow-check-" + Guid.NewGuid() + ".json");
        Field(typeof(SaveService), "_savePath").SetValue(storage, _path);
        _progress = _root.Resolve<GameProgress>();
        _inventory = _root.Resolve<InventoryData.Inventory>();
        _save = _root.Resolve<GameSaveCoordinator>();
        _rules = _root.Resolve<WeeklyRuleService>();
        _quota = _root.Resolve<QuotaService>();
        _scenes = _root.Resolve<SceneLoadService>();
        Check(_save.BeginNewGame(), "新規状態");
        _progress.SetStoryFlag(StoryFlag.FirstFishingCompleted);
        _progress.SetStoryFlag(StoryFlag.FirstNightFishingCompleted);
        _progress.BeginMainGame();
        var tutorial = _root.Resolve<TutorialController>();
        Check(tutorial.TryRestorePersistentData(new TutorialSaveData { step = (int)TutorialStep.Completed }, true, out _), "本編段階");
        var day = _root.Resolve<DayStartController>();
        day.TryStartDay(day.MorningId);
        Check(_inventory.TryRestorePersistentData(new EconomySnapshotData { balance = 2000 }, out _), "検証残高");
        var upgrades = _root.Resolve<UpgradeService>();
        var upgrade = upgrades.Definitions.Single(x => x.Effect == UpgradeEffect.ShadowFishing);
        // 釣果の検証を確実にするため成功率100%まで購入する
        for (int level = 0; level < upgrade.MaxLevel; level++)
            Check(upgrades.TryBuy(upgrade, level, out _), "影釣り購入 " + level);
        // 前週の指定魚効果を再現して、同じ一匹が掟へ加算されることを確認する
        var rules = _root.Resolve<RuleData[]>();
        var mustCatch = rules.Single(x => x.ruleType == RuleType.MustCatchFish);
        int morning = (int)Math.Floor((_progress.GameSeconds.CurrentValue - 25200d) / 86400d);
        var state = new WeeklyRuleSaveData
        {
            week = 1, selectedId = mustCatch.RuleId,
            candidates = rules.Where(x => x != null && x.ruleType != RuleType.TutorialNarrative)
                .Select(x => x.RuleId).ToList()
        };
        state.effects.Add(new WeeklyRuleEffectData
        {
            kind = WeeklyRuleEffect.OnlyFish, itemId = mustCatch.targetFish.ItemId,
            startMorning = morning, endMorning = morning + 1
        });
        Check(_rules.Restore(state), "指定魚の掟を準備");
        Check(_save.CaptureWeekStart(), "週初め保存");
        Snapshot();
        _load = _scenes.LoadSceneAsync("FisshingStage").AsTask();
        SetPhase(1, 120);
        _result = "昼の釣果を待機中";
        EditorApplication.update += Tick;
    }

    /// <summary>検証段階を切り替え、停止時刻を設定する</summary>
    private static void SetPhase(int phase, double seconds)
    {
        _phase = phase;
        _deadline = EditorApplication.timeSinceStartup + seconds;
    }

    /// <summary>実際の釣り場で昼夜、競合、遷移と復元を確認する</summary>
    private static void Tick()
    {
        try
        {
            if (!EditorApplication.isPlaying) { Finish("再生終了で中断"); return; }
            if (EditorApplication.timeSinceStartup > _deadline)
                throw new TimeoutException("段階 " + _phase + " / 影 " + (_actor != null ? "あり" : "なし"));
            if (_load != null)
            {
                if (!_load.IsCompleted) return;
                Check(_load.GetAwaiter().GetResult(), "シーン読み込み");
                _load = null;
                _pause?.Dispose();
                _pause = null;
                var quotaView = UnityEngine.Object.FindFirstObjectByType<Quota.QuotaView>();
                if (quotaView != null) quotaView.Hide();
            }
            _actor = UnityEngine.Object.FindFirstObjectByType<ShadowFishingActor>();
            switch (_phase)
            {
                case 1:
                case 2:
                    if (_actor == null) return;
                    var cast = _actor.GetComponent<FishingCastView>();
                    Check(cast != null && cast.IsConfigured, "分身の竿、浮き、糸の参照");
                    _sawCast |= Get<Transform>(cast, "_rod").gameObject.activeInHierarchy && !cast.HasLanded;
                    _sawLanding |= cast.HasLanded && Get<Transform>(cast, "_bobber").gameObject.activeInHierarchy;
                    var retrievedFish = Get<SpriteRenderer>(cast, "_caughtFish");
                    _sawRetrieve |= retrievedFish != null && retrievedFish.gameObject.activeInHierarchy;
                    if (_inventory.Items.Values.Sum() == _fishCount) return;
                    Check(_sawCast && _sawLanding && _sawRetrieve, "分身のキャスト、着水、魚の引き上げ");
                    VerifyCatch();
                    if (_phase == 1)
                    {
                        _progress.AdvanceGameTimeByHours(12);
                        _root.Resolve<DayStartController>().TryStartDay(_root.Resolve<DayStartController>().MorningId);
                        Snapshot();
                        _result = "昼を確認、夜を待機中";
                        SetPhase(2, 120);
                    }
                    else
                    {
                        _result = "昼夜を確認、競合を待機中";
                        Snapshot();
                        SetPhase(3, 120);
                    }
                    break;
                case 3:
                    if (_actor == null) return;
                    _spot = Get<FishingSpot>(_actor, "_target");
                    var lease = Get<FishingSpot.ShadowReservation>(_actor, "_reservation");
                    if (lease == null || !lease.IsValid || _spot == null) return;
                    var pausedCast = _actor.GetComponent<FishingCastView>();
                    if (_pause == null)
                    {
                        _pause = _root.Resolve<ClockController>().Pause();
                        _pausedRemaining = Get<float>(_actor, "_remaining");
                        _pausedCastElapsed = Get<float>(pausedCast, "_elapsed");
                        _pauseUntil = EditorApplication.timeSinceStartup + 1;
                        return;
                    }
                    if (EditorApplication.timeSinceStartup < _pauseUntil) return;
                    Check(pausedCast.IsPaused && Get<float>(pausedCast, "_elapsed") == _pausedCastElapsed
                        && Get<float>(_actor, "_remaining") == _pausedRemaining, "停止中の釣り演出");
                    _pause.Dispose();
                    _pause = null;
                    var other = UnityEngine.Object.FindObjectsByType<FishingSpot>(FindObjectsSortMode.None)
                        .FirstOrDefault(x => x != _spot && x.CanReserveForShadow);
                    if (other == null) return;
                    var otherTarget = Get<object>(other, "_currentTarget");
                    var otherConnector = Get<object>(otherTarget, "_connector");
                    var otherNearby = Field(otherConnector.GetType(), "<IsPlayerNearby>k__BackingField");
                    otherNearby.SetValue(otherConnector, true);
                    IDisposable otherLease;
                    try { otherLease = other.TryReserve(); }
                    finally { otherNearby.SetValue(otherConnector, false); }
                    Check(otherLease != null && lease.IsValid, "別の魚影で並行");
                    otherLease.Dispose();
                    // 主人公が接近した状態を作り、同じ魚影の予約を引き継ぐ
                    var target = Get<object>(_spot, "_currentTarget");
                    var connector = Get<object>(target, "_connector");
                    var nearby = Field(connector.GetType(), "<IsPlayerNearby>k__BackingField");
                    nearby.SetValue(connector, true);
                    try { _playerReservation = _spot.TryReserve(); }
                    finally { nearby.SetValue(connector, false); }
                    Check(_playerReservation != null && !lease.IsValid, "主人公優先");
                    _playerReservation.Dispose();
                    _playerReservation = null;
                    Check(_inventory.Items.Values.Sum() == _fishCount, "競合中の重複釣果なし");
                    SetPhase(4, 20);
                    break;
                case 4:
                    if (_actor == null || Get<object>(_actor, "_reservation") != null) return;
                    Check(!Get<Transform>(_actor.GetComponent<FishingCastView>(), "_rod").gameObject.activeSelf,
                        "割り込み後に分身の竿を片付ける");
                    Check(_inventory.Items.Values.Sum() == _fishCount, "割り込み後の重複釣果なし");
                    SetPhase(7, 120);
                    break;
                case 7:
                    if (_actor == null) return;
                    _leavingLease = Get<FishingSpot.ShadowReservation>(_actor, "_reservation");
                    if (_leavingLease == null || !_leavingLease.IsValid) return;
                    VerifyFailedSave();
                    Check(_save.SaveManual(), "手動保存");
                    var disk = new SaveService(_path);
                    var data = disk.LoadSaveData();
                    Check(data != null && data.hasGameplay && data.gameplay != null, "進行保存");
                    _resumeSnapshot = data.gameplay;
                    Check(data.gameplay.quotaProgress == _quota.Progress
                        && data.gameplay.weeklyRules.fishCount == _rules.Capture().fishCount, "ノルマと掟の保存");
                    var fresh = new InventoryData.Inventory(disk);
                    Check(new UpgradeService(fresh, _root.Resolve<_Project.Scripts.Data.EconomyAssets>()).ShadowFishingEnabled,
                        "購入の再読込");
                    Check(fresh.GetCount(_progress.LastCaughtFishId.Value) == _inventory.GetCount(_progress.LastCaughtFishId.Value), "釣果の再読込");
                    _pause = _root.Resolve<ClockController>().Pause();
                    _load = _scenes.LoadSceneAsync("CampStage").AsTask();
                    SetPhase(5, 120);
                    break;
                case 5:
                    Check(_actor == null, "キャンプに影が残らない");
                    Check(_leavingLease != null && !_leavingLease.IsValid, "移動時の予約解放");
                    Check(_inventory.Items.Values.Sum() == _fishCount, "移動中の重複釣果なし");
                    _load = _scenes.LoadSceneAsync("Title").AsTask();
                    SetPhase(8, 120);
                    break;
                case 8:
                    var title = UnityEngine.Object.FindFirstObjectByType<TitleUIView>();
                    if (title == null) return;
                    // 起動時と同じ保存復元処理を通してから実際のボタンを押す
                    Check(_inventory.TryRestorePersistentData(new EconomySnapshotData(), out _), "所持品の初期化");
                    var apply = typeof(GameSaveCoordinator).GetMethod("TryApplySnapshot", BindingFlags.Instance | BindingFlags.NonPublic);
                    object[] args = { _resumeSnapshot, null };
                    Check((bool)apply.Invoke(_save, args), "保存状態の復元: " + args[1]);
                    Check(_inventory.Items.Values.Sum() == _fishCount && _quota.Progress == _resumeSnapshot.quotaProgress
                        && _rules.Capture().fishCount == _resumeSnapshot.weeklyRules.fishCount, "進行の復元");
                    Check(title.ContinueButton.gameObject.activeInHierarchy && title.ContinueButton.interactable, "続きからボタン");
                    title.ContinueButton.onClick.Invoke();
                    SetPhase(9, 120);
                    break;
                case 9:
                    if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "CampStage") return;
                    Check(_inventory.Items.Values.Sum() == _fishCount, "続きからの所持品");
                    Check(_root.Resolve<UpgradeService>().ShadowFishingEnabled, "続きからの強化");
                    Check(_save.TryRestoreWeekStart(out _), "週初め復帰");
                    Check(_inventory.Items.Values.Sum() == 0, "週初めの釣果へ復元");
                    _load = _scenes.LoadSceneAsync("FisshingStage").AsTask();
                    SetPhase(6, 120);
                    break;
                case 6:
                    if (_actor == null) return;
                    Check(Get<float>(_actor, "_remaining") >= 0f, "再入場時の待機");
                    Finish("成功：昼夜の釣果、主人公優先、保存再読込、キャンプ移動、週初め復帰");
                    break;
            }
        }
        catch (Exception ex) { Finish("失敗：" + ex); }
    }

    /// <summary>釣果前の所持数と進行を記録する</summary>
    private static void Snapshot()
    {
        _sawCast = _sawLanding = _sawRetrieve = false;
        _fishCount = _inventory.Items.Values.Sum();
        _quotaCount = _quota.Progress;
        _ruleCount = _rules.Capture().fishCount;
    }

    /// <summary>一匹分の所持品、対象ノルマ、掟への加算を確認する</summary>
    private static void VerifyCatch()
    {
        Check(_inventory.Items.Values.Sum() == _fishCount + 1, "釣果は一匹");
        var quota = _quota.CurrentQuota;
        int id = _progress.LastCaughtFishId.Value;
        bool quotaMatches = quota != null && (quota.Type == QuotaData.QuotaType.CatchFish
            || (quota.Type == QuotaData.QuotaType.CatchSpecialFish && quota.FishDefinition != null && quota.FishDefinition.ItemId == id));
        Check(_quota.Progress == _quotaCount + (quotaMatches ? 1 : 0), "ノルマ加算");
        var rule = _rules.Selected;
        bool ruleMatches = rule != null && rule.targetFish != null && rule.targetFish.ItemId == id
            && (rule.ruleType == RuleType.MustCatchFish || rule.ruleType == RuleType.CatchExactCount);
        Check(ruleMatches && _rules.Capture().fishCount == _ruleCount + 1, "指定魚の掟加算");
    }

    /// <summary>保存先を一時的に書込み不能にして釣果と進行の復元を確認する</summary>
    private static void VerifyFailedSave()
    {
        var storage = _root.Resolve<SaveService>();
        var pathField = Field(typeof(SaveService), "_savePath");
        int items = _inventory.Items.Values.Sum();
        int quota = _quota.Progress;
        int rule = _rules.Capture().fishCount;
        int? last = _progress.LastCaughtFishId;
        try
        {
            // 保存ファイルを親ディレクトリに指定すると書込みが失敗する
            pathField.SetValue(storage, System.IO.Path.Combine(_path, "invalid.json"));
            Check(!_save.TrySaveShadowCatch(_rules.Selected.targetFish.ItemId), "保存失敗を拒否");
        }
        finally { pathField.SetValue(storage, _path); }
        Check(_inventory.Items.Values.Sum() == items && _quota.Progress == quota
            && _rules.Capture().fishCount == rule && _progress.LastCaughtFishId == last, "保存失敗時の復元");
    }

    /// <summary>検証を終了して購読と予約を解放する</summary>
    private static void Finish(string result)
    {
        EditorApplication.update -= Tick;
        _playerReservation?.Dispose();
        _pause?.Dispose();
        _pause = null;
        _playerReservation = null;
        _phase = 0;
        _result = result + " / 一時保存先 " + _path;
        Debug.Log("影釣り検証 " + _result);
    }

    /// <summary>検証対象の非公開フィールドを取得する</summary>
    private static FieldInfo Field(Type type, string name) => type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>検証対象の状態を読み取る</summary>
    private static T Get<T>(object obj, string name) => (T)Field(obj.GetType(), name).GetValue(obj);

    /// <summary>失敗時に検証を停止する</summary>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
