using System;
using DodgeLogic;
using UnityEngine;

namespace Upgrades
{
    public enum UpgradeEffect { MoveSpeed, FishingGain, MultiHook, SplitRod, ShadowFishing, FishLamp, Seabirds, FishScoop, FishVisibility, DodgeStep, LargeFishingGear }

    /// <summary>購入段階ごとの価格と、元の能力に加算する割合を定義する</summary>
    [CreateAssetMenu(fileName = "Upgrade", menuName = "Game/Data/Upgrade")]
    public sealed class UpgradeDefinition : ScriptableObject
    {
        public const int MaximumLevel = 20;

        [Serializable]
        public sealed class Stage
        {
            [SerializeField, Min(1)] private int _price;
            [SerializeField, Min(0f), Tooltip("0.05で元の能力の5%を追加する")]
            private float _effectAmount;
            public int Price => _price;
            public float EffectAmount => _effectAmount;
        }

        /// <summary>回避専用の移動時間と購入段階ごとの距離、待機時間</summary>
        [Serializable]
        public sealed class DodgeSettings
        {
            [Serializable]
            public sealed class Level
            {
                [SerializeField, Min(0.01f)] private float _distance = 2.5f;
                [SerializeField, Min(0.01f)] private float _cooldown = 6f;
                public float Distance => _distance;
                public float Cooldown => _cooldown;
            }

            [SerializeField, Min(0.01f), Tooltip("回避移動にかける秒数")]
            private float _duration = 0.25f;
            [SerializeField] private Level[] _levels = Array.Empty<Level>();
            public int Count => _levels?.Length ?? 0;

            /// <summary>購入回数に対応する回避設定を返す</summary>
            /// <param name="level">購入済み回数 1から開始</param>
            /// <returns>未設定なら無効な設定</returns>
            /// <example>GetParameters(1)は初回購入の設定</example>
            public DodgeStepParameters GetParameters(int level)
            {
                if (level < 1 || level > Count || _levels[level - 1] == null) return default;
                var stage = _levels[level - 1];
                return new DodgeStepParameters(stage.Distance, _duration, stage.Cooldown);
            }
        }

        [SerializeField, Min(1)] private int _id;
        [SerializeField] private string _displayName;
        [SerializeField, TextArea] private string _description;
        [SerializeField] private UpgradeEffect _effect;
        [SerializeField] private Sprite _icon;
        [SerializeField, Range(1, MaximumLevel), Tooltip("購入できる最大回数")]
        private int _maxLevel = 5;
        [SerializeField] private Stage[] _stages = new Stage[5];
        [SerializeField] private DodgeSettings _dodgeStep = new DodgeSettings();

        public int Id => _id;
        public string DisplayName => _displayName;
        public string Description => _description;
        public UpgradeEffect Effect => _effect;
        public Sprite Icon => _icon;
        public int MaxLevel => _maxLevel;

        /// <summary>回避強化の購入段階に対応する設定を返す</summary>
        /// <param name="level">購入済み回数</param>
        /// <returns>回避以外や未購入なら無効な設定</returns>
        /// <example>購入後の移動開始時に呼ぶ</example>
        public DodgeStepParameters GetDodgeParameters(int level)
            => _effect == UpgradeEffect.DodgeStep && _dodgeStep != null ? _dodgeStep.GetParameters(level) : default;

        /// <summary>次に購入する段階を取得する</summary>
        /// <param name="currentLevel">購入済み回数</param>
        /// <returns>次の段階、上限または設定不足ならnull</returns>
        /// <example>GetNextStage(0)で1回目の価格を調べる</example>
        public Stage GetNextStage(int currentLevel) => currentLevel >= 0 && currentLevel < MaxLevel
            && _stages != null && currentLevel < _stages.Length ? _stages[currentLevel] : null;

        /// <summary>購入済み段階の追加割合を合計する</summary>
        /// <param name="level">購入済み回数</param>
        /// <returns>元の能力に対する累積追加割合</returns>
        /// <example>倍率は1 + GetTotalEffect(level)で求める</example>
        public float GetTotalEffect(int level)
        {
            float total = 0f;
            for (int i = 0; i < Mathf.Clamp(level, 0, MaxLevel); i++)
                total += GetNextStage(i)?.EffectAmount ?? 0f;
            return total;
        }

        /// <summary>全段階が有効な価格と有限の効果量を持つか確認する</summary>
        /// <returns>購入可能な定義ならtrue</returns>
        /// <example>購入前にIsValid()でSOの設定不足を拒否する</example>
        public bool IsValid()
        {
            if (_id <= 0 || string.IsNullOrWhiteSpace(_displayName) || !Enum.IsDefined(typeof(UpgradeEffect), _effect)
                || _maxLevel < 1 || _maxLevel > MaximumLevel || _stages == null || _stages.Length != MaxLevel) return false;
            if (_effect == UpgradeEffect.DodgeStep)
            {
                if (_dodgeStep == null || _dodgeStep.Count != MaxLevel) return false;
                for (int level = 1; level <= MaxLevel; level++)
                    if (!_dodgeStep.GetParameters(level).IsValid) return false;
            }
            double total = 0;
            foreach (var stage in _stages)
            {
                if (stage == null || stage.Price <= 0 || stage.EffectAmount < 0
                    || float.IsNaN(stage.EffectAmount) || float.IsInfinity(stage.EffectAmount)) return false;
                total += stage.EffectAmount;
            }
            return total <= float.MaxValue - 1d;
        }
    }
}
