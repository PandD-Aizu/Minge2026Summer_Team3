using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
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
using Upgrades;
using VContainer;
using _Project.Scripts.Core;

/// <summary>一時セーブで最終魚の出現と保存条件を確認する</summary>
public static class LargeFishingPlayChecks
{
    private static GameSaveCoordinator _save;
    private static QuotaPresenter _quota;
    private static UpgradeService _upgrades;
    private static ExchangePoint.ExchangePointService _exchange;
    private static QuotaService _progress;
    private static SaveService _storage;
    private static Task<bool> _load;
    private static string _path;
    private static double _deadline;

    /// <summary>タイトルの再生中に専用魚の検証を開始する</summary>
    /// <example>Tools → Validation → Large Fishing Play Checkから実行する</example>
    [MenuItem("Tools/Validation/Large Fishing Play Check")]
    public static void Run()
    {
        if (!EditorApplication.isPlaying || _load != null) throw new InvalidOperationException("タイトルの再生中に一度だけ実行する");
        var root = UnityEngine.Object.FindFirstObjectByType<GameLifetimeScope>().Container;
        _storage = root.Resolve<SaveService>();
        _path = Path.Combine(Path.GetTempPath(), "large-fishing-check-" + Guid.NewGuid() + ".json");
        typeof(SaveService).GetField("_savePath", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_storage, _path);
        _save = root.Resolve<GameSaveCoordinator>();
        _quota = root.Resolve<QuotaPresenter>();
        _progress = root.Resolve<QuotaService>();
        _upgrades = root.Resolve<UpgradeService>();
        _exchange = root.Resolve<ExchangePoint.ExchangePointService>();
        var legacy = new GameplaySaveData { hasQuota = true, quotaWeek = 4, quotaProgress = 1 };
        typeof(GameSaveCoordinator).GetMethod("MigrateSpecialQuota", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { legacy });
        Check(legacy.specialQuotaVersion == 1 && legacy.quotaProgress == 0 && !legacy.gameCleared, "旧4週目の移行");
        Check(_save.BeginNewGame(), "新規開始");
        var progress = root.Resolve<GameProgress>();
        progress.SetStoryFlag(StoryFlag.FirstFishingCompleted);
        progress.SetStoryFlag(StoryFlag.FirstNightFishingCompleted);
        progress.BeginMainGame();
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
        typeof(QuotaPresenter).GetMethod("IssueQuota", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(_quota, new object[] { 4, 7, "一週間後の朝まで", false });
        Check(root.Resolve<Inventory>().TryRestorePersistentData(new EconomySnapshotData { balance = 100000 }, out _), "残高");
        _load = root.Resolve<SceneLoadService>().LoadSceneAsync("FisshingStage").AsTask();
        _deadline = EditorApplication.timeSinceStartup + 90;
        EditorApplication.update += Tick;
    }

    /// <summary>釣り場の専用魚と強化、保存の一回性を確認する</summary>
    private static void Tick()
    {
        try
        {
            if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup > _deadline)
                throw new TimeoutException("再生終了またはタイムアウト");
            if (!_load.IsCompleted) return;
            Check(_load.GetAwaiter().GetResult(), "シーン読み込み");
            var spot = UnityEngine.Object.FindObjectsByType<FishingSpot>(FindObjectsSortMode.None)
                .FirstOrDefault(s => s.TargetProvider != null && s.TargetProvider.IsSpecialSpot);
            if (spot == null || !spot.IsFishAvailable) return;
            var provider = spot.TargetProvider;
            var fish = provider.GetFishForCatch();
            Check(fish != null && fish.ItemId == 1026 && _quota.IsActiveSpecialQuota(fish), "専用魚");
            Check(fish.ItemImage != null && fish.ItemImage.name == "aka_ei_2", "赤ゑいの引き上げ画像");
            Check(_quota.CurrentQuota.Value.FirstDayRadio != null && _quota.CurrentQuota.Value.EndingDialogue != null,
                "最終週の会話");
            Check(!spot.CanReserveForScoop && !spot.CanReserveForShadow, "補助釣りの除外");
            var scope = UnityEngine.Object.FindFirstObjectByType<FishingSceneLifetimeScope>().Container;
            var games = scope.Resolve<MiniGameFlowPresenter>();
            Check(provider.SpecialGames.Count == 4 && provider.SpecialGames.All(games.CanPlay)
                && provider.SpecialGames.Select(x => x.GameType).SequenceEqual(new[]
                {
                    _Project.Scripts.Data.Enum.MiniGameType.Rotation, _Project.Scripts.Data.Enum.MiniGameType.Gauge,
                    _Project.Scripts.Data.Enum.MiniGameType.TidalRoute, _Project.Scripts.Data.Enum.MiniGameType.Ripple
                }), "固定ゲームの順序");
            Check(!_save.TrySaveFinalCatch(fish), "未購入を拒否");
            var gear = _exchange.Catalog.FindById(UpgradeService.LargeFishingGearItemId);
            Check(gear != null && gear.PurchasePrice == 100000 && _exchange.TryBuy(gear, 1, out _), "購入");
            Check(_save.TrySaveSingleCatch(1005) && _progress.Progress == 0, "通常魚");
            Check(_save.TrySaveFinalCatch(fish), "専用魚の保存");
            _quota.CompleteSpecialQuota(fish);
            var saved = _storage.LoadSaveData();
            Check(saved.gameplay.gameCleared && saved.gameplay.quotaProgress == 1 && !_save.HasPlayableSave
                && saved.gameplay.economy.ownedItems.Any(x => x.itemId == 1026 && x.count == 1), "クリア保存");
            Check(!_save.TrySaveFinalCatch(fish), "二重保存の拒否");
            Finish("合格");
        }
        catch (Exception error) { Finish("失敗 " + error); }
    }

    /// <summary>検証条件が成立しなければ失敗させる</summary>
    /// <param name="condition">検証結果</param><param name="message">検証名</param>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    /// <summary>検証の更新を終了し、一時セーブを片付ける</summary>
    /// <param name="result">検証結果</param>
    private static void Finish(string result)
    {
        EditorApplication.update -= Tick;
        _load = null;
        if (_path != null && File.Exists(_path)) File.Delete(_path);
        _path = null;
        Debug.Log("大物釣り検証 " + result);
    }
}
