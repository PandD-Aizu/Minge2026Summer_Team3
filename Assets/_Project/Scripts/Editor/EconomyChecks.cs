using System;
using System.IO;
using _Project.Scripts.Core;
using _Project.Scripts.Data;
using _Project.Scripts.Data.Fish;
using _Project.Scripts.Data.Item;
using Controller;
using ExchangePoint;
using Input;
using InventoryData;
using SaveSettings;
using UnityEditor;
using UnityEngine;
using Upgrades;

/// <summary>取引と保存の境界条件を実データで検証する</summary>
public static class EconomyChecks
{
    public static EconomyAssets Assets => AssetDatabase.LoadAssetAtPath<EconomyAssets>(
        "Assets/_Project/AddressableAssets/Economy/EconomyAssets.asset");

    /// <summary>独立した一時セーブで検証し、実プレイヤーの保存には触れない</summary>
    /// <example>Unity -batchmode -executeMethod EconomyChecks.Run</example>
    [MenuItem("Tools/Validation/Economy")]
    public static void Run()
    {
        EnsureFont();
        var path = Path.Combine(Path.GetTempPath(), "economy-" + Guid.NewGuid() + ".json");
        var save = new SaveService(path);
        var catalog = AssetDatabase.LoadAssetAtPath<ItemCatalog>("Assets/_Project/SO/Item/ItemCatalog.asset");
        var fish = (FishDefinition)catalog.FindById(1001);
        var item = catalog.FindById(2000);
        var recipes = Assets.Recipes;
        try
        {
            var inventory = new Inventory(save);
            var wallet = new Wallet(inventory);
            var service = new ExchangePointService(inventory, catalog);
            Check(wallet.Balance == 100, "初期残高");
            Check(service.TryBuy(item, 1, out _), "購入成功");
            Check(wallet.Balance == 0 && inventory.GetCount(2000) == 1, "購入の増減");
            Check(new Inventory(save).Balance == 0, "残高0の復元");
            Check(!service.TryBuy(item, 1, out _), "残高不足");
            Check(!service.TrySell(fish, 1, out _), "魚不足");
            inventory.Add(1001, 3);
            Check(service.TrySell(fish, 2, out _), "複数売却");
            Check(wallet.Balance == 200 && inventory.GetCount(1001) == 1, "売却の増減");
            Check(!service.TrySell(fish, 0, out _) && !service.TrySell(fish, -1, out _), "不正数量");
            Check(!inventory.Remove(1001, -1), "負の消費");
            Check(recipes.Length == 3 && recipes[0].RewardItem.ItemId == 2000
                && recipes[1].RewardItem.ItemId == 3000
                && recipes[2].CostFish.ItemId == 1001 && recipes[2].RewardItem.ItemId == ConsumableEffects.AjiBaitId
                && recipes[2].CostAmount == 1 && recipes[2].RewardAmount == 1, "交換レシピ");
            Check(service.TryExchange(recipes[0], 1, out _), "直接交換");
            Check(!service.TryExchange(recipes[0], 1, out _), "連続交換の不足");
            Check(wallet.Balance == 200 && inventory.GetCount(1001) == 0, "直接交換は残高を保持");
            var restored = new Inventory(save);
            Check(restored.Balance == 200 && restored.GetCount(recipes[0].RewardItem.ItemId) == inventory.GetCount(recipes[0].RewardItem.ItemId), "所持品復元");
            Check(wallet.TryDeposit(int.MaxValue - 200), "最大残高");
            inventory.Add(1001);
            Check(!service.TrySell(fish, 1, out _) && inventory.GetCount(1001) == 1, "残高上限で魚を保持");
            var before = inventory.GetCount(2000);
            inventory.Add(2000, int.MaxValue - before);
            Check(!service.TryBuy(item, 1, out _) && wallet.Balance == int.MaxValue, "所持数上限で残高を保持");
            Check(!service.TryExchange(recipes[0], int.MaxValue, out _), "交換数量の乗算上限");
            Check(Assets.Shell != null && Assets.Cooler != null && Assets.Font != null, "交換所の画像とフォント");

            // 一括売却と餌の交換を独立した初期状態で検証する
            save.WriteSaveData(new GameData { useDefaultAudioSettings = true });
            var batchInventory = new Inventory(save);
            var batch = new ExchangePointService(batchInventory, catalog);
            batchInventory.Add(1001, 3);
            batchInventory.Add(2000);
            batchInventory.Add(4003, 2);
            Check(batch.TryExchange(recipes[2], 1, out _) && batchInventory.GetCount(1001) == 2
                && batchInventory.GetCount(ConsumableEffects.AjiBaitId) == 1, "餌の交換");
            Check(!batch.TryExchange(recipes[2], 3, out _), "餌の材料不足");
            Check(batch.TryGetSale(out var counts, out long revenue) && counts.Count == 2
                && counts[1001] == 2 && counts[4003] == 2 && revenue == 2L * fish.SellPrice + 20, "一括売却の集計");
            Check(batch.TrySellAll(4, revenue, out _) && batchInventory.Balance == 100 + revenue
                && batchInventory.GetCount(1001) == 0 && batchInventory.GetCount(4003) == 0
                && batchInventory.GetCount(2000) == 1, "一括売却の保存");
            Check(!batch.TrySellAll(4, revenue, out _) && !batch.TrySellAll(0, 0, out _), "一括売却の再実行拒否");
            Check(new Inventory(save).Balance == batchInventory.Balance, "一括売却の残高復元");

            CheckRuleTrades(Assets, fish);
            CheckRuleInventory(Assets);

            // 旧形式と破損セーブを別々に検証する
            save.WriteSaveData(new GameData { useDefaultAudioSettings = true });
            Check(new Inventory(save).Balance == 100, "旧形式の初期化");
            save.WriteSaveData(new GameData { hasEconomy = true, balance = -1 });
            Check(!new Wallet(new Inventory(save)).TryDeposit(1), "不正保存値の保護");
            Check(save.LoadSaveData().balance == -1, "不正セーブを上書きしない");
            Debug.Log("ECONOMY CHECKS PASSED");
        }
        finally
        {
            save.DeleteSaveData();
        }
    }

    /// <summary>同種の保留分と通常分、禁売、強化費用の表示額と決済額を照合する</summary>
    /// <param name="assets">交換所と共有する実アセット</param>
    /// <param name="fish">餌の材料になる通常魚</param>
    /// <example>EconomyChecks.Run から保存先のない所持品で実行する</example>
    private static void CheckRuleTrades(EconomyAssets assets, FishDefinition fish)
    {
        const string root = "Assets/_Project/Scripts/Rule/Rule_";
        var seek = AssetDatabase.LoadAssetAtPath<RuleData>(root + "SeekEnemy.asset");
        var duty = AssetDatabase.LoadAssetAtPath<RuleData>(root + "NightDuty.asset");
        var purse = AssetDatabase.LoadAssetAtPath<RuleData>(root + "PurseLimit.asset");
        var inventory = new Inventory();
        using var progress = new GameProgress();
        using var menus = new MenuInputService();
        using var rules = new WeeklyRuleService(new[] { seek, duty, purse }, progress, menus,
            new ClockController(), assets, inventory);
        var service = new ExchangePointService(inventory, assets.Items, rules: rules);

        // 3匹のうち当日分2匹は、単品売り・一括売り・交換のすべてで保留する
        rules.BeginWeek(1);
        Check(rules.Select(seek.RuleId), "発見義務を選択");
        inventory.Add(fish.ItemId, 3);
        rules.RecordCatch(fish.ItemId, 2);
        Check(!service.TrySell(fish, 2, out _) && !service.TryExchange(assets.Recipes[2], 2, out _), "保留分の引渡し禁止");
        Check(service.TryGetSale(out var counts, out var revenue) && counts[fish.ItemId] == 1
            && revenue == fish.SellPrice, "前日分だけ一括売却の対象");
        progress.AdvanceGameTimeSeconds(86400);
        Check(inventory.GetCount(fish.ItemId) == 1 && service.SaleCount(fish) == 1, "未発見で当日分だけ没収");

        // 夜魚を1匹売却して特典を検査し、翌日の禁売は単品売りにも一括売りにも適用する
        rules.BeginWeek(2);
        Check(rules.Select(duty.RuleId), "夜釣りを選択");
        var night = rules.RedFish;
        Check(night != null && night.IsAbnormal, "特別な赤い夜魚を登録済み");
        inventory.Add(night.ItemId, 2);
        int before = inventory.Balance;
        int price = service.SalePrice(night);
        Check(price > night.SellPrice && service.TrySell(night, 1, out _)
            && inventory.Balance - before == price, "夜魚の見積もりと売却額が一致");
        progress.AdvanceGameTimeSeconds(86400);
        Check(service.SaleCount(night) == 0 && !service.TrySell(night, 1, out _)
            && service.TrySellAll(1, fish.SellPrice, out _) && inventory.GetCount(night.ItemId) == 1, "禁売対象を一括売却から除外");

        // 同じ強化の通常価格を基準にして半額から翌日の倍額への切り替わりを検査する
        rules.BeginWeek(3);
        Check(rules.Select(purse.RuleId), "所持金の上限を選択");
        var upgrades = new UpgradeService(inventory, assets, rules);
        var definition = assets.Upgrades[0];
        int basePrice = definition.GetNextStage(0).Price;
        int discount = upgrades.UpgradeCost(basePrice);
        var wallet = new Wallet(inventory);
        Check(wallet.TryDeposit(purse.requireCount + basePrice), "強化資金を用意");
        before = wallet.Balance;
        Check(discount < basePrice && upgrades.TryBuy(definition, 0, out _)
            && before - wallet.Balance == discount, "強化の見積もりと支払額が一致");
        progress.AdvanceGameTimeSeconds(86400);
        Check(upgrades.UpgradeCost(basePrice) == basePrice * 2, "所持金の超過で強化費用が倍額");
    }

    /// <summary>実際のインベントリで赤い餌の決定操作と捕食の警告欄を検査する</summary>
    /// <param name="assets">餌の画像と日本語フォントの取得元</param>
    /// <example>EconomyChecks.Run の取引検証後に呼ぶ</example>
    private static void CheckRuleInventory(EconomyAssets assets)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefab/Canvas/InventoryUI.prefab");
        var instance = UnityEngine.Object.Instantiate(prefab);
        try
        {
            var view = instance.GetComponent<InventoryView>();
            bool used = false;
            view.AddRedBait(assets.Items.FindById(ConsumableEffects.AjiBaitId), assets.Font, () => used = true);
            var slot = view.Navigation.Pages[2].content.Find("RedBait");
            Check(slot != null, "赤い餌を素材欄に表示");
            slot.GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
            Check(used, "赤い餌の決定入力");

            view.ShowRuleHint("怪物化して敗北", assets.Font);
            var label = new SerializedObject(view).FindProperty("controls").objectReferenceValue as TMPro.TMP_Text;
            Check(label != null && label.text.Contains("怪物化して敗北") && label.font == assets.Font, "捕食の警告表示");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(instance);
        }
    }

    /// <summary>既存の日本語フォントから取引UI専用の動的フォントを生成する</summary>
    /// <example>初回の検証前に呼ぶ</example>
    private static void EnsureFont()
    {
        const string path = "Assets/_Project/AddressableAssets/Economy/TradeFont.asset";
        if (AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>(path) != null) return;
        var source = AssetDatabase.LoadAssetAtPath<Font>("Assets/TextMesh Pro/Fonts/KleeOne-Regular.ttf");
        var font = TMPro.TMP_FontAsset.CreateFontAsset(source, 48, 5,
            UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA, 1024, 1024, TMPro.AtlasPopulationMode.Dynamic, true);
        font.name = "TradeFont";
        AssetDatabase.CreateAsset(font, path);
        AssetDatabase.AddObjectToAsset(font.material, font);
        foreach (var atlas in font.atlasTextures) AssetDatabase.AddObjectToAsset(atlas, font);
        AssetDatabase.SaveAssets();
    }

    /// <summary>条件が成立しない場合に検証を失敗させる</summary>
    /// <param name="condition">期待条件</param><param name="name">検証名</param>
    /// <example>Check(balance == 100, "初期残高")</example>
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Economy check failed: " + name);
        Debug.Log("Economy OK: " + name);
    }
}
