using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Controller;
using Cysharp.Threading.Tasks;
using DodgeLogic;
using Dialogue;
using InventoryData;
using LifetimeScopes;
using Quota;
using SaveSettings;
using SceneLoadServices;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Upgrades;
using VContainer;
using _Project.Scripts.Core;

/// <summary>一時セーブと入力システムで回避の購入、移動、待機とシーン移動を確認する</summary>
public static class DodgeStepPlayChecks
{
    private static DodgeCooldownService _cooldown;
    private static ClockController _clock;
    private static IDisposable _pause;
    private static Keyboard _keyboard;
    private static SceneLoadService _scenes;
    private static Task<bool> _load;
    private static UpgradeService _upgrades;
    private static int _phase;
    private static double _next;
    private static double _deadline;
    private static Vector3 _origin;
    private static float _pausedRemaining;

    /// <summary>タイトルの再生中に回避の実シーン検証を開始する</summary>
    /// <example>Tools → Validation → Dodge Step Play Checkから実行する</example>
    [MenuItem("Tools/Validation/Dodge Step Play Check")]
    public static void Run()
    {
        if (!EditorApplication.isPlaying || _phase != 0) throw new InvalidOperationException("再生中に一度だけ実行する");
        var root = UnityEngine.Object.FindFirstObjectByType<GameLifetimeScope>().Container;
        var storage = root.Resolve<SaveService>();
        typeof(SaveService).GetField("_savePath", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(storage, Path.Combine(Path.GetTempPath(), "dodge-check-" + Guid.NewGuid() + ".json"));
        var save = root.Resolve<GameSaveCoordinator>();
        var progress = root.Resolve<GameProgress>();
        Check(save.BeginNewGame(), "新規開始");
        progress.SetStoryFlag(StoryFlag.FirstFishingCompleted);
        progress.SetStoryFlag(StoryFlag.FirstNightFishingCompleted);
        progress.BeginMainGame();
        Check(root.Resolve<TutorialController>().TryRestorePersistentData(
            new TutorialSaveData { step = (int)TutorialStep.Completed }, true, out _), "本編");
        var day = root.Resolve<DayStartController>();
        day.TryStartDay(day.MorningId);
        var rules = root.Resolve<WeeklyRuleService>();
        var catalog = root.Resolve<RuleData[]>();
        var rule = catalog.First(x => x != null && x.ruleType != RuleType.TutorialNarrative);
        Check(rules.Restore(new WeeklyRuleSaveData
        {
            week = 1, selectedId = rule.RuleId,
            candidates = catalog.Where(x => x != null && x.ruleType != RuleType.TutorialNarrative)
                .Select(x => x.RuleId).ToList()
        }), "掟");
        var quotas = root.Resolve<QuotaData[]>();
        int week = Array.FindIndex(quotas, q => q != null && q.Type == QuotaData.QuotaType.CatchFish);
        Check(week > 0, "ノルマ");
        typeof(QuotaPresenter).GetMethod("IssueQuota", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(root.Resolve<QuotaPresenter>(), new object[] { week, 7, "一週間後の朝まで", false });
        var inventory = root.Resolve<Inventory>();
        Check(inventory.TryRestorePersistentData(new EconomySnapshotData { balance = 2000 }, out _), "検証残高");
        _upgrades = root.Resolve<UpgradeService>();
        _cooldown = root.Resolve<DodgeCooldownService>();
        _clock = root.Resolve<ClockController>();
        _scenes = root.Resolve<SceneLoadService>();
        Check(!_upgrades.DodgeStepEnabled && _cooldown.Remaining == 0f, "初期状態");
        _keyboard = InputSystem.AddDevice<Keyboard>();
        _load = _scenes.LoadSceneAsync("CampStage").AsTask();
        _phase = 1;
        _next = 0;
        _deadline = EditorApplication.timeSinceStartup + 120;
        EditorApplication.update += Tick;
    }

    /// <summary>Space入力とシーン間の待機状態を順に確認する</summary>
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
                UnityEngine.Object.FindFirstObjectByType<QuotaView>()?.Hide();
            }
            if (EditorApplication.timeSinceStartup < _next) return;
            var player = UnityEngine.Object.FindFirstObjectByType<PlayerInputReader>();
            if (player != null && player.IsGameplayInputBlocked)
            {
                var dialogueScope = UnityEngine.Object.FindFirstObjectByType<GameplayDialogueLifetimeScope>();
                if (dialogueScope != null)
                {
                    var dialogue = dialogueScope.Container.Resolve<DialogueService>();
                    if (dialogue.IsPlaying) { dialogue.Advance(); _next = EditorApplication.timeSinceStartup + 0.25; }
                }
            }
            if (player == null || !player.CanStartGameplayAction || !player.IsGrounded) return;
            switch (_phase)
            {
                case 1:
                    _origin = player.transform.position;
                    KeyEvent(Key.Space);
                    Wait(0.25, 2);
                    break;
                case 2:
                    KeyEvent();
                    Check(_cooldown.Remaining == 0f && Vector3.Distance(_origin, player.transform.position) < 0.15f, "未購入");
                    var definition = _upgrades.Definitions.Single(x => x.Effect == UpgradeEffect.DodgeStep);
                    Check(_upgrades.TryBuy(definition, 0, out _), "購入");
                    _origin = player.transform.position;
                    KeyEvent(Key.Space);
                    Wait(0.3, 3);
                    break;
                case 3:
                    Check(_cooldown.Remaining > 0f, "回避開始");
                    float distance = Vector3.Distance(new Vector3(_origin.x, 0, _origin.z),
                        new Vector3(player.transform.position.x, 0, player.transform.position.z));
                    Check(distance > 0.1f && distance <= 2.55f, "初回の水平移動の上限");
                    KeyEvent();
                    KeyEvent(Key.Space);
                    Wait(0.2, 4);
                    break;
                case 4:
                    KeyEvent();
                    Check(_cooldown.Remaining > 4f, "連打を拒否");
                    var upgrade = _upgrades.Definitions.Single(x => x.Effect == UpgradeEffect.DodgeStep);
                    for (int level = 1; level < 5; level++)
                        Check(_upgrades.TryBuy(upgrade, level, out _), "追加購入 " + level);
                    Check(_upgrades.TryGetDodgeParameters(out var maximum)
                        && Mathf.Approximately(maximum.Distance, 4.5f)
                        && Mathf.Approximately(maximum.Cooldown, 4f), "最大段階の設定");
                    _pause = _clock.Pause();
                    _pausedRemaining = _cooldown.Remaining;
                    _load = _scenes.LoadSceneAsync("FisshingStage").AsTask();
                    Wait(0.5, 5);
                    break;
                case 5:
                    Check(Mathf.Abs(_cooldown.Remaining - _pausedRemaining) < 0.01f, "停止とシーン移動で保持");
                    _pause.Dispose(); _pause = null;
                    Wait(_cooldown.Remaining + 0.3, 6);
                    break;
                case 6:
                    Check(_cooldown.Remaining == 0f, "6秒後に再使用可能");
                    _origin = player.transform.position;
                    KeyEvent(Key.Space);
                    Wait(0.3, 7);
                    break;
                case 7:
                    KeyEvent();
                    Check(_cooldown.Remaining > 0f, "釣り場で再使用");
                    Check(_cooldown.Remaining <= 4f && _cooldown.Remaining > 3f, "最大段階の待機");
                    float maximumDistance = Vector3.Distance(new Vector3(_origin.x, 0, _origin.z),
                        new Vector3(player.transform.position.x, 0, player.transform.position.z));
                    Check(maximumDistance > 0.1f && maximumDistance <= 4.55f, "最大段階の移動範囲");
                    Finish("成功：5段階購入、Space、段階別移動と待機、連打拒否、停止、シーン移動、再使用");
                    break;
            }
        }
        catch (Exception ex) { Finish("失敗 " + ex); }
    }

    /// <summary>検証用キーボードへ入力を送る</summary>
    /// <param name="keys">押下するキー 解放時は空</param>
    private static void KeyEvent(params Key[] keys) => InputSystem.QueueStateEvent(_keyboard, new KeyboardState(keys));

    /// <summary>次の段階まで待機する</summary>
    /// <param name="seconds">待機秒数</param><param name="phase">次の段階</param>
    private static void Wait(double seconds, int phase)
    {
        _next = EditorApplication.timeSinceStartup + seconds;
        _phase = phase;
    }

    /// <summary>条件が成立しない場合に検証を失敗させる</summary>
    /// <param name="condition">検証結果</param><param name="message">検証名</param>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    /// <summary>検証入力と停止要求を解放する</summary>
    /// <param name="result">検証結果</param>
    private static void Finish(string result)
    {
        EditorApplication.update -= Tick;
        _pause?.Dispose(); _pause = null;
        if (_keyboard != null && _keyboard.added) InputSystem.RemoveDevice(_keyboard);
        _keyboard = null;
        _phase = 0;
        Debug.Log("回避検証 " + result);
    }
}
