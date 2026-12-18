using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using SaveSettings;
using VContainer;

namespace InventoryData
{
    /// <summary>所持品と残高を同一スナップショットで保存する</summary>
    public class Inventory
    {
        /// <summary>夜釣り開始時の所持数・所持金・強化段階を独立したコピーで保持する</summary>
        public sealed class Snapshot
        {
            internal readonly Dictionary<int, int> Items;
            internal readonly Dictionary<int, int> Levels;
            internal readonly int Balance;

            /// <summary>現在の辞書をコピーし、後の釣果や取引から保存点を分離する</summary>
            internal Snapshot(Dictionary<int, int> items, Dictionary<int, int> levels, int balance)
            {
                Items = new Dictionary<int, int>(items);
                Levels = new Dictionary<int, int>(levels);
                Balance = balance;
            }
        }

        private Dictionary<int, int> _items = new();
        // 強化はアイテム所持数と分離し、残高と同じスナップショットで保存する
        private Dictionary<int, int> _upgradeLevels = new();
        private readonly SaveService _save;
        private readonly bool _loadFailed;
        public IReadOnlyDictionary<int, int> Items => new ReadOnlyDictionary<int, int>(_items);
        public int Balance { get; private set; } = 100;
        public bool CanRestorePersistentData => !_loadFailed;

        /// <summary>保存先を持たない検証用の所持品を作る</summary>
        /// <example>new Inventory()でメモリ上だけの検証を行う</example>
        public Inventory() { }

        /// <summary>再挑戦で戻す所持品・所持金・強化の保存点を作る</summary>
        /// <returns>現在の状態をコピーした保存点</returns>
        /// <example>夜釣りへ出発する段階で一度だけ呼ぶ</example>
        public Snapshot CreateSnapshot() => new(_items, _upgradeLevels, Balance);

        /// <summary>所持品、残高、強化を週開始の保存形式へ写す</summary>
        /// <returns>独立したアイテム・強化リストを持つ保存データ</returns>
        /// <example>GameSaveCoordinatorが週の開始と毎朝に取得する</example>
        public EconomySnapshotData CapturePersistentData()
        {
            var data = new EconomySnapshotData { balance = Balance };
            foreach (var pair in _items)
                data.ownedItems.Add(new OwnedItemData { itemId = pair.Key, count = pair.Value });
            foreach (var pair in _upgradeLevels)
                data.upgradeLevels.Add(new UpgradeLevelData { upgradeId = pair.Key, level = pair.Value });
            return data;
        }

        /// <summary>保存された経済状態を検証して所持品へ反映する</summary>
        /// <param name="data">CapturePersistentDataで取得した値</param>
        /// <param name="error">無効な値があれば理由</param>
        /// <returns>反映できた場合はtrue</returns>
        /// <example>週初めの再挑戦で呼ぶ</example>
        public bool TryRestorePersistentData(EconomySnapshotData data, out string error)
        {
            error = "保存された所持品データが無効";
            if (_loadFailed || !IsValidPersistentData(data)) return false;

            var items = new Dictionary<int, int>();
            foreach (var item in data.ownedItems)
                items.Add(item.itemId, item.count);
            var levels = new Dictionary<int, int>();
            foreach (var upgrade in data.upgradeLevels)
                levels.Add(upgrade.upgradeId, upgrade.level);

            _items = items;
            _upgradeLevels = levels;
            Balance = data.balance;
            error = null;
            return true;
        }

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
                if (item == null || item.itemId <= 0 || item.count <= 0 || !itemIds.Add(item.itemId))
                    return false;

            var upgradeIds = new HashSet<int>();
            foreach (var upgrade in data.upgradeLevels)
                if (upgrade == null || upgrade.upgradeId <= 0 || upgrade.level <= 0
                    || upgrade.level > Upgrades.UpgradeDefinition.MaximumLevel
                    || !upgradeIds.Add(upgrade.upgradeId))
                    return false;

            return true;
        }

        /// <summary>新規開始用に所持品、残高、強化を初期値へ戻す</summary>
        /// <returns>既存セーブを安全に扱える場合はtrue</returns>
        /// <example>GameSaveCoordinatorがタイトルの新規開始前に呼ぶ</example>
        public bool ResetForNewGame()
        {
            if (_loadFailed) return false;
            _items = new Dictionary<int, int>();
            _upgradeLevels = new Dictionary<int, int>();
            Balance = 100;
            return true;
        }

        /// <summary>保存成功を確認してから保存点の所持品・所持金・強化へ戻す</summary>
        /// <param name="snapshot">同じセッションで取得した保存点</param>
        /// <param name="error">復元に失敗した理由</param>
        /// <returns>ファイルとメモリの両方へ復元できた場合はtrue</returns>
        /// <example>再挑戦時にTryRestoreSnapshot(checkpoint, out error)を呼ぶ</example>
        public bool TryRestoreSnapshot(Snapshot snapshot, out string error)
        {
            if (snapshot == null) { error = "夜釣りの保存点がない"; return false; }
            return TryCommit(new Dictionary<int, int>(snapshot.Items), snapshot.Balance,
                new Dictionary<int, int>(snapshot.Levels), out error);
        }

        /// <summary>既存セーブから所持品と残高を復元する</summary>
        /// <param name="save">共有するセーブサービス</param>
        /// <example>Root Scopeから生成する</example>
        [Inject]
        public Inventory(SaveService save)
        {
            _save = save;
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
            if (data?.hasEconomy != true)
            {
                if (restoredLevels.Count > 0) _loadFailed = true;
                return;
            }

            // 不正な保存値は取引で上書きせず、読み込み失敗として扱う
            if (data.balance < 0 || data.ownedItems == null) { _loadFailed = true; return; }
            var restored = new Dictionary<int, int>();
            foreach (var item in data.ownedItems)
            {
                if (item == null || item.itemId <= 0 || item.count <= 0 || restored.ContainsKey(item.itemId))
                { _loadFailed = true; return; }
                restored.Add(item.itemId, item.count);
            }
            _items = restored;
            _upgradeLevels = restoredLevels;
            Balance = data.balance;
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

        /// <summary>釣果と進行を一つの保存にまとめ、保存失敗時は所持品を戻す</summary>
        /// <param name="items">追加する魚と匹数</param>
        /// <param name="commitProgress">仮反映した所持品を含めて進行を保存する処理</param>
        /// <returns>進行を含めて保存できた場合true</returns>
        internal bool TryAddCatch(IReadOnlyDictionary<int, int> items, Func<bool> commitProgress)
        {
            if (_loadFailed || items == null || items.Count == 0 || commitProgress == null) return false;
            var next = new Dictionary<int, int>(_items);
            foreach (var pair in items)
                if (pair.Value <= 0 || !Apply(next, pair.Key, pair.Value)) return false;

            var previous = _items;
            _items = next;
            bool committed = false;
            try { return committed = commitProgress(); }
            finally { if (!committed) _items = previous; }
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

        /// <summary>所持品・残高・強化段階を保存し、成功後にだけ公開する</summary>
        /// <param name="next">確定予定の所持数</param><param name="balance">確定予定の残高</param>
        /// <param name="levels">確定予定の強化段階</param><param name="error">失敗理由</param>
        /// <returns>保存できた場合true</returns><example>購入と調合の共通確定処理に使う</example>
        private bool TryCommit(Dictionary<int, int> next, long balance, Dictionary<int, int> levels, out string error)
        {
            error = "保存データを読み込めない";
            if (_loadFailed) return false;
            if (balance < 0 || balance > int.MaxValue)
            { error = "残高が不足しているか、金額が上限を超えている"; return false; }

            // 保存に失敗しても現在の所持品と残高は維持する
            if (_save != null)
            {
                var data = _save.LoadSaveData();
                if (data == null && _save.Exists) return false;
                data ??= new GameData { useDefaultAudioSettings = true };
                data.hasEconomy = true;
                data.balance = (int)balance;
                data.ownedItems = new List<OwnedItemData>();
                foreach (var pair in next) data.ownedItems.Add(new OwnedItemData { itemId = pair.Key, count = pair.Value });
                data.upgradeLevels = new List<UpgradeLevelData>();
                foreach (var pair in levels) data.upgradeLevels.Add(new UpgradeLevelData { upgradeId = pair.Key, level = pair.Value });
                if (data.hasGameplay && data.gameplay != null)
                    CopyEconomyToGameplay(data.gameplay, next, (int)balance, levels);
                if (!_save.WriteSaveData(data)) { error = "保存に失敗したため取引を中止した"; return false; }
            }
            _items = next;
            _upgradeLevels = levels;
            Balance = (int)balance;
            error = null;
            return true;
        }

        /// <summary>既存の進行セーブにも取引後の経済状態を同じ書込みで反映する</summary>
        /// <param name="gameplay">ゲーム進行・ノルマ・経済の保存状態</param>
        /// <param name="items">更新後の所持品</param>
        /// <param name="balance">更新後の所持金</param>
        /// <param name="levels">更新後の強化段階</param>
        private static void CopyEconomyToGameplay(GameplaySaveData gameplay,
            Dictionary<int, int> items, int balance, Dictionary<int, int> levels)
        {
            var economy = new EconomySnapshotData { balance = balance };
            foreach (var pair in items)
                economy.ownedItems.Add(new OwnedItemData { itemId = pair.Key, count = pair.Value });
            foreach (var pair in levels)
                economy.upgradeLevels.Add(new UpgradeLevelData { upgradeId = pair.Key, level = pair.Value });
            gameplay.economy = economy;
        }

        /// <summary>作業用コピーへ数量変更を適用する</summary>
        /// <param name="items">作業用所持品</param><param name="id">対象ID</param><param name="delta">増減量</param>
        /// <returns>有効な範囲ならtrue</returns>
        /// <example>確定前の検証に使用する</example>
        private static bool Apply(Dictionary<int, int> items, int id, long delta)
        {
            if (delta == 0) return true;
            if (id <= 0) return false;
            long count = (items.TryGetValue(id, out var current) ? current : 0) + delta;
            if (count < 0 || count > int.MaxValue) return false;
            if (count == 0) items.Remove(id);
            else items[id] = (int)count;
            return true;
        }
    }
}
