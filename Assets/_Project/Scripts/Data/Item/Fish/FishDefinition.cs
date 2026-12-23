using _Project.Scripts.Data.Enum;
using _Project.Scripts.Data.Item;
using _Project.Scripts.MiniGame;
using MiniGame;

namespace _Project.Scripts.Data.Fish
{
    using UnityEngine;

    [CreateAssetMenu(
        fileName = "FishDefinition",
        menuName = "Game/Data/Item/Fish Definition")]
    public class FishDefinition : ItemDefinition
    {
        [SerializeField]
        private Sprite _fishImage;
        [SerializeField] private Color _iconTint = Color.white;
        public override Color IconTint => _iconTint;

        [Header("魚の分類")]
        [SerializeField, Tooltip("チェックすると異形魚として扱う 未チェックなら普通の魚")]
        private bool _isAbnormal;

        [SerializeField, Tooltip("専用の釣りでのみ獲得できる魚")]
        private bool _specialFishingOnly;

        /// <summary>専用の釣りでのみ獲得できる場合trueを返す</summary>
        public bool IsSpecialFishingOnly => _specialFishingOnly;

        [SerializeField, HideInInspector]
        private MiniGameSettings[] _miniGameSettings;

        [Header("ミニゲーム抽選 種類ごとに1行登録する")]
        [SerializeField] private MiniGameOption[] _miniGameOptions;
        public MiniGameOption[] MiniGameOptions => _miniGameOptions;

        [Header("表示用の難易度")]
        [SerializeField]
        private Difficulty _difficulty;

        [SerializeField]
        private FishingGimmickType _gimmickType;

        [Header("出現頻度と売値")]
        [SerializeField, Range(1, 100), Tooltip("小さいほど出にくく売値が高い 60以上が白、35以上が緑、15以上が青、5以上が紫、それ未満が赤")]
        private int _spawnWeight = 60;
        public int SpawnWeight => Mathf.Clamp(_spawnWeight, 1, 100);
        public int Rank => SpawnWeight switch
        {
            >= 60 => 1,
            >= 35 => 2,
            >= 15 => 3,
            >= 5 => 4,
            _ => 5
        };
        public int SellPrice => Rank switch
        {
            1 => 100,
            2 => 150,
            3 => 225,
            4 => 325,
            _ => 500
        };

        public override ItemType ItemType => ItemType.Fish;
        public override Sprite ItemImage => _fishImage;
        /// <summary>異形魚ならtrue、普通の魚ならfalseを返す</summary>
        public bool IsAbnormal => _isAbnormal;
        public MiniGameSettings[] MiniGameSettings => _miniGameSettings;
        public Difficulty Difficulty => _difficulty;
        public FishingGimmickType GimmickType => _gimmickType;

    }
}
