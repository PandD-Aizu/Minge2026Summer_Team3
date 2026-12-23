using System;
using System.Collections.Generic;
using DodgeLogic;
using InventoryData;
using UnityEngine;
using VContainer;

namespace Upgrades
{
    /// <summary>共有の購入段階から能力倍率を求め、強化購入を確定する</summary>
    public sealed class UpgradeService
    {
        public const int LargeFishingGearItemId = 4005;
        private readonly Inventory _inventory;
        private readonly WeeklyRuleService _rules;
        private readonly IReadOnlyList<UpgradeDefinition> _definitions;
        public IReadOnlyList<UpgradeDefinition> Definitions => _definitions;
        public float MoveSpeedMultiplier => GetMultiplier(UpgradeEffect.MoveSpeed);
        public float FishingGainMultiplier => GetMultiplier(UpgradeEffect.FishingGain);
        public int MultiHookLevel => GetEffectLevel(UpgradeEffect.MultiHook);
        public int SplitRodLevel => GetEffectLevel(UpgradeEffect.SplitRod);
        public int SeabirdLevel => GetEffectLevel(UpgradeEffect.Seabirds);
        /// <summary>発見済み魚の表示を解放しているか返す</summary>
        public bool FishVisibilityEnabled => GetEffectLevel(UpgradeEffect.FishVisibility) > 0;
        public bool FishScoopEnabled => GetEffectLevel(UpgradeEffect.FishScoop) > 0;
        public bool DodgeStepEnabled => GetEffectLevel(UpgradeEffect.DodgeStep) > 0;
        public bool LargeFishingGearEnabled => _inventory.Has(LargeFishingGearItemId) || GetEffectLevel(UpgradeEffect.LargeFishingGear) > 0;
        /// <summary>現在の購入段階の回避設定を取得する</summary>
        /// <param name="parameters">開始時に固定する回避設定</param>
        /// <returns>購入済みで設定が有効ならtrue</returns>
        /// <example>Space入力を受けた時に呼ぶ</example>
        public bool TryGetDodgeParameters(out DodgeStepParameters parameters)
        {
            foreach (var definition in _definitions)
            {
                if (definition.Effect != UpgradeEffect.DodgeStep) continue;
                parameters = definition.GetDodgeParameters(GetLevel(definition));
                return parameters.IsValid;
            }
            parameters = default;
            return false;
        }
        public bool ShadowFishingEnabled => GetEffectLevel(UpgradeEffect.ShadowFishing) > 0;
        public int ShadowFishingLevel => GetEffectLevel(UpgradeEffect.ShadowFishing);
        public float ShadowFishingWaitSeconds => GetShadowWaitSeconds(ShadowFishingLevel);
        public float ShadowFishingSuccessRate => GetShadowSuccessRate(ShadowFishingLevel);

        /// <summary>解放後の強化回数に応じた待機秒数を返す</summary>
        /// <param name="purchaseLevel">解放を含む購入回数</param>
        /// <returns>解放直後は30秒、最大強化で0秒</returns>
        /// <example>GetShadowWaitSeconds(2)は24秒</example>
        public static float GetShadowWaitSeconds(int purchaseLevel) =>
            Mathf.Max(0, 30 - 6 * Mathf.Clamp(purchaseLevel - 1, 0, 5));

        /// <summary>解放後の釣り成功確率を返す</summary>
        /// <param name="purchaseLevel">解放を含む購入回数</param>
        /// <returns>解放直後は0.5、最大強化で1</returns>
        /// <example>GetShadowSuccessRate(6)は1</example>
        public static float GetShadowSuccessRate(int purchaseLevel) =>
            purchaseLevel <= 0 ? 0f : 0.5f + 0.1f * Mathf.Clamp(purchaseLevel - 1, 0, 5);

        /// <summary>指定した強化の購入回数を返す 未登録なら0</summary>
        /// <param name="effect">対象の強化</param>
        /// <returns>購入済み段階</returns>
        /// <example>GetEffectLevel(UpgradeEffect.MultiHook)</example>
        public int GetEffectLevel(UpgradeEffect effect)
        {
            foreach (var definition in _definitions)
                if (definition.Effect == effect) return Mathf.Clamp(GetLevel(definition), 0, definition.MaxLevel);
            return 0;
        }

        /// <summary>Rootの共有所持状態とAddressables内の強化定義を接続する</summary>
        /// <param name="inventory">取引と同じ保存状態</param>
        /// <param name="rules">強化費用を補正する掟</param>
        /// <example>VContainerから生成する</example>
        /// <param name="assets">ロード済みの経済アセット</param>
        [Inject]
        public UpgradeService(Inventory inventory, _Project.Scripts.Data.EconomyAssets assets,
            WeeklyRuleService rules = null) : this(inventory, assets.Upgrades, rules) { }

        /// <summary>指定した定義で強化サービスを作る</summary>
        /// <param name="inventory">共有状態</param><param name="definitions">正規の強化定義</param>
        /// <param name="rules">未指定時は通常価格を使用する</param>
        /// <example>テストでは一時セーブのInventoryを渡す</example>
        public UpgradeService(Inventory inventory, UpgradeDefinition[] definitions, WeeklyRuleService rules = null)
        {
            _inventory = inventory;
            _rules = rules;
            var copy = (UpgradeDefinition[])definitions.Clone();
            Array.Sort(copy, (a, b) => (a != null ? a.Id : 0).CompareTo(b != null ? b.Id : 0));
            var ids = new HashSet<int>();
            var effects = new HashSet<UpgradeEffect>();
            foreach (var definition in copy)
                if (definition == null || !definition.IsValid() || !ids.Add(definition.Id) || !effects.Add(definition.Effect))
                    throw new InvalidOperationException("強化SOの設定不足、IDまたは効果種類の重複");
            _definitions = Array.AsReadOnly(copy);
        }

        /// <summary>強化の購入済み回数を返す</summary>
        /// <param name="definition">強化定義</param><returns>未購入なら0</returns>
        /// <example>一覧の段階表示に使用する</example>
        public int GetLevel(UpgradeDefinition definition) => _inventory.GetUpgradeLevel(definition.Id);

        /// <summary>強化一覧と購入確定で使う掟適用後の価格を返す</summary>
        /// <param name="baseCost">強化段階ごとの標準価格</param>
        /// <returns>今回支払う貝の数</returns>
        /// <example>UpgradeCost(stage.Price) で次の強化費用を確認する</example>
        public int UpgradeCost(int baseCost) => _rules?.UpgradeCost(baseCost) ?? baseCost;

        /// <summary>画面で確認した段階が変わっていない場合だけ次の1段階を購入する</summary>
        /// <param name="definition">正規の強化定義</param><param name="expectedLevel">表示時の購入済み回数</param>
        /// <param name="error">失敗理由</param><returns>支払いと保存に成功した場合true</returns>
        /// <example>TryBuy(definition, displayedLevel, out error)</example>
        public bool TryBuy(UpgradeDefinition definition, int expectedLevel, out string error)
        {
            error = "強化の設定が不正";
            if (definition == null || !definition.IsValid()) return false;
            bool registered = false;
            foreach (var candidate in _definitions) if (candidate == definition) registered = true;
            if (!registered) return false;
            error = "強化は上限に達している";
            var stage = definition.GetNextStage(expectedLevel);
            if (stage == null) return false;
            return _inventory.TryPurchaseUpgrade(definition.Id, expectedLevel, UpgradeCost(stage.Price), out error);
        }

        /// <summary>指定能力の基礎値に掛ける倍率を返す</summary>
        /// <param name="effect">対象能力</param><returns>未強化なら1</returns>
        /// <example>移動と釣りがそれぞれの倍率を参照する</example>
        private float GetMultiplier(UpgradeEffect effect)
        {
            foreach (var definition in _definitions)
                if (definition.Effect == effect) return 1f + definition.GetTotalEffect(GetLevel(definition));
            return 1f;
        }
    }
}
