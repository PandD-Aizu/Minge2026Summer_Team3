using System;
using System.Linq;
using _Project.Scripts.Core;
using _Project.Scripts.Data.Fish;
using _Project.Scripts.Data.Item;
using Controller;
using Fishing;
using Input;
using InventoryData;
using MiniGame;
using Quota;
using R3;
using UnityEditor;
using UnityEngine;

/// <summary>追加魚の登録と成績別釣果の共有処理を検証する</summary>
public static class FishingContentChecks
{
    /// <summary>魚SO、釣り場、時間帯、抽選比率と釣果の確定処理を検証する</summary>
    /// <returns>全項目を満たした場合の結果</returns>
    /// <example>Tools/Checks/Fishing Content から実行する</example>
    [MenuItem("Tools/Checks/Fishing Content")]
    public static string Run()
    {
        var catalog = AssetDatabase.LoadAssetAtPath<ItemCatalog>("Assets/_Project/SO/Item/ItemCatalog.asset");
        Check(catalog != null && catalog.Items.All(x => x != null), "カタログ参照");
        Check(catalog.Items.Select(x => x.ItemId).Distinct().Count() == catalog.Items.Length, "ID重複");
        var fish = catalog.Items.OfType<FishDefinition>().ToArray();
        Check(fish.Length == 27 && fish.Any(f => f.ItemId == WeeklyRuleService.RedFishId
            && f.IsSpecialFishingOnly && f.IsAbnormal), "赤い餌の専用魚を含む登録数");
        var regularFish = fish.Where(item => !item.IsSpecialFishingOnly).ToArray();
        Check(regularFish.Length == 25, "通常抽選の魚の登録数");
        Check(fish.Select(item => item.Rank).Distinct().Count() == 5, "魚の売値が5ランクある");

        foreach (var item in fish)
        {
            Check(!string.IsNullOrWhiteSpace(item.ItemName) && !string.IsNullOrWhiteSpace(item.Description)
                && item.ItemImage != null && item.SellPrice > 0, "魚の基本データ " + item.ItemId);
            Check(item.MiniGameOptions != null && item.MiniGameOptions.Any(o => o != null && o.Weight > 0
                && o.Settings != null && o.Settings.Any(s => s != null && s.GameType == o.Type)),
                "ミニゲーム候補 " + item.ItemId);
            if (item.ItemId >= 1014 && item.ItemId <= 1025)
                Check(item.IsAbnormal == (item.ItemId >= 1018), "魚の分類 " + item.ItemId);
        }

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefab/Fishing/FishingSpots.prefab");
        var providers = prefab.GetComponentsInChildren<FishingTargetProvider>(true);
        Check(providers.Length == 25, "釣り場の数");
        foreach (var provider in providers)
        {
            var candidates = new SerializedObject(provider).FindProperty("_fishCandidates");
            var ids = Enumerable.Range(0, candidates.arraySize)
                .Select(i => (FishDefinition)candidates.GetArrayElementAtIndex(i).objectReferenceValue)
                .Select(f => f != null ? f.ItemId : -1).ToArray();
            Check(ids.Length == 26 && ids.Count(id => id == 1013) == 2
                && regularFish.All(f => ids.Contains(f.ItemId)), "釣り場の候補 " + provider.name);
        }

        VerifySelection(providers[0]);
        VerifyAwards(catalog);
        VerifySave(catalog);
        return "PASS: 魚27種、釣り場25か所、昼夜と重み付き抽選、成績別釣果・ノルマ・掟・売却";
    }

    /// <summary>実際の候補を使い、昼の異形除外と夜の抽選を確認する</summary>
    /// <param name="source">釣り場の候補を持つコンポーネント</param>
    /// <example>登録検証から代表の釣り場を渡す</example>
    private static void VerifySelection(FishingTargetProvider source)
    {
        var randomState = UnityEngine.Random.state;
        var go = new GameObject("FishingContentChecks");
        using var progress = new GameProgress();
        try
        {
            var provider = go.AddComponent<FishingTargetProvider>();
            var sourceArray = new SerializedObject(source).FindProperty("_fishCandidates");
            var serialized = new SerializedObject(provider);
            var target = serialized.FindProperty("_fishCandidates");
            target.arraySize = sourceArray.arraySize;
            for (int i = 0; i < target.arraySize; i++)
                target.GetArrayElementAtIndex(i).objectReferenceValue = sourceArray.GetArrayElementAtIndex(i).objectReferenceValue;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            provider.Construct(progress);
            UnityEngine.Random.InitState(1712);

            for (int i = 0; i < 1000; i++)
            {
                provider.SelectFish();
                Check(provider.FishDefinition != null && !provider.FishDefinition.IsAbnormal, "昼の異形魚混入");
            }

            progress.AdvanceGameTimeHours(19);
            int enemy = 0;
            var seen = new System.Collections.Generic.HashSet<int>();
            for (int i = 0; i < 10000; i++)
            {
                provider.SelectFish();
                Check(provider.FishDefinition != null, "夜の抽選失敗");
                int id = provider.FishDefinition.ItemId;
                seen.Add(id);
                if (id == 1013) enemy++;
            }
            float expected = 10000f * provider.FishCandidates.Where(fish => fish.ItemId == 1013)
                .Sum(fish => fish.SpawnWeight) / provider.FishCandidates.Sum(fish => fish.SpawnWeight);
            Check(seen.Count == 25 && Mathf.Abs(enemy - expected) <= 5f * Mathf.Sqrt(expected),
                "夜の候補または魚ごとの重み付き抽選");
            VerifyRuleSpawns(provider, progress);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(go);
            UnityEngine.Random.state = randomState;
        }
    }

    /// <summary>専用の夜魚、翌昼の出現停止とレア度補正を実際の釣り場で確認する</summary>
    /// <param name="provider">通常の候補を設定した検証用の釣り場</param>
    /// <param name="progress">夜19時まで進めた時計</param>
    /// <example>通常の昼夜の抽選を確認した後に呼ぶ</example>
    private static void VerifyRuleSpawns(FishingTargetProvider provider, GameProgress progress)
    {
        const string path = "Assets/_Project/Scripts/Rule/Rule_";
        var bait = AssetDatabase.LoadAssetAtPath<RuleData>(path + "RedBait.asset");
        var depth = AssetDatabase.LoadAssetAtPath<RuleData>(path + "DeepNight.asset");
        var polar = AssetDatabase.LoadAssetAtPath<RuleData>(path + "EndlessNight.asset");
        using var menus = new MenuInputService();
        using var rules = new WeeklyRuleService(new[] { bait, depth, polar }, progress, menus, new ClockController(), EconomyChecks.Assets);
        provider.Construct(progress, rules);
        rules.BeginWeek(1);
        Check(rules.Select(bait.RuleId), "赤い餌の掟を選択");
        for (int i = 0; i < 100; i++)
        {
            provider.SelectFish();
            Check(provider.FishDefinition.ItemId != WeeklyRuleService.RedFishId, "餌を撒く前は専用魚が出ない");
        }

        Check(rules.TryScatterBait() && !rules.TryScatterBait(), "赤い餌を一夜に一度だけ使う");
        bool found = false;
        for (int i = 0; i < 100 && !found; i++)
        {
            provider.SelectFish();
            found = provider.FishDefinition == rules.RedFish && provider.IsCurrentFishAllowed();
        }
        Check(found, "餌を撒いた夜は専用魚を獲得できる");

        // 一度達成してから翌晩の餌を忘れたときだけ昼の魚を止める
        progress.AdvanceGameTimeHours(7);
        Check(provider.CanSpawn && !rules.RedBaitActive, "達成翌朝は通常の昼");
        progress.AdvanceGameTimeHours(7, true);
        Check(!provider.CanSpawn && provider.GetFishForCatch() == null, "未達成翌昼の魚影停止");
        progress.AdvanceGameTimeHours(19);
        Check(provider.CanSpawn && provider.GetFishForCatch() != null, "夜になると出現を再開");

        rules.BeginWeek(2);
        Check(rules.Select(depth.RuleId) && provider.SpawnMultiplier == 1f, "夜の開始時は通常の出現頻度");
        progress.AdvanceGameTimeHours(3);
        var rare = provider.FishCandidates.First(f => f.Rank == 5);
        var common = provider.FishCandidates.First(f => f.Rank == 1);
        Check(provider.SpawnMultiplier > 1f && FishSpawnLottery.Weight(rare, rules.RarityMultiplier) > rare.SpawnWeight
            && FishSpawnLottery.Weight(common, rules.RarityMultiplier) == common.SpawnWeight, "深夜の出現頻度と希少魚の上昇");
        progress.AdvanceGameTimeHours(7);
        Check(provider.SpawnMultiplier == 1f && rules.RarityMultiplier == 1f, "朝に深夜の補正を解除");
    }

    /// <summary>実際の所持品・進行・掟・取引へ獲得数が反映されることを確認する</summary>
    /// <param name="catalog">正規の魚と取引データ</param>
    /// <example>登録検証からItemCatalogを渡す</example>
    private static void VerifyAwards(ItemCatalog catalog)
    {
        Check(FishingCatchQuantity.FromResult(MiniGameResult.Miss, false) == 0
            && FishingCatchQuantity.FromResult(MiniGameResult.Good, false) == 1
            && FishingCatchQuantity.FromResult(MiniGameResult.Great, false) == 2
            && FishingCatchQuantity.FromResult(MiniGameResult.Great, true) == 1, "成績別の数量");
        var inventory = new Inventory();
        using var progress = new GameProgress();
        var quota = new QuotaService();
        var quotaData = AssetDatabase.LoadAssetAtPath<QuotaData>("Assets/_Project/SO/Quota/SO_Week3_Quota.asset");
        quota.StartQuota(quotaData);
        using var quotaSubscription = progress.OnFishCaught.Subscribe(id => quota.CheckCanApplyQuotaProgress(id, 1));
        var rule = AssetDatabase.LoadAssetAtPath<RuleData>("Assets/_Project/Scripts/Rule/Rule_CatchExactCount.asset");
        using var menus = new MenuInputService();
        using var rules = new WeeklyRuleService(new[] { rule, 
            AssetDatabase.LoadAssetAtPath<RuleData>("Assets/_Project/Scripts/Rule/Rule_DontSellFish.asset"),
            AssetDatabase.LoadAssetAtPath<RuleData>("Assets/_Project/Scripts/Rule/Rule_MustCatchFish.asset") },
            progress, menus, new ClockController(), null);
        rules.BeginWeek(1);
        Check(rules.Select(rule.RuleId), "掟の選択");
        int id = rule.targetFish.ItemId;
        Check(FishingCatchQuantity.TryAward(inventory, progress, id, 2, out _), "最初の2匹");
        Check(FishingCatchQuantity.TryAward(inventory, progress, id, 2, out _), "次の2匹");
        Check(inventory.GetCount(id) == 4 && quota.Progress == 4 && rules.Capture().day.exactFishCount == 4, "数量と掟の境界");

        // 上限を超える保存失敗では通知も所持数の変更も起こさない
        var full = new Inventory();
        full.Add(id, int.MaxValue);
        Check(!FishingCatchQuantity.TryAward(full, progress, id, 2, out _) && quota.Progress == 4
            && full.GetCount(id) == int.MaxValue, "獲得失敗時の原子性");

        var exchange = new ExchangePoint.ExchangePointService(inventory, catalog);
        Check(exchange.TrySell((FishDefinition)catalog.FindById(id), 4, out _) && inventory.GetCount(id) == 0,
            "獲得魚の売却");
    }

    /// <summary>追加魚の獲得、保存からの再生成、売却を一時ファイルで確認する</summary>
    /// <param name="catalog">追加魚を含むカタログ</param>
    /// <example>登録検証の最後に実行する</example>
    private static void VerifySave(ItemCatalog catalog)
    {
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fish-check-" + Guid.NewGuid() + ".json");
        var save = new SaveSettings.SaveService(path);
        using var progress = new GameProgress();
        try
        {
            var inventory = new Inventory(save);
            Check(FishingCatchQuantity.TryAward(inventory, progress, 1025, 2, out _), "追加魚の保存");
            var restored = new Inventory(new SaveSettings.SaveService(path));
            Check(restored.GetCount(1025) == 2, "追加魚の復元");
            var exchange = new ExchangePoint.ExchangePointService(restored, catalog);
            var fish = (FishDefinition)catalog.FindById(1025);
            Check(exchange.TrySell(fish, 2, out _) && restored.Balance == 100 + fish.SellPrice * 2, "追加魚の売却");
            Check(new Inventory(new SaveSettings.SaveService(path)).GetCount(1025) == 0, "売却後の再開");
        }
        finally
        {
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        }
    }

    /// <summary>条件が成立しなければ検証を失敗させる</summary>
    /// <param name="condition">検証条件</param>
    /// <param name="message">失敗した項目</param>
    /// <example>Check(count == 2, "獲得数")</example>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
