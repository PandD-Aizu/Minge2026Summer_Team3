using System;
using System.Linq;
using _Project.Scripts.Data.Enum;
using _Project.Scripts.Data.Fish;
using InventoryData;
using Controller;
using Input;
using _Project.Scripts.Core;
using UnityEditor;
using UnityEngine;

/// <summary>週の掟の抽選、違反、翌日効果、保存復元を検査する</summary>
public static class WeeklyRuleChecks
{
    /// <summary>実アセットを使い、各掟の判定を一時的な進行状態で確認する</summary>
    /// <example>Unity EditorのメニューまたはCLIから呼ぶ</example>
    [MenuItem("Tools/Checks/Weekly Rules")]
    public static void Run()
    {
        var rules = new[]
        {
            Load("Rule_CatchExactCount"), Load("Rule_DontSellFish"),
            Load("Rule_MustCatchFish"), Load("Rule_HardMinigame")
        };
        foreach (var rule in rules)
        {
            var catalog = new[] { rule, rules[(Array.IndexOf(rules, rule) + 1) % 4],
                rules[(Array.IndexOf(rules, rule) + 2) % 4] };
            using var progress = new GameProgress();
            using var menus = new MenuInputService();
            using var service = new WeeklyRuleService(catalog, progress, menus, new ClockController(), null);
            service.BeginWeek(1);
            Check(service.Candidates.Count == 3, "候補が3件ない");
            Check(service.Select(rule.RuleId) && !service.Select(rule.RuleId), "選択が重複する");

            WeeklyRuleEffect expected;
            switch (rule.ruleType)
            {
                case RuleType.CatchExactCount:
                    for (int i = 0; i <= rule.requireCount; i++) progress.RecordFishCaught(rule.targetFish.ItemId);
                    Check(service.Capture().day.exactFishCount == 4, "当日のアジを全数集計する");
                    expected = WeeklyRuleEffect.HalfPriceFish;
                    break;
                case RuleType.DontSellFish:
                    service.RecordFishSold(rule.targetFish.ItemId);
                    service.RecordFishSold(rule.targetFish.ItemId);
                    expected = WeeklyRuleEffect.BlockSale;
                    break;
                case RuleType.MustCatchFish:
                    service.EndWeek();
                    expected = WeeklyRuleEffect.OnlyFish;
                    break;
                default:
                    for (int i = 0; i < WeeklyRuleService.MiniGameMissLimit; i++) service.RecordMiniGame(true);
                    expected = WeeklyRuleEffect.GrassShop;
                    break;
            }

            var saved = service.Capture();
            int queued = rule.ruleType == RuleType.CatchExactCount ? 0 : 1;
            Check(saved.effects.Count == queued, "朝の精算前に予約された効果の数");
            Check(service.ActiveItem(expected) == null, "翌日より前に効果が出た");
            Check(service.Restore(saved) && service.Capture().selectedId == rule.RuleId, "選択状態を復元できない");
            var removed = service.Capture();
            int index = removed.candidates.IndexOf(removed.selectedId);
            removed.candidates[index] = "removed-rule";
            removed.selectedId = "removed-rule";
            removed.activeIds[0] = removed.selectedId;
            Check(service.Restore(removed) && service.NeedsSelection
                && service.Capture().effects.Count == queued, "削除された掟から安全に復元できない");
            Check(service.Restore(saved), "元の保存へ戻せない");
            progress.AdvanceGameTimeSeconds(86400);
            Check(service.ActiveItem(expected) != null, "翌日の効果がない");
            progress.AdvanceGameTimeSeconds(86400);
            if (rule.ruleType == RuleType.CatchExactCount)
                service.RecordCatch(rule.targetFish.ItemId, 3);
            progress.AdvanceGameTimeSeconds(rule.ruleType == RuleType.CatchExactCount ? 86400 : 0);
            Check(service.ActiveItem(expected) == null, "違反がなかった翌朝に効果が残る");
            service.BeginWeek(2);
            Check(service.NeedsSelection && service.Capture().fishCount == 0, "次週へ進めない");
            service.Reset();
            Check(!service.NeedsSelection && service.Capture().effects.Count == 0, "新規開始に効果が残る");
        }
        CheckNewRules();
        CheckStackedRules();
        Debug.Log("WeeklyRuleChecks PASS");
    }

    /// <summary>掟と連携する経済、時計、釣り、セーブの既存検査をまとめて実行する</summary>
    /// <example>Unityのバッチ実行でWeeklyRuleChecks.RunIntegrationを指定する</example>
    public static void RunIntegration()
    {
        Run();
        Debug.Log(GameTimeChecks.Run());
        Debug.Log(FishingContentChecks.Run());
        AutoNetChecks.Run();
        EconomyChecks.Run();
        UpgradeChecks.Run();
        Debug.Log(QuotaDeadlineChecks.RunWeekly());
        Debug.Log(GameSaveCycleChecks.Run());
        Debug.Log("WeeklyRuleChecks integration PASS");
    }

    /// <summary>本番の抽選元と全ての追加掟について日次進捗・切替・復元を検証する</summary>
    /// <example>WeeklyRuleChecks.Runから旧掟と続けて実行する</example>
    private static void CheckNewRules()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefab/GameLifetimeScope.prefab");
        var entries = new SerializedObject(prefab.GetComponent<LifetimeScopes.GameLifetimeScope>()).FindProperty("_weeklyRules");
        var catalog = Enumerable.Range(0, entries.arraySize)
            .Select(i => (RuleData)entries.GetArrayElementAtIndex(i).objectReferenceValue).ToArray();
        Check(catalog.All(x => x != null && !string.IsNullOrEmpty(x.RuleId)) &&
            catalog.Select(x => x.RuleId).Distinct().Count() == entries.arraySize, "本編の参照またはID重複");

        var assets = EconomyChecks.Assets;
        var fish = (FishDefinition)assets.Items.FindById(1001);
        foreach (RuleType type in Enum.GetValues(typeof(RuleType)))
        {
            if (type < RuleType.NightDuty) continue;
            var rule = catalog.Single(x => x.ruleType == type);
            using var progress = new GameProgress();
            using var menus = new MenuInputService();
            var inventory = new Inventory();
            using var service = new WeeklyRuleService(new[] { rule, catalog[0], catalog[1] },
                progress, menus, new ClockController(), assets, inventory);
            service.BeginWeek(1);
            Check(service.Select(rule.RuleId) && service.Is(type), $"選択失敗 {type}");
            var start = service.Capture();

            switch (type)
            {
                case RuleType.NightDuty:
                    service.RecordCast();
                    progress.AdvanceGameTimeSeconds(86400);
                    Check(service.SaleBlocked(service.RedFish), "昼の投竿を夜として扱っている");
                    progress.StartNight();
                    service.RecordCast();
                    progress.StartDay();
                    Check(!service.SaleBlocked(service.RedFish), "投竿後も夜魚を売れない");
                    break;
                case RuleType.NightBan:
                    progress.StartNight();
                    service.RecordCast();
                    progress.StartDay();
                    Check(service.SalePrice(fish) == fish.SellPrice / 2, "昼魚の罰則");
                    break;
                case RuleType.CatchLimit:
                    service.RecordCatch(1001, 10);
                    progress.AdvanceGameTimeSeconds(86400);
                    Check(service.SalePrice(fish) > fish.SellPrice, "10匹で違反");
                    for (int day = 0; day < 2; day++)
                    {
                        service.RecordCatch(1001, 9);
                        service.RecordCatch(1002, 2);
                        Check(service.Restore(service.Capture()), "釣果を保存復元");
                        progress.AdvanceGameTimeSeconds(86400);
                        Check(service.SalePrice(fish) == fish.SellPrice / 2, "11匹の翌日半額を連日適用");
                    }
                    service.BeginWeek(2);
                    Check(service.SalePrice(fish) == fish.SellPrice / 2, "週越し効果が消えた");
                    progress.AdvanceGameTimeSeconds(86400);
                    Check(service.SalePrice(fish) == fish.SellPrice, "翌々日まで効果が残った");
                    break;
                case RuleType.PurseLimit:
                    new ExchangePoint.Wallet(inventory).TryDeposit(rule.requireCount - inventory.Balance);
                    progress.AdvanceGameTimeSeconds(86400);
                    Check(service.UpgradeCost(100) == 50, "上限ちょうどで違反");
                    break;
                case RuleType.SeekEnemy:
                    inventory.Add(1001, 3);
                    service.RecordCatch(1001, 3);
                    progress.StartNight();
                    service.RecordDetection();
                    Check(service.HeldCount(1001) == 0, "発見後も保留");
                    progress.StartDay();
                    Check(inventory.GetCount(1001) == 3, "発見後の没収");
                    break;
                case RuleType.NoRod:
                    service.RecordCast();
                    Check(service.CanUseRod && service.PassiveMultiplier == 2, "竿禁止の特典");
                    service.RecordRodCatch();
                    progress.AdvanceGameTimeSeconds(86400);
                    Check(!service.CanUseRod, "竿の翌日禁止");
                    break;
                case RuleType.Winter:
                    var ticker = new GameClock(progress, new ClockController());
                    ticker.AdvanceFrame(1);
                    Check(progress.GameSeconds.CurrentValue == 25200 + 384, "冬の短い昼");
                    progress.StartNight();
                    ticker.AdvanceFrame(1);
                    Check(progress.GameSeconds.CurrentValue == 68400 + 216, "冬の長い夜");
                    break;
                case RuleType.NightVariety:
                    for (int i = 0; i < 2; i++)
                    {
                        progress.StartNight();
                        service.RecordGameType(MiniGameType.Gauge);
                        service.RecordGameType(MiniGameType.Gauge);
                        service.RecordGameType(MiniGameType.Rotation);
                        if (i == 1) service.RecordGameType(MiniGameType.Ripple);
                        progress.StartDay();
                        Check(i == 0 ? service.DifficultyMultiplier > 1 : service.DifficultyMultiplier < 1, "夜の種類数");
                    }
                    break;
                case RuleType.NoHelpers:
                    service.RecordPassiveUse();
                    progress.AdvanceGameTimeSeconds(86400);
                    Check(service.RodMultiplier == 2 && service.ActiveItem(WeeklyRuleEffect.HelperLoss) == 20, "補助の罰則");
                    break;
                case RuleType.Market:
                    Check(start.day.marketPercent >= 50 && start.day.marketPercent <= 150, "相場範囲");
                    progress.AdvanceGameTimeSeconds(86400);
                    Check(service.Restore(start) && service.Capture().day.marketPercent == start.day.marketPercent, "相場の再抽選");
                    break;
                case RuleType.FastEnemy:
                    Check(service.EnemySpeedMultiplier > 1 && service.SalePrice(fish) == 110, "敵加速と売却増額");
                    break;
                case RuleType.NetsOnly:
                    Check(!service.CanUseRod && service.PassiveMultiplier == 2, "仕掛け漁");
                    break;
                case RuleType.ShortSight:
                    Check(service.DifficultyMultiplier < 1, "視界制限の難易度");
                    break;
                case RuleType.Treasure:
                    Check(service.SalePrice(fish) == 80 && rule.chance > 0 && rule.requireCount > 0, "現金の抽選設定");
                    break;
                case RuleType.Feast:
                    var invalid = service.Capture();
                    invalid.day.risk = 101;
                    Check(!service.Restore(invalid) && service.HungerRisk == 0, "壊れた危険度の復元");
                    service.RecordMeal(true);
                    Check(service.DifficultyMultiplier < 1 && service.PlayerSpeedMultiplier > 1, "食事の強化");
                    progress.AdvanceGameTimeSeconds(7200);
                    Check(service.DifficultyMultiplier == 1 && service.PlayerSpeedMultiplier == 1, "食事の期限");
                    service.RecordMeal(true);
                    service.RecordMeal(true);
                    Check(service.Restore(service.Capture()) && service.Transformed && !service.CanEat, "怪物化の復元");
                    break;
                case RuleType.BloodMoon:
                    progress.AdvanceGameTimeSeconds(5 * 86400);
                    progress.StartNight();
                    Check(!service.IsBloodMoon, "六夜目に赤い月");
                    progress.AdvanceGameTimeSeconds(86400);
                    Check(service.IsBloodMoon && service.RodMultiplier > 1 && service.EnemySpeedMultiplier > 1, "七夜目の強化");
                    progress.AdvanceGameTimeHours(1);
                    Check(service.IsBloodMoon, "深夜0時で解除");
                    progress.StartDawn();
                    Check(!service.IsBloodMoon && service.RodMultiplier == 1, "夜明けの解除");
                    break;
            }
            Check(service.Restore(start) && service.Is(type) && !service.Transformed, $"週初めへ復元 {type}");
        }
    }

    /// <summary>日替わりの追加、矛盾の除外、保存復元、アジの精算を確認する</summary>
    /// <example>週の掟のEditor検査から呼ぶ</example>
    private static void CheckStackedRules()
    {
        var duty = Load("Rule_NightDuty");
        var ban = Load("Rule_NightBan");
        var exact = Load("Rule_CatchExactCount");
        var limit = Load("Rule_CatchLimit");
        var nets = Load("Rule_NetsOnly");
        var shortSight = Load("Rule_ShortSight");

        using var progress = new GameProgress();
        using var menus = new MenuInputService();
        var clock = new ClockController();
        var assets = EconomyChecks.Assets;
        using var rules = new WeeklyRuleService(new[] { duty, ban, exact, limit, nets, shortSight },
            progress, menus, clock, assets);

        // 旧形式の途中セーブから有効な掟を引き継ぎ、次の朝は同じ掟と矛盾する掟を除外する
        Check(rules.Restore(new WeeklyRuleSaveData
        {
            week = 1, candidates = new() { duty.RuleId }, selectedId = duty.RuleId
        }), "旧形式の掟を引き継げない");
        progress.StartNight();
        Campfire.CampfirePresenter.RestUntil(progress, 19);
        Check(progress.GameSeconds.CurrentValue == 86400 + 25200 && rules.NeedsSelection, "焚火が朝の選択を飛ばした");
        var candidates = rules.Candidates.ToArray();
        Check(candidates.Length == 3 && candidates.All(id => id != duty.RuleId && id != ban.RuleId && id != nets.RuleId),
            "同じ掟か矛盾する掟が候補に含まれる");
        Check(rules.Restore(rules.Capture()) && rules.Candidates.SequenceEqual(candidates), "朝の候補を再抽選した");

        var ticker = new GameClock(progress, clock);
        ticker.AdvanceFrame(1);
        Check(progress.GameSeconds.CurrentValue == 86400 + 25200, "選択待ちに時計が進む");
        Check(!rules.Select(ban.RuleId) && rules.Select(exact.RuleId) && rules.Is(RuleType.NightDuty)
            && !rules.Select(limit.RuleId), "重ねがけまたは当日の二重選択");

        var aji = (FishDefinition)exact.targetFish;
        var otherFish = (FishDefinition)Load("Rule_MustCatchFish").targetFish;
        progress.RecordFishCaught(aji.ItemId);
        Check(rules.Restore(rules.Capture()) && rules.Capture().day.exactFishCount == 1, "アジの当日進捗の復元");
        Check(rules.SalePrice(aji) == aji.SellPrice, "精算より前にアジが半額になった");

        progress.AdvanceGameTimeSeconds(86400);
        Check(rules.Capture().day.exactFishCount == 0 && rules.SalePrice(aji) == Mathf.RoundToInt(aji.SellPrice * 0.5f)
            && rules.SalePrice(otherFish) == otherFish.SellPrice, "不足した翌日のアジだけを半額にする");
        Check(rules.Select(limit.RuleId) && rules.ActiveRules.Count == 3, "3日目の掟を追加できない");
        rules.RecordCatch(aji.ItemId, 3);
        Check(rules.Capture().day.exactFishCount == 3 && rules.Capture().day.fishCount == 3,
            "同じ釣果を日次の掟それぞれに加算する");

        progress.AdvanceGameTimeSeconds(86400);
        Check(rules.ActiveItem(WeeklyRuleEffect.HalfPriceFish) == null, "ちょうど3匹の翌日も半額になる");
        rules.RecordCatch(aji.ItemId, 4);
        progress.AdvanceGameTimeSeconds(86400);
        Check(rules.ActiveItem(WeeklyRuleEffect.HalfPriceFish) == aji.ItemId, "取りすぎの翌日が半額にならない");
        rules.RecordCatch(aji.ItemId, 3);
        progress.AdvanceGameTimeSeconds(86400);
        rules.RecordCatch(aji.ItemId, 3);
        progress.AdvanceGameTimeSeconds(86400);
        progress.AdvanceGameTimeSeconds(86400);
        Check(!rules.NeedsSelection && rules.ActiveItem(WeeklyRuleEffect.HalfPriceFish) == aji.ItemId,
            "週末に余分な選択を出すか最終日のアジを精算していない");
        rules.BeginWeek(2);
        Check(rules.NeedsSelection && rules.ActiveRules.Count == 0 && rules.ActiveItem(WeeklyRuleEffect.HalfPriceFish) == aji.ItemId,
            "新しい週に掟が残るか前週の効果が消えた");
    }

    /// <summary>指定名の掟を取得し、参照切れを検出する</summary>
    /// <param name="name">アセット名</param>
    /// <returns>登録された掟</returns>
    /// <example>Load("Rule_MustCatchFish")</example>
    private static RuleData Load(string name)
    {
        var rule = AssetDatabase.LoadAssetAtPath<RuleData>("Assets/_Project/Scripts/Rule/" + name + ".asset");
        Check(rule != null && !string.IsNullOrEmpty(rule.RuleId), "掟の参照またはIDがない");
        return rule;
    }

    /// <summary>条件が満たされなければ検査を失敗させる</summary>
    /// <param name="condition">検査条件</param><param name="message">失敗理由</param>
    /// <example>保存状態の一致を検査する</example>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}


