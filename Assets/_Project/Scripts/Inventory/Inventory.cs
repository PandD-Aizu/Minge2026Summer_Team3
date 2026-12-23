using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using SaveSettings;
using AutoNets;
using _Project.Scripts.Data;
using _Project.Scripts.Data.Fish;
using UnityEngine;
using VContainer;

namespace InventoryData
{
    /// <summary>所持品と残高を同一スナップショットで保存する</summary>
    public class Inventory
    {
        /// <summary>夜釣り開始時の所持数・所持金・強化段階・網を保持する</summary>
        public sealed class Snapshot
        {
            internal readonly Dictionary<int, int> Items;
            internal readonly Dictionary<int, int> Levels;
            internal readonly int Balance;
            internal readonly AutoNetState Nets;

            /// <summary>現在の所持品と網のコピーを保存点に記録する</summary>
            /// <param name="items">所持品</param><param name="levels">強化段階</param>
            /// <param name="balance">残高</param><param name="nets">設置済みの網</param>
            /// <example>CreateSnapshotから現在の状態を渡す</example>
            internal Snapshot(Dictionary<int, int> items, Dictionary<int, int> levels, int balance, AutoNetState nets)
            {
                Items = new Dictionary<int, int>(items);
                Levels = new Dictionary<int, int>(levels);
                Balance = balance;
                Nets = CopyNets(nets);
            }
        }

        private Dictionary<int, int> _items = new();
        // 強化はアイテム所持数と分離し、残高と同じスナップショットで保存する
        private Dictionary<int, int> _upgradeLevels = new();
        internal AutoNetState Nets { get; private set; } = new();
        internal Func<EconomySnapshotData, bool> SaveNetProgress { get; set; }
        private readonly SaveService _save;
        private readonly EconomyAssets _economy;
        private readonly bool _loadFailed;
        public IReadOnlyDictionary<int, int> Items => new ReadOnlyDictionary<int, int>(_items);
        public int Balance { get; private set; } = 100;
        public bool CanRestorePersistentData => !_loadFailed;

        /// <summary>保存先を持たない検証用の所持品を作る</summary>
        /// <example>new Inventory()でメモリ上だけの検証を行う</example>
        public Inventory() { }

        /// <summary>再挑戦で戻す所持品・所持金・強化・網の保存点を作る</summary>
        /// <returns>現在の状態をコピーした保存点</returns>
        /// <example>夜釣りへ出発する段階で一度だけ呼ぶ</example>
        public Snapshot CreateSnapshot() => new(_items, _upgradeLevels, Balance, Nets);

        /// <summary>所持品、残高、強化、網を週開始の保存形式へ写す</summary>
        /// <returns>独立した経済状態のコピー</returns>
        /// <example>GameSaveCoordinatorが週の開始と毎朝に取得する</example>
        public EconomySnapshotData CapturePersistentData() => CaptureEconomy(_items, _upgradeLevels, Balance, CopyNets(Nets));

        /// <summary>保存された経済状態を検証して所持品へ反映する</summary>
        /// <param name="data">CapturePersistentDataで取得した値</param>
        /// <param name="error">無効な値があれば理由</param>
        /// <returns>反映できた場合はtrue</returns>
        /// <example>週初めの再挑戦で呼ぶ</example>
        public bool TryRestorePersistentData(EconomySnapshotData data, out string error)
        {
            error = "保存された所持品データが無効";
            if (!CanRestoreEconomy(data)) return false;

            var items = new Dictionary<int, int>();
            foreach (var item in data.ownedItems)
                items.Add(item.itemId, item.count);
            var levels = new Dictionary<int, int>();
            foreach (var upgrade in data.upgradeLevels)
                levels.Add(upgrade.upgradeId, upgrade.level);

            RestoreLegacyFishLamp(items, levels);
            _items = items;
            _upgradeLevels = levels;
            Balance = data.balance;
            // 網が記録されていない旧形式は既存の状態を引き継ぐ
            if (data.hasAutoNets) Nets = CopyNets(data.autoNets);
            error = null;
            return true;
        }

        /// <summary>所持品と網の保存状態をまとめて検査する</summary>
        /// <param name="data">復元する経済状態</param>
        /// <returns>現在の設定で復元可能ならtrue</returns>
        /// <example>週初めへ復元するデータを保存前に確認する</example>
        internal bool CanRestoreEconomy(EconomySnapshotData data) => !_loadFailed && IsValidPersistentData(data)
            && (!data.hasAutoNets || (data.autoNets != null && ValidNets(data.autoNets, _economy)));

        /// <summary>経済データの数量、ID、重複、強化上限を変更前に検査する</summary>
        /// <param name="data">検査する保存状態</param>
        /// <returns>所持品へ安全に復元できる場合はtrue</returns>
        /// <example>複数の保存領域を一括で復元する前に呼ぶ</example>
        public static bool IsValidPersistentData(EconomySnapshotData data)
        {
            if (data == null || data.balance < 0 || data.ownedItems == null || data.upgradeLevels == null)
                return false;

            var itemIds = new HashSet<int>();
            foreach (var item in data.ownedItems)
                if (item == null || item.itemId <= 0 || item.itemId == AutoNetSettings.NetId
                    || item.count <= 0 || !itemIds.Add(item.itemId))
                    return false;

            var upgradeIds = new HashSet<int>();
            foreach (var upgrade in data.upgradeLevels)
                if (upgrade == null || upgrade.upgradeId <= 0 || upgrade.level <= 0
                    || upgrade.level > Upgrades.UpgradeDefinition.MaximumLevel
                    || !upgradeIds.Add(upgrade.upgradeId))
                    return false;

            return true;
        }

        /// <summary>新規開始用に所持品、残高、強化、網を初期値へ戻す</summary>
        /// <returns>既存セーブを安全に扱える場合はtrue</returns>
        /// <example>GameSaveCoordinatorがタイトルの新規開始前に呼ぶ</example>
        public bool ResetForNewGame()
        {
            if (_loadFailed) return false;
            _items = new Dictionary<int, int>();
            _upgradeLevels = new Dictionary<int, int>();
            Nets = new AutoNetState();
            Balance = 100;
            return true;
        }

        /// <summary>保存成功を確認してから保存点の所持品・所持金・強化・網へ戻す</summary>
        /// <param name="snapshot">同じセッションで取得した保存点</param>
        /// <param name="error">復元に失敗した理由</param>
        /// <returns>ファイルとメモリの両方へ復元できた場合はtrue</returns>
        /// <example>再挑戦時にTryRestoreSnapshot(checkpoint, out error)を呼ぶ</example>
        public bool TryRestoreSnapshot(Snapshot snapshot, out string error)
        {
            if (snapshot == null) { error = "夜釣りの保存点がない"; return false; }
            return TryCommit(new Dictionary<int, int>(snapshot.Items), snapshot.Balance,
                new Dictionary<int, int>(snapshot.Levels), out error, CopyNets(snapshot.Nets));
        }

        /// <summary>既存セーブから所持品と残高を復元する</summary>
        /// <param name="save">共有するセーブサービス</param>
        /// <param name="economy">設置上限と魚IDの検証元</param>
        /// <example>Root Scopeから生成する</example>
        [Inject]
        public Inventory(SaveService save, EconomyAssets economy = null)
        {
            _save = save;
            _economy = economy;
            var data = save.LoadSaveData();
            _loadFailed = data == null && save.Exists;
            var restoredLevels = new Dictionary<int, int>();
            if (data?.upgradeLevels != null)
            {
                foreach (var upgrade in data.upgradeLevels)
                {
                    if (upgrade == null || upgrade.upgradeId <= 0 || upgrade.level <= 0
                        || upgrade.level > Upgrades.UpgradeDefinition.MaximumLevel || restoredLevels.ContainsKey(upgrade.upgradeId))
                    { _loadFailed = true; return; }
                    restoredLevels.Add(upgrade.upgradeId, upgrade.level);
                }
            }

            // 網の検証も終わるまで所持品と残高を公開しない
            if (data?.autoNets != null && !ValidNets(data.autoNets, economy))
            { _loadFailed = true; return; }

            if (data?.hasEconomy != true)
            {
                if (restoredLevels.Count > 0 || data?.autoNets?.nets.Count > 0) _loadFailed = true;
                return;
            }

            // 不正な保存値は取引で上書きせず、読み込み失敗として扱う
            if (data.balance < 0 || data.ownedItems == null) { _loadFailed = true; return; }
            var restored = new Dictionary<int, int>();
            foreach (var item in data.ownedItems)
            {
                if (item == null || item.itemId <= 0 || item.itemId == AutoNetSettings.NetId
                    || item.count <= 0 || restored.ContainsKey(item.itemId))
                { _loadFailed = true; return; }
                restored.Add(item.itemId, item.count);
            }
            RestoreLegacyFishLamp(restored, restoredLevels);
            Nets = data.autoNets ?? new AutoNetState();
            _items = restored;
            _upgradeLevels = restoredLevels;
            Balance = data.balance;
        }

        /// <summary>旧セーブの集魚灯解放を、所持品の集魚灯1個に置き換える</summary>
        /// <param name="items">復元する所持数</param>
        /// <param name="levels">復元する強化段階</param>
        private static void RestoreLegacyFishLamp(Dictionary<int, int> items, Dictionary<int, int> levels)
        {
            if (!levels.Remove(FishLampService.LegacyUpgradeId)) return;
            items.TryGetValue(FishLampService.ItemId, out int quantity);
            if (quantity < int.MaxValue) items[FishLampService.ItemId] = quantity + 1;
        }

        /// <summary>全網の段階・時刻・魚の種類と数量を検証する</summary>
        /// <param name="state">復元候補</param><param name="economy">正規の設定とカタログ</param>
        /// <returns>全網を復元できればtrue</returns><example>所持品の読み込み時に使用する</example>
        private static bool ValidNets(AutoNetState state, EconomyAssets economy)
        {
            // 旧セーブや網の購入前はカタログがなくても復元できる
            if (state.nets == null || state.level < 0 || state.level > AutoNetSettings.MaxLevel) return false;
            if (state.nets.Count == 0) return state.level == 0;
            if (economy == null || economy.AutoNetSettings == null || state.nets.Count > economy.AutoNetSettings.MaxNets) return false;

            // 名前や配列順の変更に依存せず魚IDで検証する
            foreach (var net in state.nets)
            {
                if (net == null || !(net.origin >= 0 && net.lastProcessed >= net.origin)
                    || double.IsInfinity(net.lastProcessed) || net.fish == null) return false;
                var ids = new HashSet<int>();
                long total = 0;
                foreach (var fish in net.fish)
                {
                    if (fish == null || fish.itemId <= 0 || fish.count <= 0 || !ids.Add(fish.itemId)
                        || !(economy.Items.FindById(fish.itemId) is FishDefinition)) return false;
                    total += fish.count;
                }
                if (total > int.MaxValue) return false;
            }
            return true;
        }

        /// <summary>網の更新と素材や釣果の増減を同じ保存にまとめる</summary>
        /// <param name="state">確定予定の全網</param><param name="changes">所持数の差分</param>
        /// <param name="payment">支払う貝</param><param name="error">失敗理由</param>
        /// <param name="weeklyRules">回収によって更新された掟の進行、変更なしならnull</param>
        /// <returns>保存成功時だけtrue</returns><example>回収時は空の網と釣果をまとめて渡す</example>
        internal bool TryCommitNets(AutoNetState state, Dictionary<int, int> changes, long payment, out string error,
            WeeklyRuleSaveData weeklyRules = null)
        {
            var next = _items;
            if (changes != null)
            {
                // 差分の途中で不足しても元の所持品を維持する
                next = new Dictionary<int, int>(_items);
                foreach (var pair in changes)
                    if (!Apply(next, pair.Key, pair.Value))
                    { error = "素材が不足しているか、所持数が上限を超えている"; return false; }
            }
            return TryCommit(next, Balance - payment, _upgradeLevels, out error, state, weeklyRules, SaveNetProgress);
        }

        /// <summary>指定したアイテムの所持数を返す</summary>
        /// <param name="itemId">アイテムID</param>
        /// <returns>未所持なら0</returns>
        /// <example>GetCount(1001)</example>
        public int GetCount(int itemId) => _items.TryGetValue(itemId, out var count) ? count : 0;

        /// <summary>アイテム所持数と分離した強化段階を返す</summary>
        /// <param name="upgradeId">強化の保存ID</param><returns>未購入なら0</returns>
        /// <example>GetUpgradeLevel(1)で移動速度の段階を調べる</example>
        public int GetUpgradeLevel(int upgradeId) => _upgradeLevels.TryGetValue(upgradeId, out int level) ? level : 0;

        /// <summary>次の強化段階と支払いを同時に確定する</summary>
        /// <param name="upgradeId">強化ID</param><param name="expectedLevel">確認済みの現在段階</param>
        /// <param name="price">次の段階の価格</param><param name="error">失敗理由</param>
        /// <returns>保存成功時のみtrue</returns><example>UpgradeServiceから呼び出す</example>
        internal bool TryPurchaseUpgrade(int upgradeId, int expectedLevel, int price, out string error)
        {
            error = "強化段階が変わったか、上限に達している";
            if (upgradeId <= 0 || expectedLevel < 0 || expectedLevel >= Upgrades.UpgradeDefinition.MaximumLevel
                || GetUpgradeLevel(upgradeId) != expectedLevel || price <= 0) return false;
            var nextLevels = new Dictionary<int, int>(_upgradeLevels) { [upgradeId] = expectedLevel + 1 };
            return TryCommit(_items, (long)Balance - price, nextLevels, out error);
        }

        /// <summary>正の数量を所持しているか調べる</summary>
        /// <param name="itemId">アイテムID</param><param name="amount">必要数</param>
        /// <returns>必要数を満たすならtrue</returns>
        /// <example>Has(1001, 2)</example>
        public bool Has(int itemId, int amount = 1) => amount > 0 && GetCount(itemId) >= amount;

        /// <summary>所持品を追加して保存し、失敗時は例外で呼び出し元へ通知する</summary>
        /// <param name="itemId">アイテムID</param><param name="amount">追加する正の数量</param>
        /// <example>釣果の確定時にAdd(1001)を呼ぶ</example>
        public void Add(int itemId, int amount = 1)
        {
            if (amount <= 0 || !TryChange(itemId, amount, 0, 0, 0, out var error))
                throw new InvalidOperationException("所持品を追加できない");
        }

        /// <summary>複数の釣果を一度の保存で追加する</summary>
        /// <param name="items">魚IDと追加匹数</param>
        /// <returns>全件を保存できた場合true</returns>
        /// <example>TryAddCatch(new Dictionary&lt;int, int&gt; { [1001] = 3 })</example>
        public bool TryAddCatch(IReadOnlyDictionary<int, int> items)
        {
            if (_loadFailed || items == null || items.Count == 0) return false;
            var next = new Dictionary<int, int>(_items);
            foreach (var pair in items)
                if (pair.Value <= 0 || !Apply(next, pair.Key, pair.Value)) return false;
            return TryCommit(next, Balance, _upgradeLevels, out _);
        }

        /// <summary>釣果の魚・貝と進行を一つの保存にまとめ、失敗時は所持品と残高を戻す</summary>
        /// <param name="items">追加する魚と匹数</param>
        /// <param name="commitProgress">仮反映した所持品を含めて進行を保存する処理</param>
        /// <param name="money">魚の代わりに釣り上げた貝の合計額</param>
        /// <returns>進行を含めて保存できた場合true</returns>
        /// <example>貝だけの釣果では空の辞書と獲得額を渡す</example>
        internal bool TryAddCatch(IReadOnlyDictionary<int, int> items, Func<bool> commitProgress, int money = 0)
        {
            if (_loadFailed || items == null || commitProgress == null || money < 0 || money > int.MaxValue - Balance
                || (items.Count == 0 && money == 0)) return false;
            var next = new Dictionary<int, int>(_items);
            foreach (var pair in items)
                if (pair.Value <= 0 || !Apply(next, pair.Key, pair.Value)) return false;

            return CommitWithProgress(next, commitProgress, money);
        }

        /// <summary>保留中の当日分の釣果だけを没収し、永続化は同フレームの掟の進行保存に委ねる</summary>
        /// <param name="counts">保留した魚IDごとの匹数</param>
        /// <param name="error">取り消した理由</param>
        /// <returns>全件を検証してメモリ上の所持品に反映できた場合true</returns>
        /// <example>発見されずに朝を迎えた場合に呼ぶ</example>
        internal bool TryForfeit(IReadOnlyDictionary<int, int> counts, out string error)
        {
            error = "没収する釣果と所持数が一致しない";
            if (_loadFailed || counts == null) return false;
            var next = new Dictionary<int, int>(_items);
            foreach (var pair in counts)
            {
                if (_economy != null && !(_economy.Items.FindById(pair.Key) is FishDefinition)) return false;
                if (pair.Value <= 0 || !Apply(next, pair.Key, -(long)pair.Value)) return false;
            }

            _items = next;
            error = null;
            return true;
        }

        /// <summary>所持品1個の消費と進行を一緒に保存する</summary>
        /// <param name="itemId">消費するアイテムのID</param>
        /// <param name="commitProgress">仮反映した所持品を保存する処理</param>
        /// <returns>消費を含めて保存できた場合true</returns>
        /// <example>アジの好物の消費と効果を保存するときに呼ぶ</example>
        internal bool TryConsumeWithProgress(int itemId, Func<bool> commitProgress)
        {
            if (_loadFailed || commitProgress == null) return false;
            var next = new Dictionary<int, int>(_items);
            return Apply(next, itemId, -1) && CommitWithProgress(next, commitProgress);
        }

        /// <summary>所持品を仮反映して進行を保存し、失敗時は元に戻す</summary>
        /// <param name="next">保存する所持品</param><param name="commitProgress">進行保存</param>
        /// <param name="money">釣果として仮反映する検証済みの貝の額</param>
        /// <returns>進行の保存結果</returns>
        /// <example>釣果や消耗品と進行を同時に保存するときに呼ぶ</example>
        private bool CommitWithProgress(Dictionary<int, int> next, Func<bool> commitProgress, int money = 0)
        {
            var previous = _items;
            int previousBalance = Balance;
            _items = next;
            Balance += money;
            bool committed = false;
            try { return committed = commitProgress(); }
            finally
            {
                if (!committed)
                {
                    _items = previous;
                    Balance = previousBalance;
                }
            }
        }

        /// <summary>所持品を減らして保存する</summary>
        /// <param name="itemId">アイテムID</param><param name="amount">消費する正の数量</param>
        /// <returns>保存まで成功した場合はtrue</returns>
        /// <example>Remove(1001, 2)</example>
        public bool Remove(int itemId, int amount = 1) => amount > 0 && TryChange(itemId, -amount, 0, 0, 0, out _);

        /// <summary>取引全体を検証し、保存成功後にメモリへ一括反映する</summary>
        /// <param name="firstId">増減対象ID、0なら変更なし</param><param name="firstDelta">増減量</param>
        /// <param name="secondId">もう一つの対象ID</param><param name="secondDelta">もう一つの増減量</param>
        /// <param name="moneyDelta">残高の増減量</param><param name="error">失敗理由</param>
        /// <returns>取引が確定した場合はtrue</returns>
        /// <example>売却はTryChange(1001, -1, 0, 0, 100, out error)</example>
        internal bool TryChange(int firstId, long firstDelta, int secondId, long secondDelta, long moneyDelta, out string error)
        {
            error = "保存データを読み込めない";
            if (_loadFailed) return false;
            var next = new Dictionary<int, int>(_items);
            if (!Apply(next, firstId, firstDelta) || !Apply(next, secondId, secondDelta))
            { error = "所持数が不足しているか、数量が上限を超えている"; return false; }
            long balance = Balance + moneyDelta;
            return TryCommit(next, balance, _upgradeLevels, out error);
        }

        /// <summary>複数の商品と売上を一度の保存で確定する</summary>
        /// <param name="itemCounts">商品IDと売却数</param><param name="revenue">受取額</param><param name="error">失敗理由</param>
        /// <returns>全件を保存できた場合true</returns><example>一括売却の確定時に呼ぶ</example>
        /// <param name="saveProgress">売却後の残高と進行を保存する処理、経済単体では省略</param>
        internal bool TrySellBatch(IReadOnlyDictionary<int, int> itemCounts, long revenue, out string error,
            Func<bool> saveProgress = null)
        {
            error = "売却対象が不正";
            if (_loadFailed || itemCounts == null || itemCounts.Count == 0 || revenue <= 0
                || revenue > int.MaxValue - (long)Balance) return false;

            // 作業用コピーだけを変更し、保存成功時に公開する
            var next = new Dictionary<int, int>(_items);
            foreach (var pair in itemCounts)
                if (pair.Value <= 0 || !Apply(next, pair.Key, -(long)pair.Value)) return false;

            if (saveProgress == null) return TryCommit(next, Balance + revenue, _upgradeLevels, out error);

            bool saved = CommitWithProgress(next, saveProgress, (int)revenue);
            error = saved ? null : "保存に失敗したため売却を中止した";
            return saved;
        }

        /// <summary>所持品・残高・強化段階を保存し、成功後にだけ公開する</summary>
        /// <param name="next">確定予定の所持数</param><param name="balance">確定予定の残高</param>
        /// <param name="levels">確定予定の強化段階</param><param name="error">失敗理由</param>
        /// <returns>保存できた場合true</returns><example>購入と調合の共通確定処理に使う</example>
        /// <param name="nets">変更後の網、未指定なら現在の状態を保持する</param>
        /// <param name="weeklyRules">獲得した魚と同時に保存する掟の進行</param>
        /// <param name="saveProgress">網の通常更新で進行も同時に保存する処理</param>
        private bool TryCommit(Dictionary<int, int> next, long balance, Dictionary<int, int> levels, out string error,
            AutoNetState nets = null, WeeklyRuleSaveData weeklyRules = null, Func<EconomySnapshotData, bool> saveProgress = null)
        {
            error = "保存データを読み込めない";
            if (_loadFailed) return false;
            if (balance < 0 || balance > int.MaxValue)
            { error = "残高が不足しているか、金額が上限を超えている"; return false; }

            // 保存に失敗しても現在の所持品と残高は維持する
            if (saveProgress != null)
            {
                // ゲーム進行と一緒に書き込んでから所持品へ反映する
                if (!saveProgress(CaptureEconomy(next, levels, (int)balance, nets)))
                {
                    error = "網とゲーム進行を保存できない";
                    return false;
                }
            }
            else if (_save != null)
            {
                var data = _save.LoadSaveData();
                if (data == null && _save.Exists) return false;
                data ??= new GameData { useDefaultAudioSettings = true };
                data.autoNets = nets ?? Nets;
                data.hasEconomy = true;
                data.balance = (int)balance;
                data.ownedItems = new List<OwnedItemData>();
                foreach (var pair in next) data.ownedItems.Add(new OwnedItemData { itemId = pair.Key, count = pair.Value });
                data.upgradeLevels = new List<UpgradeLevelData>();
                foreach (var pair in levels) data.upgradeLevels.Add(new UpgradeLevelData { upgradeId = pair.Key, level = pair.Value });
                if (data.hasGameplay && data.gameplay != null)
                {
                    data.gameplay.economy = CaptureEconomy(next, levels, (int)balance, data.autoNets);
                    if (weeklyRules != null) data.gameplay.weeklyRules = weeklyRules;
                }
                if (!_save.WriteSaveData(data)) { error = "保存に失敗したため取引を中止した"; return false; }
            }
            Nets = nets ?? Nets;
            _items = next;
            _upgradeLevels = levels;
            Balance = (int)balance;
            error = null;
            return true;
        }

        /// <summary>経済状態を進行セーブの形式へ写す</summary>
        /// <param name="items">所持品</param><param name="levels">強化段階</param>
        /// <param name="balance">所持金</param><param name="nets">同じ時点の網</param>
        /// <returns>進行保存用の経済状態</returns>
        /// <example>週初めの保存や取引を確定するときに使う</example>
        private static EconomySnapshotData CaptureEconomy(Dictionary<int, int> items, Dictionary<int, int> levels,
            int balance, AutoNetState nets)
        {
            var economy = new EconomySnapshotData { balance = balance, hasAutoNets = true, autoNets = nets };
            foreach (var pair in items)
                economy.ownedItems.Add(new OwnedItemData { itemId = pair.Key, count = pair.Value });
            foreach (var pair in levels)
                economy.upgradeLevels.Add(new UpgradeLevelData { upgradeId = pair.Key, level = pair.Value });
            return economy;
        }

        /// <summary>保存点の網と釣果を現在の状態から分離する</summary>
        /// <param name="state">複製元の網</param>
        /// <returns>独立した網と釣果のコピー</returns>
        /// <example>保存点を作るときに現在の網を渡す</example>
        private static AutoNetState CopyNets(AutoNetState state) => JsonUtility.FromJson<AutoNetState>(JsonUtility.ToJson(state));

        /// <summary>作業用コピーへ数量変更を適用する</summary>
        /// <param name="items">作業用所持品</param><param name="id">対象ID</param><param name="delta">増減量</param>
        /// <returns>有効な範囲ならtrue</returns>
        /// <example>確定前の検証に使用する</example>
        private static bool Apply(Dictionary<int, int> items, int id, long delta)
        {
            if (delta == 0) return true;
            if (id <= 0 || id == AutoNetSettings.NetId) return false;
            long count = (items.TryGetValue(id, out var current) ? current : 0) + delta;
            if (count < 0 || count > int.MaxValue) return false;
            if (count == 0) items.Remove(id);
            else items[id] = (int)count;
            return true;
        }
    }
}
