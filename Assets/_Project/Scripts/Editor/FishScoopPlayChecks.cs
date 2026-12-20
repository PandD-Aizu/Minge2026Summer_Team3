using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Controller;
using Cysharp.Threading.Tasks;
using Fishing;
using InventoryData;
using LifetimeScopes;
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
using _Project.Scripts.Fishing;
using _Project.Scripts.Core;

/// <summary>一時セーブと実シーンで網の接近、入力、獲得と連打を確認する</summary>
public static class FishScoopPlayChecks
{
    private static Keyboard _keyboard;
    private static Inventory _inventory;
    private static FishingSpot.ShadowReservation _shadowReservation;
    private static SaveService _storage;
    private static string _savePath;
    private static bool _testedFailure;
    private static Task<bool> _load;
    private static int _phase;
    private static int _attempt;
    private static int _before;
    private static double _next;
    private static double _deadline;

    /// <summary>タイトルで再生中に一時セーブを作り、網の検証を始める</summary>
    /// <example>Tools → Validation → Fish Scoop Play Checkから実行する</example>
    [MenuItem("Tools/Validation/Fish Scoop Play Check")]
    public static void Run()
    {
        if (!EditorApplication.isPlaying || _phase != 0) throw new InvalidOperationException("再生中に一度だけ実行する");
        var root = UnityEngine.Object.FindFirstObjectByType<GameLifetimeScope>().Container;
        _storage = root.Resolve<SaveService>();
        _savePath = Path.Combine(Path.GetTempPath(), "fish-scoop-check-" + Guid.NewGuid() + ".json");
        typeof(SaveService).GetField("_savePath", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(_storage, _savePath);
        var save = root.Resolve<GameSaveCoordinator>();
        var progress = root.Resolve<GameProgress>();
        _inventory = root.Resolve<Inventory>();
        Check(save.BeginNewGame(), "新規開始");
        progress.SetStoryFlag(StoryFlag.FirstFishingCompleted);
        progress.SetStoryFlag(StoryFlag.FirstNightFishingCompleted);
        progress.BeginMainGame();
        Check(root.Resolve<TutorialController>().TryRestorePersistentData(
            new TutorialSaveData { step = (int)TutorialStep.Completed }, true, out _), "本編");
        var day = root.Resolve<DayStartController>();
        day.TryStartDay(day.MorningId);
        Check(_inventory.TryRestorePersistentData(new EconomySnapshotData { balance = 1000 }, out _), "検証残高");
        var upgrades = root.Resolve<UpgradeService>();
        var net = upgrades.Definitions.Single(x => x.Effect == UpgradeEffect.FishScoop);
        Check(upgrades.TryBuy(net, 0, out _), "網購入");
        // 週の掟とノルマを確定して会話による操作停止を解放する
        var rules = root.Resolve<WeeklyRuleService>();
        var catalog = root.Resolve<RuleData[]>();
        var rule = catalog.First(x => x != null && x.ruleType != RuleType.TutorialNarrative);
        var ruleState = new WeeklyRuleSaveData
        {
            week = 1, selectedId = rule.RuleId,
            candidates = catalog.Where(x => x != null && x.ruleType != RuleType.TutorialNarrative)
                .Select(x => x.RuleId).ToList()
        };
        Check(rules.Restore(ruleState), "掟確定");
        var quotas = root.Resolve<QuotaData[]>();
        int week = Array.FindIndex(quotas, q => q != null && q.Type == QuotaData.QuotaType.CatchFish);
        Check(week > 0, "魚数ノルマ");
        typeof(QuotaPresenter).GetMethod("IssueQuota", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(root.Resolve<QuotaPresenter>(), new object[] { week, 7, "一週間後の朝まで", false });
        Check(save.CaptureWeekStart(), "週初め保存");
        _keyboard = InputSystem.AddDevice<Keyboard>();
        _load = root.Resolve<SceneLoadService>().LoadSceneAsync("FisshingStage").AsTask();
        _attempt = 0;
        _testedFailure = false;
        _phase = 1;
        _next = 0;
        _deadline = EditorApplication.timeSinceStartup + 180;
        EditorApplication.update += Tick;
    }

    /// <summary>魚影への移動とK入力を段階的に検証する</summary>
    private static void Tick()
    {
        try
        {
            if (!EditorApplication.isPlaying) { Finish("再生終了"); return; }
            if (EditorApplication.timeSinceStartup > _deadline) throw new TimeoutException("段階 " + _phase);
            if (_load != null)
            {
                if (!_load.IsCompleted) return;
                Check(_load.GetAwaiter().GetResult(), "釣り場読み込み");
                _load = null;
                UnityEngine.Object.FindFirstObjectByType<Quota.QuotaView>()?.Hide();
            }
            // 週初めの掟画面を確定して検証用の操作を解放する
            var ruleView = UnityEngine.Object.FindFirstObjectByType<WeeklyRuleSelectionView>();
            if (ruleView != null && (GameObject)typeof(WeeklyRuleSelectionView)
                .GetField("_canvas", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(ruleView) != null)
            {
                typeof(WeeklyRuleSelectionView).GetMethod("Confirm", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(ruleView, new object[] { 0 });
                return;
            }
            if (EditorApplication.timeSinceStartup < _next) return;
            var player = UnityEngine.Object.FindFirstObjectByType<PlayerInputReader>();
            if (player == null || ((_phase != 3 && _phase != 7) && !player.CanStartGameplayAction)) return;
            switch (_phase)
            {
                case 1:
                    var spots = UnityEngine.Object.FindObjectsByType<FishingSpot>(FindObjectsSortMode.None);
                    Check(spots.Length > 0 && _attempt < spots.Length * 16, "接近できる通常魚");
                    var spot = spots[_attempt / 16];
                    int sample = _attempt++ % 16;
                    var offset = Quaternion.Euler(0, sample % 8 * 45, 0) * Vector3.forward * (sample < 8 ? 2f : 4f);
                    if (!NavMesh.SamplePosition(spot.transform.position + offset, out var hit, 1.5f, NavMesh.AllAreas)) return;
                    var controller = player.GetComponent<CharacterController>();
                    controller.enabled = false;
                    player.transform.position = hit.position + Vector3.up * 0.05f;
                    controller.enabled = true;
                    Physics.SyncTransforms();
                    Wait(0.4, 2);
                    break;
                case 2:
                    var nearby = UnityEngine.Object.FindObjectsByType<FishingSpot>(FindObjectsSortMode.None)
                        .Where(s => s.CanInteractShadow && s.TargetProvider != null &&
                            s.TargetProvider.IsCurrentFishAllowed() && !s.TargetProvider.FishDefinition.IsAbnormal)
                        .OrderBy(s => HorizontalDistance(s.CastPosition, player.transform.position)).FirstOrDefault();
                    if (nearby == null || !player.IsGrounded) { _phase = 1; return; }
                    _shadowReservation = nearby.TryReserveForShadow();
                    Check(_shadowReservation != null && _shadowReservation.IsValid, "影が先に予約");
                    _before = _inventory.Items.Values.Sum();
                    if (!_testedFailure) SetSavePath(Path.Combine(_savePath, "invalid.json"));
                    KeyEvent(Key.K);
                    Wait(0.1, 3);
                    break;
                case 3:
                    Check(!player.CanStartGameplayAction, "網の振り中は竿を開始できない");
                    KeyEvent(Key.J);
                    Wait(0.1, 7);
                    break;
                case 7:
                    KeyEvent();
                    Wait(0.8, 4);
                    break;
                case 4:
                    Check(!_shadowReservation.IsValid, "網が影の予約を引き継ぐ");
                    _shadowReservation.Dispose();
                    _shadowReservation = null;
                    if (!_testedFailure)
                    {
                        SetSavePath(_savePath);
                        Check(_inventory.Items.Values.Sum() == _before, "保存失敗で魚を増やさない");
                        _testedFailure = true;
                        Wait(0.2, 2);
                        break;
                    }
                    Check(_inventory.Items.Values.Sum() == _before + 1, "Kで一匹保存");
                    KeyEvent(Key.K);
                    Wait(0.2, 5);
                    break;
                case 5:
                    KeyEvent();
                    Wait(0.8, 6);
                    break;
                case 6:
                    Check(_inventory.Items.Values.Sum() == _before + 1, "クールダウン中の連打を拒否");
                    Finish("成功：共通の接近条件、影への割り込み、保存失敗、J競合、K獲得、連打拒否");
                    break;
            }
        }
        catch (Exception ex) { Finish("失敗 " + ex); }
    }

    /// <summary>検証用キーボードへ押下または解放を送る</summary>
    /// <param name="keys">押下中のキー 解放時は空</param>
    private static void KeyEvent(params Key[] keys) => InputSystem.QueueStateEvent(_keyboard, new KeyboardState(keys));

    /// <summary>二点の水平距離の二乗を返す</summary>
    /// <param name="a">魚影の位置</param>
    /// <param name="b">主人公の位置</param>
    /// <returns>水平距離の二乗</returns>
    private static float HorizontalDistance(Vector3 a, Vector3 b)
        => (a.x - b.x) * (a.x - b.x) + (a.z - b.z) * (a.z - b.z);

    /// <summary>検証中の保存先を切り替える</summary>
    /// <param name="path">一時保存先</param>
    private static void SetSavePath(string path)
        => typeof(SaveService).GetField("_savePath", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_storage, path);

    /// <summary>次の検証段階まで入力処理を待つ</summary>
    /// <param name="seconds">待機する実秒</param>
    /// <param name="phase">次の段階</param>
    private static void Wait(double seconds, int phase)
    {
        _next = EditorApplication.timeSinceStartup + seconds;
        _phase = phase;
    }

    /// <summary>期待値の不一致を通知する</summary>
    /// <param name="condition">検証結果</param>
    /// <param name="message">検証名</param>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    /// <summary>検証入力と更新購読を解放する</summary>
    /// <param name="result">検証結果</param>
    private static void Finish(string result)
    {
        EditorApplication.update -= Tick;
        if (_storage != null) SetSavePath(_savePath);
        _shadowReservation?.Dispose();
        _shadowReservation = null;
        if (_keyboard != null && _keyboard.added) InputSystem.RemoveDevice(_keyboard);
        _keyboard = null;
        _phase = 0;
        Debug.Log("網検証 " + result);
    }
}
