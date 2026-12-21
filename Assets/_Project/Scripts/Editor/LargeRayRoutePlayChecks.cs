using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using _Project.Scripts.Data.Enum;
using _Project.Scripts.Data.Fish;
using _Project.Scripts.Core;
using _Project.Scripts.Fishing;
using Controller;
using Cysharp.Threading.Tasks;
using InventoryData;
using LifetimeScopes;
using MiniGame;
using Quota;
using SaveSettings;
using SceneLoadServices;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Upgrades;
using VContainer;

/// <summary>赤ゑいの横断、岸からの入力、中断と保存を一時セーブで確認する</summary>
[InitializeOnLoad]
public static class LargeRayRoutePlayChecks
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string CleanupKey = "LargeRayRouteChecks.TempPath";
    private static Task<bool> _load;
    private static FishingSpot _spot;
    private static FishingFlowPresenter _flow;
    private static FishingInteractPresenter _selector;
    private static PlayerInputReader _player;
    private static SaveService _storage;
    private static GameSaveCoordinator _save;
    private static QuotaPresenter _quota;
    private static QuotaService _progress;
    private static Keyboard _keyboard;
    private static int _phase, _attempt;
    private static double _deadline, _until;
    private static Vector3 _start;
    private static FishingSpot[] _normal;
    private static bool _finished;
    private static Dictionary<MiniGameType, IMiniGameController> _controllers, _original;
    private static readonly List<MiniGameType> Calls = new();
    private static int _failAt;
    private static string _savePath;
    private static FishDefinition _fish;
    public static string Result { get; private set; } = "未実行";

    /// <summary>再生終了後に検証用ファイルだけを削除する</summary>
    static LargeRayRoutePlayChecks() => EditorApplication.playModeStateChanged += Cleanup;

    /// <summary>編集状態に戻ったとき一時ファイルを片付ける</summary>
    private static void Cleanup(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredEditMode) return;
        string path = SessionState.GetString(CleanupKey, "");
        if (path.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase)
            && Path.GetFileName(path).StartsWith("large-ray-route-check-", StringComparison.Ordinal)
            && File.Exists(path)) File.Delete(path);
        SessionState.EraseString(CleanupKey);
    }

    /// <summary>タイトル再生中に本編4週目と専用竿を一時保存先へ準備する</summary>
    [MenuItem("Tools/Validation/Large Ray Route Play Check")]
    public static void Run()
    {
        if (!EditorApplication.isPlaying || _phase != 0) throw new InvalidOperationException("タイトルの再生中に実行する");
        var root = UnityEngine.Object.FindFirstObjectByType<GameLifetimeScope>().Container;
        _storage = root.Resolve<SaveService>();
        string path = Path.Combine(Path.GetTempPath(), "large-ray-route-check-" + Guid.NewGuid() + ".json");
        _savePath = path;
        SessionState.SetString(CleanupKey, path);
        typeof(SaveService).GetField("_savePath", Private).SetValue(_storage, path);
        _save = root.Resolve<GameSaveCoordinator>();
        _quota = root.Resolve<QuotaPresenter>();
        _progress = root.Resolve<QuotaService>();
        Check(_save.BeginNewGame(), "新規開始");
        var game = root.Resolve<GameProgress>();
        game.SetStoryFlag(StoryFlag.FirstFishingCompleted);
        game.SetStoryFlag(StoryFlag.FirstNightFishingCompleted);
        game.BeginMainGame();
        Check(root.Resolve<TutorialController>().TryRestorePersistentData(
            new TutorialSaveData { step = (int)TutorialStep.Completed }, true, out _), "本編");
        var rules = root.Resolve<WeeklyRuleService>();
        var catalog = root.Resolve<RuleData[]>();
        var rule = catalog.First(x => x != null && x.ruleType != RuleType.TutorialNarrative);
        Check(rules.Restore(new WeeklyRuleSaveData
        {
            week = 4, selectedId = rule.RuleId,
            candidates = catalog.Where(x => x != null && x.ruleType != RuleType.TutorialNarrative).Select(x => x.RuleId).ToList()
        }), "掟");
        typeof(QuotaPresenter).GetMethod("IssueQuota", Private).Invoke(_quota, new object[] { 4, 7, "一週間後の朝まで", false });
        Check(root.Resolve<Inventory>().TryRestorePersistentData(new EconomySnapshotData { balance = 100000 }, out _), "残高");
        var shop = root.Resolve<ExchangePoint.ExchangePointService>();
        Check(shop.TryBuy(shop.Catalog.FindById(UpgradeService.LargeFishingGearItemId), 1, out _), "専用竿");
        _keyboard = InputSystem.AddDevice<Keyboard>();
        _load = root.Resolve<SceneLoadService>().LoadSceneAsync("FisshingStage").AsTask();
        _attempt = 0;
        _finished = false;
        Result = "実行中";
        Phase(1, 120);
        EditorApplication.update += Tick;
    }

    /// <summary>検証段階と制限時間を設定する</summary>
    private static void Phase(int phase, double seconds)
    {
        _phase = phase;
        _deadline = EditorApplication.timeSinceStartup + seconds;
    }

    /// <summary>実シーンで魚影移動、J選択、開始、中断、保存を順に調べる</summary>
    private static void Tick()
    {
        try
        {
            if (!EditorApplication.isPlaying) { Finish("再生終了"); return; }
            double now = EditorApplication.timeSinceStartup;
            if (now > _deadline) throw new TimeoutException("段階 " + _phase);
            if (now < _until) return;
            switch (_phase)
            {
                case 1:
                    if (!_load.IsCompleted) return;
                    Check(_load.GetAwaiter().GetResult(), "釣り場");
                    UnityEngine.Object.FindFirstObjectByType<QuotaView>()?.Hide();
                    _spot = UnityEngine.Object.FindObjectsByType<FishingSpot>(FindObjectsSortMode.None)
                        .FirstOrDefault(x => x.TargetProvider != null && x.TargetProvider.IsSpecialSpot);
                    // シーン遷移中に旧シーンの主人公を取得しない
                    if (_spot == null) return;
                    _player = UnityEngine.Object.FindObjectsByType<PlayerInputReader>(FindObjectsSortMode.None)
                        .FirstOrDefault(x => x.gameObject.scene == _spot.gameObject.scene);
                    if (_player == null || _spot == null || !_spot.CanOfferLargeRay) return;
                    var scope = UnityEngine.Object.FindFirstObjectByType<FishingSceneLifetimeScope>().Container;
                    _flow = scope.Resolve<FishingFlowPresenter>();
                    _selector = scope.Resolve<FishingInteractPresenter>();
                    _normal = UnityEngine.Object.FindObjectsByType<FishingSpot>(FindObjectsSortMode.None)
                        .Where(x => x != _spot && x.TargetProvider != null && !x.TargetProvider.IsSpecialSpot).ToArray();
                    Check(!_spot.CanReserveForScoop && !_spot.CanReserveForShadow, "補助釣り除外");
                    _start = _spot.CastPosition;
                    _until = now + 1;
                    Phase(2, 30);
                    break;
                case 2:
                    Check(Vector3.Distance(_start, _spot.CastPosition) > 0.5f, "横断移動");
                    Phase(3, 90);
                    break;
                case 3:
                    // 通常魚と水面が同時に届く岸を実際の接近判定で探す
                    if (!_player.CanStartGameplayAction) return;
                    Check(_attempt < _normal.Length * 12, "通常魚と赤ゑいの重複地点");
                    var normal = _normal[_attempt / 12];
                    var offset = Quaternion.Euler(0, (_attempt % 12) * 30, 0) * Vector3.forward * 3f;
                    _attempt++;
                    if (!NavMesh.SamplePosition(normal.CastPosition + offset, out var hit, 2f, NavMesh.AllAreas)) return;
                    var controller = _player.GetComponent<CharacterController>();
                    controller.enabled = false;
                    _player.transform.position = hit.position + Vector3.up * 0.05f;
                    controller.enabled = true;
                    Physics.SyncTransforms();
                    _until = now + 0.6;
                    Phase(4, 10);
                    break;
                case 4:
                    if (!UnityEngine.Object.ReferenceEquals(_player, null) && _player.IsGrounded
                        && NormalNearby() && _spot.TryGetLargeRayCast(_player, out _))
                    {
                        KeyDown(Key.J);
                        Phase(5, 10);
                    }
                    else Phase(3, 90);
                    break;
                case 5:
                    KeyUp();
                    Check(Get<bool>(_selector, "_selecting"), "Jで対象選択");
                    KeyDown(Key.W);
                    Phase(6, 10);
                    break;
                case 6:
                    KeyUp();
                    Check(Get<bool>(_selector, "_chooseSpecial"), "赤ゑいを選択");
                    KeyDown(Key.J);
                    Phase(7, 15);
                    break;
                case 7:
                    KeyUp();
                    Check(_flow.IsFishing, "専用魚の予約とキャスト");
                    Phase(8, 60);
                    break;
                case 8:
                    Check(_flow.IsFishing, "合わせ前に釣りが終了");
                    if (_flow.State != FishingState.Biting) return;
                    KeyDown(Key.J);
                    Phase(9, 15);
                    break;
                case 9:
                    KeyUp();
                    if (_flow.State != FishingState.Playing) return;
                    KeyDown(Key.Escape);
                    Phase(10, 15);
                    break;
                case 10:
                    KeyUp();
                    if (_flow.IsFishing) return;
                    Check(_spot.CanOfferLargeRay, "中断後の再受付");
                    _start = _spot.CastPosition;
                    _until = now + 1;
                    Phase(11, 45);
                    break;
                case 11:
                    Check(Vector3.Distance(_start, _spot.CastPosition) > 0.25f, "中断後の水面経路への復帰");
                    InstallControllers();
                    _failAt = 2;
                    Calls.Clear();
                    StartSpecial();
                    Phase(12, 60);
                    break;
                case 12:
                    if (_flow.State != FishingState.Biting) return;
                    KeyDown(Key.J);
                    Phase(13, 60);
                    break;
                case 13:
                    KeyUp();
                    if (_flow.IsFishing) return;
                    Check(Calls.SequenceEqual(new[] { MiniGameType.Rotation, MiniGameType.Gauge, MiniGameType.TidalRoute })
                        && _progress.Progress == 0, "途中失敗で釣果なし");
                    if (!_player.CanStartGameplayAction || !_spot.CanOfferLargeRay) return;
                    _failAt = -1;
                    Calls.Clear();
                    typeof(SaveService).GetField("_savePath", Private).SetValue(_storage, Path.Combine(_savePath, "invalid.json"));
                    StartSpecial();
                    Phase(14, 60);
                    break;
                case 14:
                    if (_flow.State != FishingState.Biting) return;
                    KeyDown(Key.J);
                    Phase(15, 60);
                    break;
                case 15:
                    KeyUp();
                    if (_flow.IsFishing) return;
                    typeof(SaveService).GetField("_savePath", Private).SetValue(_storage, _savePath);
                    Check(Calls.Count == 4 && _progress.Progress == 0, "保存失敗で進捗を戻す");
                    if (!_player.CanStartGameplayAction || !_spot.CanOfferLargeRay) return;
                    Calls.Clear();
                    StartSpecial();
                    Phase(16, 60);
                    break;
                case 16:
                    if (_flow.State != FishingState.Biting) return;
                    KeyDown(Key.J);
                    Phase(17, 60);
                    break;
                case 17:
                    KeyUp();
                    if (_flow.IsFishing) return;
                    Check(Calls.SequenceEqual(new[] { MiniGameType.Rotation, MiniGameType.Gauge,
                        MiniGameType.TidalRoute, MiniGameType.Ripple }), "4連戦の順序");
                    var saved = _storage.LoadSaveData();
                    Check(saved.gameplay.gameCleared && saved.gameplay.quotaProgress == 1
                        && saved.gameplay.economy.ownedItems.Count(x => x.itemId == 1026 && x.count == 1) == 1
                        && _progress.Progress == 1 && !_save.TrySaveFinalCatch(_fish), "一度だけのクリア保存");
                    Finish("合格");
                    break;
            }
        }
        catch (Exception ex) { Finish("失敗 " + ex); }
    }

    /// <summary>通常魚の接近判定が一つ以上あるか確認する</summary>
    private static bool NormalNearby() => _normal.Any(x => x != null && x.CanInteractShadow && x.TargetProvider.FishDefinition != null);

    /// <summary>専用魚を再予約してキャストを始める</summary>
    private static void StartSpecial()
    {
        _fish = _spot.TargetProvider.GetFishForCatch();
        _flow.StartFishing(_fish, _spot, _spot.TargetProvider);
        Check(_flow.IsFishing, "専用魚の再挑戦");
    }

    /// <summary>検証中だけゲーム結果を制御する実行元を登録する</summary>
    private static void InstallControllers()
    {
        var games = typeof(FishingFlowPresenter).GetField("_games", Private).GetValue(_flow);
        var registry = typeof(MiniGameFlowPresenter).GetField("_registry", Private).GetValue(games);
        _controllers = (Dictionary<MiniGameType, IMiniGameController>)typeof(MiniGameRegistry)
            .GetField("_controllers", Private).GetValue(registry);
        _original = new Dictionary<MiniGameType, IMiniGameController>(_controllers);
        foreach (var pair in _original) _controllers[pair.Key] = new CheckController(pair.Value);
    }

    /// <summary>設定の検証は実行元へ委ね、成績だけを制御する</summary>
    private sealed class CheckController : IMiniGameController
    {
        private readonly IMiniGameController _source;
        public MiniGameType GameType => _source.GameType;
        public CheckController(IMiniGameController source) => _source = source;
        public bool CanPlay(MiniGameSettings settings) => _source.CanPlay(settings);
        public async UniTask<MiniGameResult> PlayAsync(MiniGameSettings settings, FishDefinition fish, CancellationToken cancellation)
        {
            int index = Calls.Count;
            Calls.Add(GameType);
            await UniTask.Delay(250, cancellationToken: cancellation);
            return index == _failAt ? MiniGameResult.Miss : MiniGameResult.Good;
        }
    }

    /// <summary>入力システムへキー押下を送る</summary>
    private static void KeyDown(Key key)
    {
        InputSystem.QueueStateEvent(_keyboard, new KeyboardState(key));
        _until = EditorApplication.timeSinceStartup + 0.35;
    }

    /// <summary>キーを解放する</summary>
    private static void KeyUp() => InputSystem.QueueStateEvent(_keyboard, new KeyboardState());

    /// <summary>非公開の検証対象状態を読む</summary>
    private static T Get<T>(object target, string name) => (T)target.GetType().GetField(name, Private).GetValue(target);

    /// <summary>条件が成立しなければ検証を失敗させる</summary>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    /// <summary>検証を終了して再生を停止する</summary>
    private static void Finish(string result)
    {
        if (_finished) return;
        _finished = true;
        EditorApplication.update -= Tick;
        if (_controllers != null && _original != null)
        {
            foreach (var pair in _original) _controllers[pair.Key] = pair.Value;
            _controllers = null;
            _original = null;
        }
        if (_storage != null && _savePath != null)
            typeof(SaveService).GetField("_savePath", Private).SetValue(_storage, _savePath);
        if (_keyboard != null && _keyboard.added) InputSystem.RemoveDevice(_keyboard);
        _keyboard = null;
        _phase = 0;
        Result = result;
        Debug.Log("赤ゑい横断検証 " + result);
        EditorApplication.isPlaying = false;
    }
}
