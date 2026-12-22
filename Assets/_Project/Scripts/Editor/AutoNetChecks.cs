using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using _Project.Scripts.Core;
using _Project.Scripts.Data;
using _Project.Scripts.Data.Fish;
using _Project.Scripts.Data.Item;
using AutoNets;
using ExchangePoint;
using InventoryData;
using R3;
using SaveSettings;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>自動網を一時セーブで購入から再起動後の回収まで検証する</summary>
public static class AutoNetChecks
{
    /// <summary>実セーブや調整済みアセットを変更せずゲーム内の操作を検証する</summary>
    /// <remarks>戻り値はなし</remarks>
    /// <example>Unity -batchmode -executeMethod AutoNetChecks.Run</example>
    [MenuItem("Tools/Validation/Auto Net")]
    public static void Run()
    {
        var save = new SaveService(Path.Combine(Path.GetTempPath(), $"auto-net-{Guid.NewGuid()}.json"));
        var assets = EconomyChecks.Assets;
        Check(assets != null && assets.AutoNetSettings != null, "セットアップ済みの経済設定");
        try
        {
            // 7時に買った最初の網だけが9時と11時の周期を迎える
            using var clock = new GameProgress();
            var inventory = new Inventory(save, assets);
            using var nets = new AutoNetService(inventory, assets, clock, () => 0f);
            nets.Initialize();
            var shop = new ExchangePointService(inventory, assets.Items, nets);
            var tool = assets.Items.FindById(AutoNetSettings.NetId);
            Check(!nets.TryUpgrade(0, out _) && !shop.TryBuy(tool, 1, out _), "未設置の強化と残高不足");
            Check(new Wallet(inventory).TryDeposit(1900), "検証用の貝を入金");
            Check(shop.TryBuy(tool, 1, out _) && inventory.Balance == 1700 && nets.Count == 1
                && inventory.GetCount(tool.ItemId) == 0, "購入・支払い・即設置");
            clock.AdvanceGameTimeByHours(2);
            Check(nets.GetStoredCount(0) == 1, "2時間で1匹");
            clock.AdvanceGameTimeByHours(3);
            Check(nets.GetStoredCount(0) == 2, "5時間で2匹");

            // 12時に設置した残りの網は14時から捕獲を始める
            int remaining = nets.Settings.MaxNets - nets.Count;
            Check(shop.TryBuy(tool, remaining, out _) && nets.Count == nets.Settings.MaxNets, "残りのアンカーまで購入");
            int balance = inventory.Balance;
            Check(!shop.TryBuy(tool, 1, out _) && inventory.Balance == balance, "設置上限を超える購入を拒否");
            clock.AdvanceGameTimeByHours(1);
            Check(nets.GetStoredCount(0) == 3 && nets.GetStoredCount(1) == 0, "端数の持ち越しと網別の起点");

            // 13時から翌朝5時まで一度に進め、19時と翌4時の分類を両方確認する
            var events = new List<(int index, FishDefinition fish)>();
            using var listener = nets.Caught.Subscribe(events.Add);
            clock.AdvanceGameTimeHours(5);
            bool[] oddHours = { false, false, true, true, true, true, true, false };
            bool[] evenHours = { false, false, false, true, true, true, true, false };
            Check(events.Where(c => c.index == 0).Select(c => c.fish.IsAbnormal).SequenceEqual(oddHours)
                && events.Where(c => c.index == 1).Select(c => c.fish.IsAbnormal).SequenceEqual(evenHours),
                "早送りで各周期の昼夜を判定");

            // 各段階の消費素材と周期ごとの増分を独立に検証する
            Check(!nets.TryUpgrade(0, out _), "素材不足なら段階を保持");
            inventory.Add(AutoNetSettings.WoodId, 19);
            inventory.Add(AutoNetSettings.StoneId, 14);
            int[] wood = { 16, 10, 0 }, stone = { 12, 8, 0 }, amount = { 1, 2, 3 };
            for (int level = 0; level < 3; level++)
            {
                int before = nets.GetStoredCount(0);
                Check(nets.TryUpgrade(level, out _) && nets.Level == level + 1 && !nets.TryUpgrade(level, out _),
                    "表示した段階だけを強化");
                Check(inventory.GetCount(AutoNetSettings.WoodId) == wood[level]
                    && inventory.GetCount(AutoNetSettings.StoneId) == stone[level], "木材と石ころの消費");
                clock.AdvanceGameTimeByHours(2);
                Check(nets.GetStoredCount(0) == before + amount[level], "段階ごとの捕獲数");
            }
            Check(!nets.TryUpgrade(3, out _), "強化上限");

            // 全網の保存内容と再読込後の回収結果を照合する
            var snapshot = save.LoadSaveData().autoNets;
            var restored = new Inventory(save, assets);
            using var restarted = new GameProgress();
            using var loaded = new AutoNetService(restored, assets, restarted, () => 0f);
            Check(restored.Balance == balance && loaded.Count == nets.Count && loaded.Level == 3, "残高と全網の強化を復元");
            for (int i = 0; i < loaded.Count; i++)
                Check(loaded.GetStoredCount(i) == nets.GetStoredCount(i), "網ごとの中身を復元");
            loaded.Initialize();
            var reset = save.LoadSaveData().autoNets;
            for (int i = 0; i < loaded.Count; i++)
            {
                Check(snapshot.nets[i].origin == (i == 0 ? 7 : 12) * 3600
                    && snapshot.nets[i].lastProcessed > restarted.GameSeconds.CurrentValue, "網ごとの設置・処理時刻");
                Check(reset.nets[i].lastProcessed == restarted.GameSeconds.CurrentValue
                    && reset.nets[i].origin == reset.nets[i].lastProcessed
                    && loaded.GetStoredCount(i) == nets.GetStoredCount(i), "巻き戻りでは捕獲せず中身を保持");
            }
            Check(loaded.TryCollect(0, out var collected) && loaded.GetStoredCount(0) == 0
                && !loaded.TryCollect(0, out _), "一度だけ回収");
            var after = new Inventory(save, assets);
            foreach (var item in snapshot.nets[0].fish)
                Check(collected[(FishDefinition)assets.Items.FindById(item.itemId)] == item.count
                    && after.GetCount(item.itemId) == item.count, "魚種ごとの移動を一括保存");

            // 壊れた網が他の取引で上書きされないことを確認する
            var damaged = save.LoadSaveData();
            damaged.autoNets.nets[0].fish.Add(new OwnedItemData { itemId = int.MaxValue, count = 1 });
            Check(save.WriteSaveData(damaged) && !new Wallet(new Inventory(save, assets)).TryDeposit(1), "未知の魚IDを拒否");
            CheckWeights(assets);
            CheckFailedWrites(assets);
            CheckWeeklyRules(assets);
            CheckSpeciesRestrictions(assets);
            CheckOverlappingPickup(assets);
            Debug.Log("AUTO NET CHECKS PASSED");
        }
        finally { save.DeleteSaveData(); }
    }

    /// <summary>網の捕獲と回収で、異なる時点の掟を二重に適用しないことを検証する</summary>
    /// <param name="assets">実際の網と魚種の設定</param>
    /// <example>通常の購入と強化の検証後に実行する</example>
    private static void CheckWeeklyRules(EconomyAssets assets)
    {
        const string path = "Assets/_Project/Scripts/Rule/Rule_";
        var doubleNet = AssetDatabase.LoadAssetAtPath<RuleData>(path + "NetsOnly.asset");
        var limit = AssetDatabase.LoadAssetAtPath<RuleData>(path + "CatchLimit.asset");
        var polar = AssetDatabase.LoadAssetAtPath<RuleData>(path + "EndlessNight.asset");
        var inventory = new Inventory();
        using var clock = new GameProgress();
        using var menus = new Input.MenuInputService();
        using var rules = new WeeklyRuleService(new[] { doubleNet, limit, polar }, clock, menus,
            new Controller.ClockController(), assets, inventory);
        using var nets = new AutoNetService(inventory, assets, clock, () => 0f);
        nets.Initialize();
        rules.BeginWeek(1);
        Check(rules.Select(doubleNet.RuleId) && !rules.CanUseRod, "竿を止めて設置物を強化");
        Check(new Wallet(inventory).TryDeposit(1000) && nets.TryBuyNet(1, out _), "設置物の検証用の網");
        clock.AdvanceGameTimeByHours(4);
        Check(nets.GetStoredCount(0) == 4, "倍率は捕獲時だけ反映");
        rules.BeginWeek(2);
        Check(rules.Select(limit.RuleId), "匹数制限を選択");
        clock.AdvanceGameTimeByHours(2);
        Check(nets.GetStoredCount(0) == 5 && rules.Capture().day.fishCount == 0, "未回収分は数えない");
        Check(nets.TryCollect(0, out var catchCounts) && catchCounts.Values.Sum() == 5 && !nets.TryCollect(0, out _)
            && rules.Capture().day.fishCount == 5, "前週分を含む回収で一度だけ数える");

        // 昼のまま極夜を選び、夜の魚と専用魚の区別を確認する
        rules.BeginWeek(3);
        Check(rules.Select(polar.RuleId), "極夜を選択");
        clock.AdvanceGameTimeByHours(2);
        Check(nets.TryCollect(0, out var night) && night.Keys.All(f => f.IsAbnormal && !f.IsSpecialFishingOnly),
            "極夜の昼は通常の夜魚を捕獲");
    }

    /// <summary>網でも捕獲周期の指定魚と除外魚を反映するか検証する</summary>
    /// <param name="assets">正規の魚カタログ</param>
    private static void CheckSpeciesRestrictions(EconomyAssets assets)
    {
        var mustCatch = AssetDatabase.LoadAssetAtPath<RuleData>("Assets/_Project/Scripts/Rule/Rule_MustCatchFish.asset");
        var inventory = new Inventory();
        using var clock = new GameProgress();
        using var menus = new Input.MenuInputService();
        using var rules = new WeeklyRuleService(new[] { mustCatch }, clock, menus,
            new Controller.ClockController(), assets, inventory);
        using var nets = new AutoNetService(inventory, assets, clock, () => 0f);
        var state = new WeeklyRuleSaveData { week = 1, selectedId = mustCatch.RuleId,
            candidates = new List<string> { mustCatch.RuleId } };
        int morning = (int)Math.Floor((clock.GameSeconds.CurrentValue - 25200d) / 86400d);
        state.effects.Add(new WeeklyRuleEffectData { kind = WeeklyRuleEffect.OnlyFish,
            itemId = 1005, startMorning = morning, endMorning = morning + 1 });
        Check(rules.Restore(state), "指定魚の掟を復元");
        Check(new Wallet(inventory).TryDeposit(300) && nets.TryBuyNet(1, out _), "魚種制限の検証用の網");
        clock.AdvanceGameTimeByHours(2);
        Check(nets.ProcessTime() && nets.TryCollect(0, out var forced)
            && forced.Count == 1 && forced.Keys.Single().ItemId == 1005, "網が指定魚を捕獲しない");

        state.effects.Clear();
        state.effects.Add(new WeeklyRuleEffectData { kind = WeeklyRuleEffect.ExcludeFish,
            itemId = 1001, startMorning = morning, endMorning = morning + 1 });
        Check(rules.Restore(state), "除外魚の掟を復元");
        clock.AdvanceGameTimeByHours(2);
        Check(nets.ProcessTime() && nets.TryCollect(0, out var filtered)
            && filtered.Keys.All(f => f.ItemId != 1001), "網が除外魚を捕獲した");
    }

    /// <summary>二つの接近範囲で一度目と二度目の回収が同じ位置から行えるか検証する</summary>
    /// <param name="assets">正規の経済設定</param>
    private static void CheckOverlappingPickup(EconomyAssets assets)
    {
        string path = Path.Combine(Path.GetTempPath(), $"auto-net-overlap-{Guid.NewGuid()}.json");
        var save = new SaveService(path);
        var root = new GameObject("Auto net overlap fixture");
        AutoNets.Visual.AutoNetToast toast = null;
        TMPro.TMP_FontAsset font = null;
        try
        {
            using var clock = new GameProgress();
            var inventory = new Inventory(save, assets);
            using var nets = new AutoNetService(inventory, assets, clock, () => 0f);
            Check(new Wallet(inventory).TryDeposit(500) && nets.TryBuyNet(2, out _), "重複範囲の網を二基購入");
            clock.AdvanceGameTimeByHours(2);
            Check(nets.ProcessTime() && nets.GetStoredCount(0) == 1 && nets.GetStoredCount(1) == 1, "両方に一匹");
            var player = root.AddComponent<PlayerInputReader>();
            root.transform.position = new Vector3(1.8f, 0, 0);
            using var presenter = new AutoNetPresenter(nets, null, player);
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var views = (List<AutoNetView>)typeof(AutoNetPresenter).GetField("_views", flags).GetValue(presenter);
            for (int i = 0; i < 2; i++)
            {
                var go = new GameObject("Net " + i);
                go.transform.SetParent(root.transform);
                go.transform.position = new Vector3(4 * i, 0, 0);
                var view = go.AddComponent<AutoNetView>();
                view.Connector.GetType().GetProperty("IsPlayerNearby").GetSetMethod(true).Invoke(view.Connector, new object[] { true });
                views.Add(view);
            }
            var collect = typeof(AutoNetPresenter).GetMethod("CollectNearest", flags);
            bool Press() => (bool)collect.Invoke(presenter, null);

            // フォントのアトラスとマテリアルも共有しない検証専用フォントを生成する
            font = TMPro.TMP_FontAsset.CreateFontAsset(assets.Font.sourceFontFile);
            Check(font != null, "検証専用のフォント");
            toast = AutoNets.Visual.AutoNetToast.Get(root.scene, font);
            Check(Press() && nets.GetStoredCount(0) == 0 && nets.GetStoredCount(1) == 1, "近い網を先に回収");
            Check(Press() && nets.GetStoredCount(1) == 0 && inventory.Items.Values.Sum() == 2, "空の網が隣の回収を妨げた");
            Check(!Press(), "両方空でも回収入力を消費した");

            // 次の周期では保存失敗時も回収入力を占有し、魚を減らさずに再試行できる
            clock.AdvanceGameTimeByHours(2);
            Check(nets.ProcessTime() && nets.GetStoredCount(0) == 1 && nets.GetStoredCount(1) == 1, "次周期の釣果");
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                Check(Press() && nets.GetStoredCount(0) == 1 && nets.GetStoredCount(1) == 1
                    && inventory.Items.Values.Sum() == 2, "回収可能な網の保存失敗で別の操作へ流れた");
            Check(Press() && Press() && inventory.Items.Values.Sum() == 4, "保存復旧後の回収");
        }
        finally
        {
            if (toast != null) Object.DestroyImmediate(toast.gameObject);
            if (font != null) Object.DestroyImmediate(font);
            Object.DestroyImmediate(root);
            save.DeleteSaveData();
        }
    }

    /// <summary>保存を意図的に失敗させ全操作の状態と通知を確認する</summary>
    /// <param name="assets">正規の経済設定</param><example>独立した一時保存先で呼ぶ</example>
    private static void CheckFailedWrites(EconomyAssets assets)
    {
        string path = Path.Combine(Path.GetTempPath(), $"auto-net-failure-{Guid.NewGuid()}.json");
        var save = new SaveService(path);
        try
        {
            // 一匹と初回強化分の素材を用意してから既存セーブの置き換えを妨げる
            var inventory = new Inventory(save, assets);
            using var clock = new GameProgress();
            using var nets = new AutoNetService(inventory, assets, clock, () => 0f);
            Check(new Wallet(inventory).TryDeposit(1000) && nets.TryBuyNet(1, out _), "保存失敗検証用の網");
            inventory.Add(AutoNetSettings.WoodId, 3);
            inventory.Add(AutoNetSettings.StoneId, 2);
            clock.AdvanceGameTimeByHours(2);
            Check(nets.ProcessTime(), "保存失敗検証用の魚");
            clock.AdvanceGameTimeByHours(2);
            string before = File.ReadAllText(path);

            // 失敗中は通知も時刻の消化もせず、保存復旧後に同じ周期を一度だけ処理する
            int events = 0;
            using var listener = nets.Caught.Subscribe(_ => events++);
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Check(!nets.TryBuyNet(1, out _) && inventory.Balance == 800 && nets.Count == 1, "設置失敗で残高を保持");
                Check(!nets.TryUpgrade(0, out _) && nets.Level == 0 && inventory.GetCount(AutoNetSettings.WoodId) == 3
                    && inventory.GetCount(AutoNetSettings.StoneId) == 2, "強化失敗で素材を保持");
                Check(!nets.TryCollect(0, out _) && inventory.Items.Count == 2 && nets.GetStoredCount(0) == 1, "回収失敗で魚を保持");
                Check(!nets.ProcessTime() && nets.GetStoredCount(0) == 1 && events == 0, "捕獲失敗で通知を抑止");
                Check(File.ReadAllText(path) == before, "失敗中の保存内容を保持");
            }

            Check(nets.ProcessTime() && nets.GetStoredCount(0) == 2 && events == 1, "未確定の周期を再処理");
        }
        finally
        {
            save.DeleteSaveData();
        }
    }

    /// <summary>売値の異なるダミー魚と固定乱数で進行度の影響を検証する</summary>
    /// <param name="source">複製元の正規経済設定</param><example>実アセットの価格を保ったまま検証する</example>
    private static void CheckWeights(EconomyAssets source)
    {
        var assets = Object.Instantiate(source);
        var catalog = Object.Instantiate(source.Items);
        var cheap = ScriptableObject.CreateInstance<FishDefinition>();
        var dear = ScriptableObject.CreateInstance<FishDefinition>();
        try
        {
            // 2種類の売値を持つ昼の抽選候補を検証専用カタログに置く
            var items = new SerializedObject(catalog);
            var array = items.FindProperty("_items");
            array.arraySize = 3;
            array.GetArrayElementAtIndex(0).objectReferenceValue = source.Items.FindById(AutoNetSettings.NetId);
            var fish = new[] { cheap, dear };
            for (int i = 0; i < fish.Length; i++)
            {
                var data = new SerializedObject(fish[i]);
                data.FindProperty("itemId").intValue = 9000 + i;
                data.FindProperty("_spawnWeight").intValue = 60 - i;
                data.ApplyModifiedPropertiesWithoutUndo();
                array.GetArrayElementAtIndex(i + 1).objectReferenceValue = fish[i];
            }
            items.ApplyModifiedPropertiesWithoutUndo();
            var economy = new SerializedObject(assets);
            economy.FindProperty("_items").objectReferenceValue = catalog;
            economy.ApplyModifiedPropertiesWithoutUndo();

            // 同じ乱数が進行度0では安い魚、達成フラグ加算後は高い魚になる
            float bias = assets.AutoNetSettings.ValueBiasPerProgress;
            Check(AutoNetService.Weight(0, 2, bias) == 1 && AutoNetService.Weight(1, 2, bias) > AutoNetService.Weight(1, 0, bias),
                "進行度が高いほど高順位の重みが増える");
            var inventory = new Inventory();
            using var clock = new GameProgress();
            using var nets = new AutoNetService(inventory, assets, clock, () => 0.45f);
            nets.Initialize();
            Check(new Wallet(inventory).TryDeposit(300) && nets.TryBuyNet(1, out _), "抽選用の網を設置");
            clock.SetStoryFlag(StoryFlag.None);
            clock.AdvanceGameTimeByHours(2);
            Check(nets.TryCollect(0, out var first) && first.ContainsKey(cheap), "進行度0とNoneの除外");
            clock.SetStoryFlag(StoryFlag.FirstFishingCompleted);
            clock.AdvanceGameTimeByHours(2);
            Check(nets.TryCollect(0, out var second) && second.ContainsKey(dear), "売値順位を使った重み付き抽選");
        }
        finally
        {
            Object.DestroyImmediate(cheap);
            Object.DestroyImmediate(dear);
            Object.DestroyImmediate(catalog);
            Object.DestroyImmediate(assets);
        }
    }

    /// <summary>期待値を満たさない場合に実行を中断する</summary>
    /// <param name="condition">成立すべき条件</param><param name="name">検証項目名</param>
    /// <remarks>戻り値はなし</remarks>
    /// <example>Check(nets.Count == 1, "購入")</example>
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("自動網の検証失敗 " + name);
        Debug.Log("自動網 OK " + name);
    }
}
