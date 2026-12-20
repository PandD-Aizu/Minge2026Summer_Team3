using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using _Project.Scripts.Core;
using Controller;
using Cysharp.Threading.Tasks;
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

/// <summary>一時セーブを使い海鳥の出発、強化、シーン移動、再開を実シーンで検証する</summary>
public static class SeabirdPlayChecks
{
    private static IObjectResolver _root;
    private static GameSaveCoordinator _save;
    private static Inventory _inventory;
    private static SceneLoadService _scenes;
    private static Task<bool> _load;
    private static string _path;
    private static int _phase, _initialCount;
    private static double _deadline, _until;
    private static double _captureAt;
    private static float _campRemaining;
    private static bool _captured;
    private static bool _moving;
    private static double _releaseAt;
    public static string Result { get; private set; } = "未実行";

    /// <summary>タイトルのPlay中に保存先を分離し、実際のシーン読み込みを開始する</summary>
    /// <example>Tools/Validation/Seabird Play Checkから実行する</example>
    [MenuItem("Tools/Validation/Seabird Play Check")]
    public static void Run()
    {
        if (!EditorApplication.isPlaying || _phase != 0) throw new InvalidOperationException("Play中に一度だけ実行する");
        _root = UnityEngine.Object.FindAnyObjectByType<GameLifetimeScope>().Container;
        _path = Path.Combine(Application.dataPath, "../Temp", "seabird-check-" + Guid.NewGuid().ToString("N") + ".json");
        typeof(SaveService).GetField("_savePath", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(_root.Resolve<SaveService>(), _path);
        _save = _root.Resolve<GameSaveCoordinator>();
        _inventory = _root.Resolve<Inventory>();
        _scenes = _root.Resolve<SceneLoadService>();
        try
        {
            Check(_save.BeginNewGame(), "新規状態");
            var progress = _root.Resolve<GameProgress>();
            progress.SetStoryFlag(StoryFlag.FirstFishingCompleted);
            progress.SetStoryFlag(StoryFlag.FirstNightFishingCompleted);
            progress.SetStoryFlag(StoryFlag.FirstExchangeCompleted);
            progress.BeginMainGame();
            Check(_root.Resolve<TutorialController>().TryRestorePersistentData(
                new TutorialSaveData { step = (int)TutorialStep.Completed }, true, out _), "本編段階");
            var day = _root.Resolve<DayStartController>();
            day.TryStartDay(day.MorningId);
            Check(_inventory.TryRestorePersistentData(new EconomySnapshotData { balance = 110000 }, out _), "残高");
            var upgrades = _root.Resolve<UpgradeService>();
            var bird = upgrades.Definitions.Single(x => x.Effect == UpgradeEffect.Seabirds);
            Check(upgrades.TryBuy(bird, 0, out _), "初回購入");
            Check(Mathf.Approximately(_save.SeabirdCooldownRemaining, 30f), "初期待機");
            _load = _scenes.LoadSceneAsync("FisshingStage").AsTask();
            _phase = 1;
            _deadline = EditorApplication.timeSinceStartup + 120;
            Result = "検証中";
            EditorApplication.update += Tick;
        }
        catch (Exception ex) { Finish("不合格 " + ex); }
    }

    /// <summary>シーンの読み込みと実時間の経過を監視する</summary>
    /// <example>EditorApplication.updateからPlay中だけ呼ばれる</example>
    private static void Tick()
    {
        try
        {
            if (!EditorApplication.isPlaying) { Finish("再生終了"); return; }
            if (EditorApplication.timeSinceStartup > _deadline) throw new TimeoutException("段階 " + _phase);
            if (_load != null)
            {
                if (!_load.IsCompleted) return;
                Check(_load.GetAwaiter().GetResult(), "シーン移動");
                _load = null;
                if (_phase == 1)
                {
                    var rules = _root.Resolve<WeeklyRuleService>();
                    if (rules.NeedsSelection && rules.Candidates.Count > 0)
                        Check(rules.Select(rules.Candidates[0]), "掟の選択");
                    _root.Resolve<Input.InputModeService>().SwitchToPlayer();
                }
                if (_phase == 4)
                {
                    _campRemaining = _save.SeabirdCooldownRemaining;
                    _until = EditorApplication.timeSinceStartup + 2;
                }
                var view = UnityEngine.Object.FindAnyObjectByType<QuotaView>();
                if (view != null)
                    typeof(QuotaView).GetMethod("ShowCompact", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(view, null);
            }

            switch (_phase)
            {
                case 1:
                    _initialCount = _inventory.Items.Values.Sum();
                    _phase = 2;
                    break;
                case 2:
                    if (_inventory.Items.Values.Sum() <= _initialCount) return;
                    var upgrades = _root.Resolve<UpgradeService>();
                    var bird = upgrades.Definitions.Single(x => x.Effect == UpgradeEffect.Seabirds);
                    for (int level = 1; level < 20; level++)
                        Check(upgrades.TryBuy(bird, level, out _), "強化 " + level);
                    _initialCount = _inventory.Items.Values.Sum();
                    _phase = 3;
                    break;
                case 3:
                    if (_inventory.Items.Values.Sum() < _initialCount + 10) return;
                    if (UnityEngine.GameObject.Find("Seabird flight") != null && !_captured)
                    {
                        if (_captureAt == 0)
                        {
                            _captureAt = EditorApplication.timeSinceStartup + 0.8;
                            _releaseAt = EditorApplication.timeSinceStartup + 0.5;
                            if (Keyboard.current != null)
                            {
                                InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(Key.D));
                                _moving = true;
                            }
                        }
                        if (_moving && EditorApplication.timeSinceStartup >= _releaseAt)
                        {
                            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
                            _moving = false;
                        }
                        if (EditorApplication.timeSinceStartup >= _captureAt)
                        {
                            ScreenCapture.CaptureScreenshot(Path.Combine(Application.dataPath, "../Artifacts/SeabirdPlayCheckVerified.png"));
                            _captured = true;
                        }
                    }
                    if (!_captured) return;
                    if (_inventory.GetCount(4003) == 0) return;
                    var catalog = _root.Resolve<_Project.Scripts.Data.Item.ItemCatalog>();
                    var can = catalog.FindById(4003) as _Project.Scripts.Data.Material.MaterialDefinition;
                    var exchange = _root.Resolve<ExchangePoint.ExchangePointService>();
                    int balance = _inventory.Balance;
                    Check(exchange.TrySell(can, 1, out _) && _inventory.Balance == balance + 10, "空き缶売却");
                    Check(_save.SaveManual(), "手動保存");
                    _load = _scenes.LoadSceneAsync("CampStage").AsTask();
                    _phase = 4;
                    break;
                case 4:
                    if (EditorApplication.timeSinceStartup < _until) return;
                    Check(Mathf.Approximately(_save.SeabirdCooldownRemaining, _campRemaining), "キャンプで停止");
                    _load = _scenes.LoadSceneAsync("FisshingStage").AsTask();
                    _phase = 5;
                    break;
                case 5:
                    Check(_save.SeabirdCooldownRemaining <= _campRemaining, "釣り場で再開");
                    var disk = _root.Resolve<SaveService>().LoadSaveData();
                    object[] args = { disk.gameplay, null };
                    var apply = typeof(GameSaveCoordinator).GetMethod("TryApplySnapshot", BindingFlags.Instance | BindingFlags.NonPublic);
                    Check((bool)apply.Invoke(_save, args), "保存再開");
                    Finish("合格 初回・最大強化・飛行・空き缶売却・キャンプ停止・保存再開");
                    break;
            }
        }
        catch (Exception ex) { Finish("不合格 " + ex); }
    }

    /// <summary>条件が成立しなければ検証を中止する</summary>
    /// <param name="condition">検査結果</param><param name="message">失敗箇所</param>
    /// <example>購入結果の確認に使う</example>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    /// <summary>検証を終了しPlayを停止する</summary>
    /// <param name="result">結果の説明</param>
    /// <example>成功または例外時に呼ぶ</example>
    private static void Finish(string result)
    {
        EditorApplication.update -= Tick;
        if (_moving && Keyboard.current != null)
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
        _moving = false;
        Result = result;
        _phase = 0;
        _captureAt = 0;
        _captured = false;
        Debug.Log("[SeabirdPlayCheck] " + result);
        EditorApplication.isPlaying = false;
    }
}
