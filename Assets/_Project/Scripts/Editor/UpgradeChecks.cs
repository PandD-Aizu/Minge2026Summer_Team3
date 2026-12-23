using System;
using System.IO;
using System.Linq;
using _Project.Scripts.Data;
using _Project.Scripts.Data.Item;
using _Project.Scripts.Data.Fish;
using ExchangePoint;
using InventoryData;
using MiniGame;
using SaveSettings;
using UnityEditor;
using UnityEngine;
using Upgrades;

/// <summary>永久強化と魚の調合を一時セーブで検証する</summary>
public static class UpgradeChecks
{
    /// <summary>購入境界、保存失敗、実際の能力計算と旧セーブ互換を確認する</summary>
    /// <example>Tools/Validation/Upgrades And Alchemyから実行する</example>
    [MenuItem("Tools/Validation/Upgrades And Alchemy")]
    public static void Run()
    {
        var path = Path.Combine(Path.GetTempPath(), "upgrades-" + Guid.NewGuid() + ".json");
        var save = new SaveService(path);
        var catalog = AssetDatabase.LoadAssetAtPath<ItemCatalog>("Assets/_Project/SO/Item/ItemCatalog.asset");
        try
        {
            Check(save.WriteSaveData(new GameData
            {
                hasEconomy = true, balance = 4000,
                audioSettings = new AudioSettingsData { masterVolume = 0.42f },
                shownDialogueIds = new System.Collections.Generic.List<string> { "preserve-me" }
            }), "検証用セーブ");
            var inventory = new Inventory(save);
            var service = new UpgradeService(inventory, EconomyChecks.Assets);
            Check(service.Definitions.Count == 9
                && service.Definitions.Any(d => d.Effect == UpgradeEffect.FishScoop)
                && service.Definitions.Any(d => d.Effect == UpgradeEffect.FishVisibility)
                && service.Definitions.Any(d => d.Effect == UpgradeEffect.DodgeStep), "網・視認・回避を含む強化9種類");
            var movement = service.Definitions.Single(d => d.Effect == UpgradeEffect.MoveSpeed);
            var fishing = service.Definitions.Single(d => d.Effect == UpgradeEffect.FishingGain);
            Check(service.MoveSpeedMultiplier == 1 && service.FishingGainMultiplier == 1, "初期倍率");

            // 価格は購入する段階ごとに変化し、以前の段階の再送では引き落とさない
            Check(service.TryBuy(movement, 0, out _), "移動速度1段階目");
            Check(inventory.Balance == 3900 && inventory.Items.Count == 0, "強化は所持品に追加しない");
            Check(!service.TryBuy(movement, 0, out _) && inventory.Balance == 3900, "古い段階の二重購入を拒否");
            int[] balances = { 3700, 3400, 2900, 2100 };
            for (int level = 1; level < 5; level++)
                Check(service.TryBuy(movement, level, out _) && inventory.Balance == balances[level - 1], "段階別価格 " + level);
            Check(movement.GetNextStage(5) != null && movement.GetNextStage(20) == null
                && inventory.Balance == 2100, "20段階の境界");
            Check(Mathf.Abs(service.MoveSpeedMultiplier - 1.45f) < 0.0001f, "移動速度累積45%");
            for (int level = 0; level < 5; level++) Check(service.TryBuy(fishing, level, out _), "釣り強化 " + level);
            Check(inventory.Balance == 200 && Mathf.Abs(service.FishingGainMultiplier - 1.7f) < 0.0001f, "釣り累積70%");
            var restored = new UpgradeService(new Inventory(save), EconomyChecks.Assets);
            Check(restored.GetLevel(movement) == 5 && restored.GetLevel(fishing) == 5, "再生成後の強化復元");
            var shadow = service.Definitions.Single(d => d.Effect == UpgradeEffect.ShadowFishing);
            Check(!service.ShadowFishingEnabled, "影釣りは未購入");
            Check(service.TryBuy(shadow, 0, out _) && service.ShadowFishingEnabled
                && inventory.Balance == 100, "影釣りの購入");
            Check(!service.TryBuy(shadow, 0, out _)
                && new UpgradeService(new Inventory(save), EconomyChecks.Assets).ShadowFishingEnabled, "影釣りの重複購入と復元");
            int[] shadowWaits = { 30, 24, 18, 12, 6, 0 };
            for (int level = 1; level <= shadowWaits.Length; level++)
            {
                Check(UpgradeService.GetShadowWaitSeconds(level) == shadowWaits[level - 1], "影釣りの待機 " + level);
                Check(Mathf.Abs(UpgradeService.GetShadowSuccessRate(level) - (0.4f + level * 0.1f)) < 0.0001f,
                    "影釣りの成功率 " + level);
            }
            Check(save.LoadSaveData().audioSettings.masterVolume == 0.42f
                && save.HasShownDialogue("preserve-me"), "音量と会話履歴の保持");

            VerifyEffects(service);
            VerifyCatchUpgrades();
            VerifyExpandedLevels();

            // 調合は残高を変えず、同じ魚を2回消費できない
            var recipe = EconomyChecks.Assets.Recipes.Single(r => r.RewardItem.ItemId == 3000);
            var trade = new ExchangePointService(inventory, catalog);
            inventory.Add(1001);
            Check(trade.TryExchange(recipe, 1, out _), "アジから薬を調合");
            Check(inventory.GetCount(1001) == 0 && inventory.GetCount(3000) == 1 && inventory.Balance == 100, "調合の増減");
            Check(!trade.TryExchange(recipe, 1, out _) && !trade.TryExchange(recipe, 0, out _)
                && !trade.TryExchange(recipe, -1, out _), "材料不足と無効数量");
            Check(new Inventory(save).GetCount(3000) == 1, "ポーション保存復元");
            Check(!trade.TryBuy(catalog.FindById(3000), 1, out _), "ポーションは調合専用");

            // 保存先への書き込みを意図的に失敗させ、状態と既存ファイルの原子性を確認する
            Check(save.WriteSaveData(new GameData { hasEconomy = true, balance = 500 }), "失敗検証の初期化");
            inventory = new Inventory(save);
            service = new UpgradeService(inventory, EconomyChecks.Assets);
            inventory.Add(1001);
            string before = File.ReadAllText(path);
            using (var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                // 作業ファイル名に依存せず、セーブ本体の置き換えを実際に拒否する
                Debug.Log("UPGRADE EXPECTED SAVE FAILURES BEGIN");
                Check(!service.TryBuy(movement, 0, out _) && inventory.Balance == 500 && service.GetLevel(movement) == 0, "保存失敗で強化と残高を維持");
                Check(!new ExchangePointService(inventory, catalog).TryExchange(recipe, 1, out _)
                    && inventory.GetCount(1001) == 1 && inventory.GetCount(3000) == 0, "保存失敗で材料と完成品を維持");
                Debug.Log("UPGRADE EXPECTED SAVE FAILURES END");
                Check(File.ReadAllText(path) == before, "保存失敗でも既存ファイルを維持");
            }

            // 旧セーブのフィールド欠落は未強化として扱う
            File.WriteAllText(path, "{\"hasEconomy\":true,\"balance\":99,\"ownedItems\":[]}");
            inventory = new Inventory(save);
            service = new UpgradeService(inventory, EconomyChecks.Assets);
            Check(service.GetLevel(movement) == 0 && service.MoveSpeedMultiplier == 1, "旧セーブ互換");
            Check(!service.TryBuy(movement, 0, out _) && inventory.Balance == 99 && service.GetLevel(movement) == 0, "残高不足");
            File.WriteAllText(path, "{\"hasEconomy\":true,\"balance\":500,\"ownedItems\":[],\"upgradeLevels\":[{\"upgradeId\":1,\"level\":21}]}");
            inventory = new Inventory(save);
            Check(!new UpgradeService(inventory, EconomyChecks.Assets).TryBuy(movement, 0, out _) && save.LoadSaveData().upgradeLevels[0].level == 21,
                "不正な保存段階を上書きしない");
            Check(FishingMiniGameChecks.Run() != null, "既存釣り検証");
            Debug.Log("UPGRADE CHECKS PASSED");
        }
        finally
        {
            save.DeleteSaveData();
        }
    }

    /// <summary>通常の4強化を20回購入し、上限と累積効果を確認する</summary>
    private static void VerifyExpandedLevels()
    {
        var inventory = new Inventory();
        Check(inventory.TryRestorePersistentData(new EconomySnapshotData { balance = 1000000 }, out _), "拡張検証残高");
        var service = new UpgradeService(inventory, EconomyChecks.Assets);
        foreach (var effect in new[] { UpgradeEffect.MoveSpeed, UpgradeEffect.FishingGain, UpgradeEffect.MultiHook, UpgradeEffect.SplitRod })
        {
            var definition = service.Definitions.Single(d => d.Effect == effect);
            Check(definition.MaxLevel == 20 && definition.IsValid(), "20段階の定義 " + effect);
            for (int level = 0; level < 20; level++)
                Check(service.TryBuy(definition, level, out _), "購入 " + effect + " " + level);
            Check(service.GetLevel(definition) == 20 && !service.TryBuy(definition, 20, out _), "上限 " + effect);
        }

        Check(Mathf.Abs(service.MoveSpeedMultiplier - 1.90f) < 0.0001f
            && Mathf.Abs(service.FishingGainMultiplier - 2.30f) < 0.0001f, "累積倍率");
        Check(MiniGameResultPresenter.GetMainCount(MiniGameResult.Good, 20) == 22
            && MiniGameResultPresenter.GetMainCount(MiniGameResult.Great, 20) == 24
            && service.SplitRodLevel == 20, "最大釣果");
    }

    /// <summary>針と竿の購入、釣果数、一括追加を検証する</summary>
    /// <example>強化全体の検証から呼ぶ</example>
    private static void VerifyCatchUpgrades()
    {
        var inventory = new Inventory();
        Check(inventory.TryRestorePersistentData(new EconomySnapshotData { balance = 300 }, out _), "検証残高");
        var service = new UpgradeService(inventory, EconomyChecks.Assets);
        var hook = service.Definitions.Single(d => d.Effect == UpgradeEffect.MultiHook);
        var rod = service.Definitions.Single(d => d.Effect == UpgradeEffect.SplitRod);
        Check(hook.Icon != null && rod.Icon != null, "強化アイコン");
        Check(service.TryBuy(hook, 0, out _) && service.MultiHookLevel == 1, "針の購入");
        Check(service.SplitRodLevel == 0, "竿の段階は独立");
        Check(MiniGameResultPresenter.GetMainCount(MiniGameResult.Good, 0) == 1
            && MiniGameResultPresenter.GetMainCount(MiniGameResult.Great, 0) == 2, "未強化の釣果");
        Check(MiniGameResultPresenter.GetMainCount(MiniGameResult.Good, 1) == 3
            && MiniGameResultPresenter.GetMainCount(MiniGameResult.Great, 1) == 5
            && MiniGameResultPresenter.GetMainCount(MiniGameResult.Miss, 5) == 0, "針の釣果");
        Check(service.TryBuy(rod, 0, out _) && service.SplitRodLevel == 1 && service.MultiHookLevel == 1, "竿の購入と針の併用");
        Check(inventory.TryAddCatch(new System.Collections.Generic.Dictionary<int, int> { [1001] = 5, [1002] = 1 })
            && inventory.GetCount(1001) == 5 && inventory.GetCount(1002) == 1, "複数魚の追加");
        Check(!inventory.TryAddCatch(new System.Collections.Generic.Dictionary<int, int> { [1001] = 1, [0] = 1 })
            && inventory.GetCount(1001) == 5, "無効な釣果では一括追加しない");
        var catalog = EconomyChecks.Assets.Items;
        var main = (FishDefinition)catalog.FindById(1001);
        var other = (FishDefinition)catalog.FindById(1002);
        var obj = new GameObject("CatchTargetCheck");
        obj.SetActive(false);
        try
        {
            var provider = obj.AddComponent<Fishing.FishingTargetProvider>();
            var serialized = new SerializedObject(provider);
            var candidates = serialized.FindProperty("_fishCandidates");
            candidates.arraySize = 4;
            candidates.GetArrayElementAtIndex(0).objectReferenceValue = main;
            candidates.GetArrayElementAtIndex(1).objectReferenceValue = other;
            candidates.GetArrayElementAtIndex(2).objectReferenceValue = other;
            candidates.GetArrayElementAtIndex(3).objectReferenceValue = null;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            var extras = provider.SelectExtras(main, 5);
            Check(extras.Count == 1 && extras[0] == other, "追加魚はメイン魚と重複せず候補数を超えない");
            // 検証用の魚を用意し、実アセットの種類数に依存せず上限を確認する
            var fishSet = new FishDefinition[21];
            try
            {
                serialized.Update();
                candidates.arraySize = fishSet.Length;
                for (int i = 0; i < fishSet.Length; i++)
                {
                    fishSet[i] = ScriptableObject.CreateInstance<FishDefinition>();
                    var fishData = new SerializedObject(fishSet[i]);
                    fishData.FindProperty("itemId").intValue = 9000 + i;
                    fishData.ApplyModifiedPropertiesWithoutUndo();
                    candidates.GetArrayElementAtIndex(i).objectReferenceValue = fishSet[i];
                }
                serialized.ApplyModifiedPropertiesWithoutUndo();
                var maximum = provider.SelectExtras(fishSet[0], 20);
                Check(maximum.Count == 20 && maximum.Select(f => f.ItemId).Distinct().Count() == 20,
                    "分裂竿20段階の重複しない追加魚");
            }
            finally
            {
                foreach (var fish in fishSet) if (fish != null) UnityEngine.Object.DestroyImmediate(fish);
            }
        }
        finally { UnityEngine.Object.DestroyImmediate(obj); }
    }

    /// <summary>実際の移動コンポーネントと釣りモデルで倍率の反映を比較する</summary>
    /// <param name="service">最大強化済みの共有状態</param>
    /// <example>固定乱数で強化前後のゲージを比較する</example>
    private static void VerifyEffects(UpgradeService service)
    {
        var player = new GameObject("UpgradeMovementCheck");
        player.SetActive(false);
        var gauge = ScriptableObject.CreateInstance<GaugeMiniGameSettings>();
        try
        {
            var movement = player.AddComponent<PlayerMovement>();
            float original = movement.CurrentMoveSpeed;
            movement.Construct(service);
            Check(Mathf.Abs(movement.CurrentMoveSpeed - original * 1.45f) < 0.0001f, "移動への倍率反映");
            gauge.HeightRange = new Vector2(0.15f, 0.15f);
            gauge.BarSize = 0.3f;
            gauge.GraceSeconds = 0;
            gauge.GainPerSecond = 0.2f;
            var basic = new GaugeMiniGameModel(gauge, new System.Random(7));
            var upgraded = new GaugeMiniGameModel(gauge, new System.Random(7), service.FishingGainMultiplier);
            basic.Tick(0.5f, false);
            upgraded.Tick(0.5f, false);
            Check(Mathf.Abs((upgraded.Progress - gauge.InitialProgress) / (basic.Progress - gauge.InitialProgress) - 1.7f) < 0.001f,
                "釣りゲージの実増加量70%アップ");
            Check(gauge.GainPerSecond == 0.2f && basic.TimeProgress == upgraded.TimeProgress, "設定SOと制限時間を維持");
        }
        finally { UnityEngine.Object.DestroyImmediate(player); UnityEngine.Object.DestroyImmediate(gauge); }
    }

    /// <summary>条件不成立ならバッチ検証を失敗させる</summary>
    /// <param name="condition">期待条件</param><param name="name">検証名</param>
    /// <example>Check(level == 5, "上限")</example>
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Upgrade check failed: " + name);
        Debug.Log("Upgrade OK: " + name);
    }
}
