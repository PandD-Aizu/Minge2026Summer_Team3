using System;
using _Project.Scripts.Data;
using _Project.Scripts.Data.Fish;
using _Project.Scripts.Data.Item;
using _Project.Scripts.Data.Material;
using InventoryData;

namespace ExchangePoint
{
    /// <summary>UIに依存せず売却、購入、直接交換を確定する</summary>
    public sealed class ExchangePointService
    {
        private readonly Inventory _inventory;
        private readonly ItemCatalog _catalog;
        private readonly WeeklyRuleService _rules;
        public AutoNets.AutoNetService Nets { get; }
        public bool GrassShopActive => _rules?.ActiveItem(WeeklyRuleEffect.GrassShop) != null;
        public Inventory Inventory => _inventory;
        public ItemCatalog Catalog => _catalog;
        /// <summary>魚の売却が保存まで成功したとき、その売上金額を一度だけ通知する</summary>
        public event Action<int> MoneyEarned;
        /// <summary>共有所持品と商品定義を受け取り、自動網の設置と掟の判定を取引につなぐ</summary>
        /// <param name="inventory">所持品</param><param name="catalog">商品定義</param>
        /// <param name="nets">自動網の設置先</param>
        /// <param name="rules">売買制限と魚の売却記録を管理する掟サービス</param>
        /// <example>Root Scopeから生成する</example>
        public ExchangePointService(Inventory inventory, ItemCatalog catalog,
            AutoNets.AutoNetService nets = null, WeeklyRuleService rules = null)
        {
            _inventory = inventory;
            _catalog = catalog;
            Nets = nets;
            _rules = rules;
        }

        /// <summary>指定した魚を売却する</summary>
        /// <param name="fish">正規の魚データ</param><param name="quantity">売却数</param><param name="error">失敗理由</param>
        /// <returns>保存まで成功した場合true</returns><example>TrySell(fish, 2, out error)</example>
        public bool TrySell(FishDefinition fish, int quantity, out string error)
        {
            error = "売却対象または数量が不正";
            if (fish == null || _catalog.FindById(fish.ItemId) != fish || quantity <= 0 || fish.SellPrice <= 0)
                return false;
            if (_rules?.ActiveItem(WeeklyRuleEffect.BlockSale) == fish.ItemId)
            {
                error = "今日この魚は売れない";
                return false;
            }

            // 保存失敗・所持数不足・残高上限の場合には売上を通知しない
            long revenue = (long)fish.SellPrice * quantity;
            if (!_inventory.TryChange(fish.ItemId, -(long)quantity, 0, 0, revenue, out error)) return false;

            MoneyEarned?.Invoke((int)revenue);
            _rules?.RecordFishSold(fish.ItemId);
            return true;
        }

        /// <summary>売却価格を持つ素材を集荷所で売る</summary>
        /// <param name="item">カタログに登録された素材</param><param name="quantity">売却個数</param>
        /// <param name="error">失敗理由</param><returns>保存できた場合true</returns>
        /// <example>空き缶を売るときに呼ぶ</example>
        public bool TrySell(MaterialDefinition item, int quantity, out string error)
        {
            error = "売却対象または数量が不正";
            if (item == null || _catalog.FindById(item.ItemId) != item || quantity <= 0 || item.SellPrice <= 0)
                return false;

            long revenue = (long)item.SellPrice * quantity;
            if (!_inventory.TryChange(item.ItemId, -(long)quantity, 0, 0, revenue, out error)) return false;
            MoneyEarned?.Invoke((int)revenue);
            return true;
        }

        /// <summary>魚以外の商品を残高で購入する</summary>
        /// <param name="item">商品データ</param><param name="quantity">購入数</param><param name="error">失敗理由</param>
        /// <returns>保存まで成功した場合true</returns><example>TryBuy(item, 1, out error)</example>
        public bool TryBuy(ItemDefinition item, int quantity, out string error)
        {
            error = "購入対象または数量が不正";
            if (GrassShopActive && (item == null || item.ItemId != WeeklyRuleService.GrassItemId))
            {
                error = "今日は草だけを購入できる";
                return false;
            }

            if (item == null || item is FishDefinition || _catalog.FindById(item.ItemId) != item
                || quantity <= 0 || item.PurchasePrice <= 0) return false;

            if (item.ItemId == ConsumableEffects.EnemyCompassId && (quantity != 1 || _inventory.GetCount(item.ItemId) > 0))
            {
                error = "コンパスは1個まで購入できる";
                return false;
            }

            // 自動網は購入時に設置し、所持品には加えない
            if (item.ItemId == AutoNets.AutoNetSettings.NetId) return Nets != null && Nets.TryBuyNet(quantity, out error);
            return _inventory.TryChange(item.ItemId, quantity, 0, 0, -(long)item.PurchasePrice * quantity, out error);
        }

        /// <summary>魚をレシピの報酬へ直接交換する</summary>
        /// <param name="recipe">交換レシピ</param><param name="quantity">交換回数</param><param name="error">失敗理由</param>
        /// <returns>保存まで成功した場合true</returns><example>TryExchange(recipe, 1, out error)</example>
        public bool TryExchange(ExchangeRecipeDefinition recipe, int quantity, out string error)
        {
            error = "交換レシピまたは数量が不正";
            if (recipe == null || quantity <= 0 || recipe.CostFish == null || recipe.RewardItem == null
                || recipe.CostAmount <= 0 || recipe.RewardAmount <= 0
                || _catalog.FindById(recipe.CostFish.ItemId) != recipe.CostFish
                || _catalog.FindById(recipe.RewardItem.ItemId) != recipe.RewardItem) return false;
            return _inventory.TryChange(recipe.CostFish.ItemId, -(long)recipe.CostAmount * quantity,
                recipe.RewardItem.ItemId, (long)recipe.RewardAmount * quantity, 0, out error);
        }
    }
}
