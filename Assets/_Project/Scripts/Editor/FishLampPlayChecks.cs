using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using _Project.Scripts.Core;
using Controller;
using Cysharp.Threading.Tasks;
using Fishing;
using InventoryData;
using LifetimeScopes;
using Quota;
using R3;
using SaveSettings;
using SceneLoadServices;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using VContainer;

/// <summary>一時セーブで集魚灯の設置から復元までを実シーンで確認する</summary>
public static class FishLampPlayChecks
{
    private static IObjectResolver _root;
    private static FishLampService _lamp;
    private static GameSaveCoordinator _save;
    private static GameProgress _progress;
    private static Inventory _inventory;
    private static SceneLoadService _scenes;
    private static Task<bool> _load;
    private static int _phase;
    private static double _deadline;
    private static double _pauseUntil;
    private static float _pausedTime;
    private static string _path;
    private static int _itemsBefore;
    private static FishLampSaveData _placed;
    private static FishLampSaveData _full;
    private static int _placementAttempt;
    private static int _quotaBefore;
    private static int _ruleBefore;
    private static bool _ruleWasViolated;
    private static Keyboard _keyboard;
    private static List<int> _collected;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>タイトルのPlay中に実シーン検証を開始する</summary>
    [MenuItem("Tools/Validation/Fish Lamp Play Check")]
    public static void Run()
    {
        if (!EditorApplication.isPlaying || _phase != 0) throw new InvalidOperationException("Play中に一度だけ実行する");
        _root = UnityEngine.Object.FindFirstObjectByType<GameLifetimeScope>().Container;
        var storage = _root.Resolve<SaveService>();
        _path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fish-lamp-check-" + Guid.NewGuid() + ".json");
        typeof(SaveService).GetField("_savePath", Private).SetValue(storage, _path);
        _save = _root.Resolve<GameSaveCoordinator>();
        _progress = _root.Resolve<GameProgress>();
        _inventory = _root.Resolve<Inventory>();
        _lamp = _root.Resolve<FishLampService>();
        _scenes = _root.Resolve<SceneLoadService>();
        Check(_save.BeginNewGame(), "新規開始");
        _progress.SetStoryFlag(StoryFlag.FirstFishingCompleted);
        _progress.SetStoryFlag(StoryFlag.FirstNightFishingCompleted);
        _progress.BeginMainGame();
        Check(_root.Resolve<TutorialController>().TryRestorePersistentData(
            new TutorialSaveData { step = (int)TutorialStep.Completed }, true, out _), "本編");
        var day = _root.Resolve<DayStartController>();
        day.TryStartDay(day.MorningId);
        Check(_inventory.TryRestorePersistentData(new EconomySnapshotData { balance = 500 }, out _), "検証残高");
        var shop = _root.Resolve<ExchangePoint.ExchangePointService>();
        var definition = shop.Catalog.FindById(FishLampService.ItemId);
        Check(!_lamp.TryArm(), "未購入の装備を拒否");
        Check(shop.TryBuy(definition, 3, out _) && _inventory.GetCount(FishLampService.ItemId) == 3, "3個購入");
        Check(!_lamp.Armed, "購入だけでは装備しない");
        var rules = _root.Resolve<WeeklyRuleService>();
        var catalog = _root.Resolve<RuleData[]>();
        var mustCatch = catalog.Single(x => x.ruleType == RuleType.MustCatchFish);
        int morning = (int)Math.Floor((_progress.GameSeconds.CurrentValue - 25200d) / 86400d);
        var ruleState = new WeeklyRuleSaveData
        {
            week = 1, selectedId = mustCatch.RuleId,
            candidates = catalog.Where(x => x != null && x.ruleType != RuleType.TutorialNarrative)
                .Select(x => x.RuleId).ToList()
        };
        ruleState.effects.Add(new WeeklyRuleEffectData
        {
            kind = WeeklyRuleEffect.OnlyFish, itemId = mustCatch.targetFish.ItemId,
            startMorning = morning, endMorning = morning + 1
        });
        Check(rules.Restore(ruleState), "指定魚の掟");
        var quotas = _root.Resolve<QuotaData[]>();
        int week = Array.FindIndex(quotas, q => q != null && q.Type == QuotaData.QuotaType.CatchFish);
        Check(week > 0, "魚数ノルマ");
        var presenter = _root.Resolve<QuotaPresenter>();
        typeof(QuotaPresenter).GetMethod("IssueQuota", Private)
            .Invoke(presenter, new object[] { week, 7, "一週間後の朝まで", false });
        Check(_save.CaptureWeekStart(), "週初め保存");
        _placementAttempt = 0;
        _load = _scenes.LoadSceneAsync("FisshingStage").AsTask();
        _keyboard = InputSystem.AddDevice<Keyboard>();
        SetPhase(20);
        EditorApplication.update += Tick;
    }

    /// <summary>検証の次段階に期限を設定する</summary>
    private static void SetPhase(int phase)
    {
        _phase = phase;
        _deadline = EditorApplication.timeSinceStartup + 120;
    }

    /// <summary>購入、設置、蓄積、回収失敗、保存復元、往復を順に確認する</summary>
    private static void Tick()
    {
        try
        {
            if (!EditorApplication.isPlaying) { Finish("再生終了"); return; }
            if (EditorApplication.timeSinceStartup > _deadline) throw new TimeoutException("段階 " + _phase);
            if (_load != null)
            {
                if (!_load.IsCompleted) return;
                Check(_load.GetAwaiter().GetResult(), "シーン読み込み");
                _load = null;
                UnityEngine.Object.FindFirstObjectByType<Quota.QuotaView>()?.Hide();
            }
            switch (_phase)
            {
                case 20:
                    if (UnityEngine.Object.FindFirstObjectByType<PlayerInputReader>() == null) return;
                    QueueKey(Key.F);
                    SetPhase(21);
                    break;
                case 21:
                    if (EditorApplication.timeSinceStartup < _settleUntil) return;
                    QueueKey();
                    var view = UnityEngine.Object.FindFirstObjectByType<InventoryView>();
                    Check(view != null && view.gameObject.activeInHierarchy, "F入力で道具画面を開く");
                    view.Navigation.SelectTab(0);
                    view.Navigation.SelectFirst();
                    Check(view.Navigation.SelectedItem != null, "集魚灯の表示枠を選択");
                    SetPhase(22);
                    break;
                case 22:
                    if (EditorApplication.timeSinceStartup < _settleUntil) return;
                    QueueKey(Key.J);
                    SetPhase(23);
                    break;
                case 23:
                    if (EditorApplication.timeSinceStartup < _settleUntil) return;
                    QueueKey();
                    Check(_lamp.Armed && !_lamp.Placed, "道具選択で装備し同じJでは設置しない");
                    SetPhase(1);
                    break;
                case 1:
                    if (EditorApplication.timeSinceStartup < _settleUntil) return;
                    var player = UnityEngine.Object.FindFirstObjectByType<PlayerInputReader>();
                    if (player == null || player.IsMenuOpen) return;
                    var providers = UnityEngine.Object.FindObjectsByType<FishingTargetProvider>(FindObjectsSortMode.None);
                    var controller = player.GetComponent<CharacterController>();
                    Check(controller != null, "主人公の接地判定");
                    Check(providers.Length > 0 && _placementAttempt < providers.Length * 8, "設置候補");
                    var provider = providers[_placementAttempt / 8];
                    var offset = Quaternion.Euler(0, (_placementAttempt % 8) * 45, 0) * Vector3.forward * 4;
                    _placementAttempt++;
                    if (!NavMesh.SamplePosition(provider.transform.position + offset, out var hit, 2f, NavMesh.AllAreas)) return;
                    controller.enabled = false;
                    player.transform.position = hit.position + Vector3.up * 0.05f;
                    controller.enabled = true;
                    Physics.SyncTransforms();
                    _settleUntil = EditorApplication.timeSinceStartup + 0.25;
                    SetPhase(10);
                    break;
                case 10:
                    if (EditorApplication.timeSinceStartup < _settleUntil) return;
                    var currentPlayer = UnityEngine.Object.FindFirstObjectByType<PlayerInputReader>();
                    if (!currentPlayer.CanStartGameplayAction) return;
                    QueueKey(Key.J);
                    SetPhase(12);
                    break;
                case 12:
                    if (EditorApplication.timeSinceStartup < _settleUntil) return;
                    QueueKey();
                    var placedPlayer = UnityEngine.Object.FindFirstObjectByType<PlayerInputReader>();
                    if (!_lamp.Placed)
                    {
                        SetPhase(1);
                        return;
                    }
                    Check(_lamp.Placed && _lamp.Count == 0, "岸への設置");
                    Check(_inventory.GetCount(FishLampService.ItemId) == 2, "Jでの設置時に1個消費");
                    Check(!_save.TryPlaceFishLamp(placedPlayer.GetComponent<CharacterController>()) && _lamp.TryArm(), "二台目を装備できる");
                    _placed = _lamp.Capture();
                    var secondPose = new Pose(new Vector3(_placed.position[0], _placed.position[1], _placed.position[2]) + Vector3.right * 2,
                        Quaternion.Euler(0, _placed.yaw, 0));
                    Check(!_lamp.TryPlace(_placed.spotId, secondPose, secondPose.position,
                        new System.Collections.Generic.List<int>(_placed.candidateIds), () => false)
                        && _lamp.Armed && _inventory.GetCount(FishLampService.ItemId) == 2
                        && _lamp.PlacementCount == 1, "保存失敗で所持数と設置を戻す");
                    Check(_lamp.TryPlace(_placed.spotId, secondPose,
                        new Vector3(_placed.waterPosition[0], _placed.waterPosition[1], _placed.waterPosition[2]),
                        new System.Collections.Generic.List<int>(_placed.candidateIds), () => _save.SaveManual())
                        && _lamp.PlacementCount == 2 && _inventory.GetCount(FishLampService.ItemId) == 1, "二台目の設置と消費");
                    var multipleDisk = _root.Resolve<SaveService>().LoadSaveData();
                    _lamp.Restore(null);
                    var multipleRestore = typeof(GameSaveCoordinator).GetMethod("TryApplySnapshot", Private);
                    object[] multipleArgs = { multipleDisk.gameplay, null };
                    Check((bool)multipleRestore.Invoke(_save, multipleArgs) && _lamp.PlacementCount == 2
                        && _inventory.GetCount(FishLampService.ItemId) == 1, "複数灯と残数の再読込");
                    _lamp.Restore(_placed);
                    _progress.AdvanceGameTimeSeconds(FishLampService.Interval);
                    Check(_lamp.Count == 1, "最初の期限");
                    var partial = _lamp.Capture();
                    Check(_save.SaveManual(), "途中保存");
                    var partialDisk = _root.Resolve<SaveService>().LoadSaveData();
                    _lamp.Restore(null);
                    var restore = typeof(GameSaveCoordinator).GetMethod("TryApplySnapshot", Private);
                    object[] partialArgs = { partialDisk.gameplay, null };
                    Check((bool)restore.Invoke(_save, partialArgs)
                        && JsonUtility.ToJson(_lamp.Capture()) == JsonUtility.ToJson(partial), "途中保存の再開");
                    _pauseUntil = EditorApplication.timeSinceStartup + 1;
                    _pausedTime = _progress.GameSeconds.CurrentValue;
                    _pause = _root.Resolve<ClockController>().Pause();
                    SetPhase(2);
                    break;
                case 2:
                    if (EditorApplication.timeSinceStartup < _pauseUntil) return;
                    Check(_progress.GameSeconds.CurrentValue == _pausedTime && _lamp.Count == 1, "停止中の蓄積");
                    _pause.Dispose(); _pause = null;
                    _load = _scenes.LoadSceneAsync("CampStage").AsTask();
                    SetPhase(3);
                    break;
                case 3:
                    var campState = _lamp.Capture();
                    _lamp.Restore(null);
                    Check(_lamp.TryArm(), "キャンプでの手持ち");
                    var campPlayer = UnityEngine.Object.FindFirstObjectByType<PlayerInputReader>();
                    Check(campPlayer != null && !_save.TryPlaceFishLamp(campPlayer.GetComponent<CharacterController>())
                        && _lamp.Armed, "釣り場外の設置を拒否");
                    _lamp.Restore(campState);
                    Check(JsonUtility.ToJson(_lamp.Capture()) == JsonUtility.ToJson(campState), "途中状態の復元");
                    _progress.AdvanceGameTimeSeconds(FishLampService.Interval * 5);
                    Check(_lamp.Count == 3 && _lamp.Capture().nextSeconds == 0, "キャンプで満杯");
                    Check(_save.SaveManual(), "手動保存");
                    _full = _lamp.Capture();
                    _lamp.Restore(null);
                    var disk = _root.Resolve<SaveService>().LoadSaveData();
                    var apply = typeof(GameSaveCoordinator).GetMethod("TryApplySnapshot", Private);
                    object[] args = { disk.gameplay, null };
                    Check((bool)apply.Invoke(_save, args) && JsonUtility.ToJson(_lamp.Capture()) == JsonUtility.ToJson(_full), "保存再読込");
                    _load = _scenes.LoadSceneAsync("FisshingStage").AsTask();
                    SetPhase(4);
                    break;
                case 4:
                    // 回収操作と通常釣りの競合を実際の入力経路で確認する
                    var collector = UnityEngine.Object.FindFirstObjectByType<PlayerInputReader>();
                    if (collector == null || !collector.CanStartGameplayAction) return;
                    var controllerToMove = collector.GetComponent<CharacterController>();
                    controllerToMove.enabled = false;
                    collector.transform.position = new Vector3(_placed.position[0], _placed.position[1], _placed.position[2]) + Vector3.up * 0.05f;
                    controllerToMove.enabled = true;
                    Physics.SyncTransforms();
                    _settleUntil = EditorApplication.timeSinceStartup + 0.25;
                    SetPhase(11);
                    break;
                case 11:
                    if (EditorApplication.timeSinceStartup < _settleUntil) return;
                    _itemsBefore = _inventory.Items.Values.Sum();
                    var quotaService = _root.Resolve<Quota.QuotaService>();
                    var ruleService = _root.Resolve<WeeklyRuleService>();
                    _collected = _lamp.Capture().fishIds.ToList();
                    _quotaBefore = quotaService.Progress;
                    _ruleBefore = ruleService.Capture().fishCount;
                    _ruleWasViolated = ruleService.Capture().violated;
                    var storage = _root.Resolve<SaveService>();
                    var path = typeof(SaveService).GetField("_savePath", Private);
                    try
                    {
                        path.SetValue(storage, System.IO.Path.Combine(_path, "invalid.json"));
                        Check(!_save.TryCollectFishLamp() && _lamp.Count == 3
                            && _inventory.Items.Values.Sum() == _itemsBefore, "保存失敗の復元");
                    }
                    finally { path.SetValue(storage, _path); }
                    var nearbyPlayer = UnityEngine.Object.FindFirstObjectByType<PlayerInputReader>();
                    Check(nearbyPlayer.CanStartGameplayAction, "回収入力");
                    Dispatch(nearbyPlayer);
                    Check(_lamp.Count == 0
                        && _inventory.Items.Values.Sum() == _itemsBefore + 3, "三匹回収");
                    var quota = quotaService.CurrentQuota;
                    int quotaMatches = _collected.Count(id => quota != null &&
                        (quota.Type == QuotaData.QuotaType.CatchFish ||
                        (quota.Type == QuotaData.QuotaType.CatchSpecialFish && quota.FishDefinition?.ItemId == id)));
                    Check(quotaService.Progress == _quotaBefore + quotaMatches, "対象ノルマ加算");
                    var rule = ruleService.Selected;
                    int ruleMatches = _ruleWasViolated ? 0 : _collected.Count(id => rule?.targetFish?.ItemId == id &&
                        (rule.ruleType == RuleType.MustCatchFish || rule.ruleType == RuleType.CatchExactCount));
                    if (rule?.ruleType == RuleType.CatchExactCount)
                        ruleMatches = Math.Min(ruleMatches, Math.Max(0, rule.requireCount + 1 - _ruleBefore));
                    Check(quotaMatches == 3 && ruleMatches == 3, "対象魚を三匹用意");
                    Check(ruleService.Capture().fishCount == _ruleBefore + ruleMatches, "対象の掟加算");
                    Check(!_save.TryCollectFishLamp() && _inventory.Items.Values.Sum() == _itemsBefore + 3, "連打拒否");
                    _progress.AdvanceGameTimeSeconds(FishLampService.Interval);
                    Check(_lamp.Count == 1, "回収後の再蓄積");
                    Check(_save.TryRestoreWeekStart(out _), "週初め復帰");
                    Check(!_lamp.Placed && _inventory.GetCount(FishLampService.ItemId) == 3
                        && _inventory.Items.Values.Sum() == _itemsBefore + 2, "週初めの残数と設置状態");
                    Finish("成功：設置、停止、蓄積、キャンプ往復、再読込、保存失敗、回収、週初め復帰");
                    break;
            }
        }
        catch (Exception ex) { Finish("失敗 " + ex); }
    }

    private static IDisposable _pause;
    private static double _settleUntil;

    /// <summary>検証用キーボードからキーの押下または解放を入力システムへ送る</summary>
    /// <param name="keys">押下中のキー 解放時は空</param>
    /// <example>Jを押した後の段階で空配列を送る</example>
    private static void QueueKey(params Key[] keys)
    {
        InputSystem.QueueStateEvent(_keyboard, new KeyboardState(keys));
        _settleUntil = EditorApplication.timeSinceStartup + 0.35;
    }

    /// <summary>通常の調べる操作を呼び、釣り開始通知へ流れないことを確認する</summary>
    private static void Dispatch(PlayerInputReader player)
    {
        int normalInteractions = 0;
        using (player.OnInteractPressed.Subscribe(_ => normalInteractions++))
            typeof(PlayerInputReader).GetMethod("DispatchInteract", Private).Invoke(player, null);
        Check(normalInteractions == 0, "通常釣りへの入力流出なし");
    }

    /// <summary>期待値に反したら検証を止める</summary>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    /// <summary>検証購読と時計停止を解除して結果を記録する</summary>
    private static void Finish(string result)
    {
        EditorApplication.update -= Tick;
        _pause?.Dispose(); _pause = null;
        if (_keyboard != null && _keyboard.added) InputSystem.RemoveDevice(_keyboard);
        _keyboard = null;
        _phase = 0;
        Debug.Log("集魚灯検証 " + result);
    }
}
