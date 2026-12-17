using System;
using UnityEngine;

namespace AutoNets
{
    /// <summary>設置上限、売値への偏り、全網共通の強化を設定する</summary>
    public sealed class AutoNetSettings : ScriptableObject
    {
        public const int NetId = 5000, WoodId = 4100, StoneId = 4101, MaxLevel = 3;
        [SerializeField, Min(1)] private int _maxNets = 4;
        [SerializeField, Min(0)] private float _valueBiasPerProgress = 0.35f;
        [SerializeField] private Stage _level1 = new(3, 2, 1, 0);
        [SerializeField] private Stage _level2 = new(6, 4, 0, 1);
        [SerializeField] private Stage _level3 = new(10, 8, 1, 1);
        public int MaxNets => _maxNets;
        public float ValueBiasPerProgress => _valueBiasPerProgress;

        [Serializable]
        public sealed class Stage
        {
            [Min(0)] public int wood, stone, valueBonus, extraCatch;

            /// <summary>一段階分のコストと追加効果を設定する</summary>
            /// <param name="wood">木材数</param><param name="stone">石ころ数</param>
            /// <param name="value">追加価値</param><param name="extra">追加捕獲数</param>
            /// <example>new Stage(3, 2, 1, 0)</example>
            public Stage(int wood, int stone, int value, int extra)
            {
                this.wood = wood;
                this.stone = stone;
                valueBonus = value;
                extraCatch = extra;
            }
        }

        /// <summary>指定段階で新たに得る効果とコストを返す</summary>
        /// <param name="level">購入先の段階</param><returns>段階の設定、範囲外ならnull</returns>
        /// <example>GetStage(1)で初回の強化内容を取得する</example>
        public Stage GetStage(int level) => level switch { 1 => _level1, 2 => _level2, 3 => _level3, _ => null };
    }
}
