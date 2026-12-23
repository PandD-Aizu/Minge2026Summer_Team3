using _Project.Scripts.Data.Item;
using TMPro;
using UnityEngine;
using Upgrades;

namespace _Project.Scripts.Data
{
    /// <summary>交換・強化の正規データと交換所の表示素材を同じバンドルから取得する</summary>
    public sealed class EconomyAssets : ScriptableObject
    {
        public const string Address = "EconomyAssets";

        [SerializeField] private ItemCatalog _items;
        [SerializeField] private ExchangeRecipeDefinition[] _recipes;
        [SerializeField] private UpgradeDefinition[] _upgrades;
        [SerializeField] private TMP_FontAsset _font;
        [SerializeField] private Sprite _shell;
        [SerializeField] private Sprite _cooler;
        [SerializeField] private GameObject _fishLampPrefab;
        [SerializeField] private GameObject _fishLampCountTag;
        public GameObject FishLampCountTag => _fishLampCountTag;
        [SerializeField] private GameObject _seabirdPrefab;
        [SerializeField, Min(0.1f), Tooltip("海鳥が出発して岸へ戻るまでの実時間（秒）")]
        private float _seabirdFlightDuration = 15f;
        [SerializeField] private GameObject _fishScoopModel;
        [SerializeField] private Sprite _fishScoopIcon;
        public Sprite FishScoopIcon => _fishScoopIcon;
        public GameObject SeabirdPrefab => _seabirdPrefab;
        public float SeabirdFlightDuration => Mathf.Max(0.1f, _seabirdFlightDuration);
        public GameObject FishScoopModel => _fishScoopModel;

        [SerializeField] private AutoNets.AutoNetSettings _autoNetSettings;
        public AutoNets.AutoNetSettings AutoNetSettings => _autoNetSettings;

        public ItemCatalog Items => _items;
        public ExchangeRecipeDefinition[] Recipes => _recipes;
        public UpgradeDefinition[] Upgrades => _upgrades;
        public TMP_FontAsset Font => _font;
        public Sprite Shell => _shell;
        public Sprite Cooler => _cooler;
        public GameObject FishLampPrefab => _fishLampPrefab;
    }
}
