using System;
using System.Collections.Generic;
using _Project.Scripts.Fishing;
using _Project.Scripts.Data;
using _Project.Scripts.Data.Fish;
using _Project.Scripts.Data.Item;
using _Project.Scripts.Data.Material;
using AutoNets;
using Controller;
using ItemMenus;
using MiniGame;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Upgrades;

namespace ExchangePoint
{
    /// <summary>既存の商品一覧と詳細Prefabに取引データと操作を結び付ける</summary>
    public sealed class TradePanelBinding
    {
        private sealed class Offer
        {
            public ItemDefinition Item;
            public ExchangeRecipeDefinition Recipe;
            public UpgradeDefinition Upgrade;
            public bool NetUpgrade;
            public bool AllItems;
            public int Mode;
            public TMP_Text Label;
            public Image RankStripe;
        }
        private readonly Dictionary<Transform, Offer> _offers = new();
        private readonly ExchangePointService _service;
        private readonly UpgradeService _upgrades;
        private readonly TutorialController _tutorial;
        private readonly ItemMenuNavigation _navigation;
        private readonly TMP_Text _balance;
        private readonly TMP_FontAsset _font;
        private readonly EconomyAssets _assets;
        private Offer _selected;
        private TMP_Text _detail;
        private Button _confirm;
        private UnityEngine.UI.Button _decrease, _increase;
        private TMP_Text _controls;
        private int _displayedLevel;
        private TMP_Text _tradeTitle, _fishLabel, _receivedAmount, _givenAmount, _quantityLabel, _maximumLabel, _walletLabel;
        private TMP_Text _stationLabel;
        private Image _fishPicture, _receivedPicture;
        private TradeFlowArrow _receiveArrow, _giveArrow;
        private RectTransform _stationOrigin, _walletTarget;
        private ShellRewardEffect _rewardEffect;
        private int _quantity = 1;
        private int _lastFrame = -1;
        private float _nextInput;
        private bool _held;
        private string _result = "";
        private long _shownItemCount, _shownRevenue;

        /// <summary>既存一覧の枠を商品データから構築する</summary>
        /// <param name="root">ロード済み一覧</param><param name="navigation">既存カーソル</param>
        /// <param name="service">取引サービス</param><param name="tutorial">進行通知先</param><param name="open">詳細を開く操作</param>
        /// <param name="upgrades">強化の購入と能力状態</param>
        /// <param name="assets">共有する取引データと表示素材</param>
        /// <example>一覧ロード後に一度生成する</example>
        public TradePanelBinding(GameObject root, ItemMenuNavigation navigation, ExchangePointService service,
            TutorialController tutorial, Action open, UpgradeService upgrades, EconomyAssets assets)
        {
            _service = service;
            _upgrades = upgrades;
            _tutorial = tutorial;
            _navigation = navigation;
            _assets = assets;
            _font = assets.Font;
            navigation.ConfigureTradingTabs(_font);
            ApplyWhiteTheme(root);
            var canvas = root.GetComponentInChildren<Canvas>(true).transform;
            _balance = Text(canvas, "Balance", new Vector2(0.85f, 0.92f), new Vector2(0.98f, 0.98f));
            _balance.color = Color.black;
            var icon = new GameObject("Shell", typeof(RectTransform), typeof(Image));
            icon.transform.SetParent(canvas, false);
            var iconRect = (RectTransform)icon.transform;
            iconRect.anchorMin = new Vector2(0.80f, 0.92f); iconRect.anchorMax = new Vector2(0.85f, 0.98f);
            iconRect.offsetMin = iconRect.offsetMax = Vector2.zero;
            icon.GetComponent<Image>().sprite = _assets.Shell;
            icon.GetComponent<Image>().preserveAspect = true;
            icon.GetComponent<Image>().raycastTarget = false;

            // 既存のグリッド、スクロール領域を維持して中身だけを差し替える
            for (int mode = 0; mode < navigation.Pages.Length; mode++)
            {
                var content = navigation.Pages[mode].content;
                var grid = content.GetComponent<GridLayoutGroup>();
                grid.cellSize = new Vector2(240, 170);
                var fitter = content.GetComponent<ContentSizeFitter>() ?? content.gameObject.AddComponent<ContentSizeFitter>();
                fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
                foreach (Transform child in content) { child.gameObject.SetActive(false); UnityEngine.Object.Destroy(child.gameObject); }
                if (mode == 0)
                    AddOffer(content, new Offer { AllItems = true, Mode = 0 }, open);
                if (mode < 2)
                {
                    foreach (var item in service.Catalog.Items)
                        if (item != null && (mode == 0 ? item is FishDefinition || item is MaterialDefinition material && material.SellPrice > 0 : !(item is FishDefinition) && item.ItemId != InventoryData.ConsumableEffects.AjiBaitId && item.PurchasePrice > 0))
                            AddOffer(content, new Offer { Item = item, Mode = mode }, open);
                }
                else if (mode == 2)
                {
                    foreach (var recipe in _assets.Recipes)
                        if (recipe.CostFish != null && recipe.RewardItem != null)
                            AddOffer(content, new Offer { Item = recipe.RewardItem, Recipe = recipe, Mode = 2 }, open);
                }
                else if (mode == 3)
                {
                    foreach (var upgrade in _upgrades.Definitions)
                        AddOffer(content, new Offer { Upgrade = upgrade, Mode = 3 }, open);

                    // 素材で強化する網も同じタブの操作対象にする
                    var net = service.Catalog.FindById(AutoNetSettings.NetId);
                    if (net != null && service.Nets?.Settings != null)
                        AddOffer(content, new Offer { Item = net, NetUpgrade = true, Mode = 3 }, open);
                }
            }
            Refresh();
        }

        /// <summary>商品枠を作りクリックと詳細選択を接続する</summary>
        /// <param name="parent">一覧Content</param><param name="offer">表示商品</param><param name="open">詳細表示</param>
        /// <example>タブごとの一覧生成に使う</example>
        private void AddOffer(Transform parent, Offer offer, Action open)
        {
            var row = new GameObject("TradeItem", typeof(RectTransform), typeof(Image), typeof(Button));
            row.transform.SetParent(parent, false);
            row.GetComponent<Image>().color = Color.white;
            StyleButton(row.GetComponent<Button>());
            offer.Label = Text(row.transform, "Label", new Vector2(0, 0), new Vector2(1, 0.42f));
            offer.Label.fontSize = 20;
            offer.Label.enableAutoSizing = true;
            offer.Label.fontSizeMin = 12;
            offer.Label.fontSizeMax = 20;
            var picture = new GameObject("ItemImage", typeof(RectTransform), typeof(Image));
            picture.transform.SetParent(row.transform, false);
            var rect = (RectTransform)picture.transform;
            rect.anchorMin = new Vector2(0.15f, 0.45f); rect.anchorMax = new Vector2(0.85f, 0.98f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            picture.GetComponent<Image>().sprite = offer.AllItems ? _assets.Shell : offer.Upgrade != null ? offer.Upgrade.Icon : offer.Item.ItemImage;
            if (offer.Item != null) picture.GetComponent<Image>().color = offer.Item.IconTint;
            picture.GetComponent<Image>().enabled = picture.GetComponent<Image>().sprite != null;
            if (offer.Upgrade != null && offer.Upgrade.Icon == null)
            {
                offer.Label.rectTransform.anchorMax = Vector2.one;
            }
            picture.GetComponent<Image>().preserveAspect = true;
            picture.GetComponent<Image>().raycastTarget = false;
            if (offer.Item is FishDefinition || offer.Upgrade != null || offer.NetUpgrade)
            {
                var stripe = new GameObject("RankStripe", typeof(RectTransform), typeof(Image), typeof(Outline));
                var stripeRect = (RectTransform)stripe.transform;
                stripeRect.SetParent(row.transform, false);
                stripeRect.anchorMin = new Vector2(0f, 0.12f);
                stripeRect.anchorMax = new Vector2(0f, 0.88f);
                stripeRect.offsetMin = new Vector2(5f, 0f);
                stripeRect.offsetMax = new Vector2(12f, 0f);
                offer.RankStripe = stripe.GetComponent<Image>();
                offer.RankStripe.raycastTarget = false;
                stripe.GetComponent<Outline>().effectColor = new Color32(45, 45, 45, 255);
            }
            _offers.Add(row.transform, offer);
            row.GetComponent<Button>().onClick.AddListener(() => { Select(row.transform); open(); });
        }

        /// <summary>選択商品を保持し数量を初期化する</summary>
        /// <param name="row">選択枠</param><example>カーソル決定時に呼ぶ</example>
        public void Select(Transform row)
        {
            if (row == null || !_offers.TryGetValue(row, out _selected)) return;
            _quantity = 1; _result = ""; _held = false;
        }

        /// <summary>一覧の所持数と残高を再表示する</summary>
        /// <example>画面表示時と取引後に呼ぶ</example>
        public void Refresh()
        {
            var previousCursor = _navigation.SelectedItem;
            _balance.text = _service.Inventory.Balance.ToString("N0");
            bool saleVisibilityChanged = false;
            foreach (var pair in _offers)
            {
                var offer = pair.Value;
                if (offer.AllItems)
                {
                    offer.Label.text = "全ての売り物を売る";
                    continue;
                }
                if (offer.Upgrade != null)
                {
                    int level = _upgrades.GetLevel(offer.Upgrade);
                    var next = offer.Upgrade.GetNextStage(level);
                    string levelText = offer.Upgrade.Effect == UpgradeEffect.ShadowFishing
                        ? (level == 0 ? "未解放" : $"強化 {level - 1} / 5")
                        : offer.Upgrade.Effect == UpgradeEffect.FishLamp ? (level == 0 ? "未解放" : "解放済み")
                        : $"Lv {level} / {offer.Upgrade.MaxLevel}";
                    offer.Label.text = $"{offer.Upgrade.DisplayName}\n{levelText}\n"
                        + (next == null ? "強化上限" : $"次の強化 {_upgrades.UpgradeCost(next.Price):N0}");
                    offer.RankStripe.color = RankColor(ProgressRank(level, offer.Upgrade.MaxLevel));
                    continue;
                }

                // 自動網も購入タブでは草だけの日の表示制限を適用する
                if (offer.Mode == 1)
                {
                    bool purchaseVisible = _service.GrassShopActive
                        ? offer.Item.ItemId == WeeklyRuleService.GrassItemId
                        : offer.Item.ItemId != WeeklyRuleService.GrassItemId;
                    pair.Key.gameObject.SetActive(purchaseVisible);
                    if (!purchaseVisible) continue;
                }

                if (offer.Item.ItemId == AutoNetSettings.NetId && _service.Nets != null)
                {
                    offer.Label.text = offer.NetUpgrade ? $"自動網の強化\nLv {_service.Nets.Level} / {AutoNetSettings.MaxLevel}"
                        : $"自動網\n設置数 {_service.Nets.Count} / {_service.Nets.Settings.MaxNets}";
                    if (offer.NetUpgrade)
                        offer.RankStripe.color = RankColor(ProgressRank(_service.Nets.Level, AutoNetSettings.MaxLevel));
                    continue;
                }
                int count = _service.Inventory.GetCount(offer.Item.ItemId);
                offer.Label.text = offer.Item.ItemName + "\n所持 " + count;
                if (offer.Item is FishDefinition fish)
                {
                    offer.RankStripe.color = RankColor(fish.Rank);
                    if (offer.Mode == 0)
                    {
                        int price = _service.SalePrice(fish);
                        int held = count - _service.AvailableCount(fish);
                        offer.Label.text += price == 0 ? "\n売却不可" : $"\n売値 {price:N0}";
                        if (held > 0) offer.Label.text += $"　保留 {held}";
                    }
                }

                // 売却一覧は所持中の魚だけを表示し、再入手時には同じ枠を再表示する
                if (offer.Mode != 0) continue;
                bool visible = count > 0;
                if (pair.Key.gameObject.activeSelf == visible) continue;
                pair.Key.gameObject.SetActive(visible);
                saleVisibilityChanged = true;
            }

            // 売り切った枠をカーソルの候補から外し、全数売却時はタブへ戻す
            if (saleVisibilityChanged && _navigation.ActiveTab == 0) _navigation.SelectItem(previousCursor);
            UpdateDetail();
        }

        /// <summary>購入済み回数を強化の5色に割り当てる</summary>
        /// <param name="level">購入済み回数</param>
        /// <param name="maximum">購入できる最大回数</param>
        /// <returns>白の1から赤の5までのランク</returns>
        /// <example>20段階の強化はLv 1〜4で白、Lv 17〜20で赤になる</example>
        private static int ProgressRank(int level, int maximum)
            => level <= 0 || maximum <= 0 ? 1 : Mathf.Clamp(Mathf.CeilToInt(5f * level / maximum), 1, 5);

        /// <summary>魚と強化に共通のランク色を返す</summary>
        /// <param name="rank">白の1から赤の5までのランク</param>
        /// <returns>一覧の帯に使う色</returns>
        /// <example>RankColor(5)で赤を取得する</example>
        private static Color RankColor(int rank) => rank switch
        {
            2 => new Color32(68, 161, 82, 255),
            3 => new Color32(51, 112, 211, 255),
            4 => new Color32(147, 77, 193, 255),
            5 => new Color32(205, 58, 67, 255),
            _ => Color.white
        };

        /// <summary>売り切った商品の次に在庫がある商品枠を一覧順で探す</summary>
        /// <returns>売却できる別の商品がなければnull</returns>
        /// <example>売却成功後に現在の商品が在庫ゼロになったときに呼ぶ</example>
        private RectTransform FindNextSale()
        {
            Transform current = null;
            foreach (var pair in _offers)
                if (ReferenceEquals(pair.Value, _selected)) { current = pair.Key; break; }

            if (current == null || current.parent == null) return null;
            var parent = current.parent;
            for (int step = 1; step < parent.childCount; step++)
            {
                var row = parent.GetChild((current.GetSiblingIndex() + step) % parent.childCount);
                if (_offers.TryGetValue(row, out var offer) && offer.Mode == 0 && !offer.AllItems
                    && _service.SaleCount(offer.Item) > 0)
                    return (RectTransform)row;
            }
            return null;
        }

        /// <summary>既存詳細パネルに数量操作と確定ボタンを接続する</summary>
        /// <param name="root">ロード済み詳細Prefab</param><example>詳細を開くたびに呼ぶ</example>
        public void BindDetail(GameObject root)
        {
            if (_detail == null)
            {
                ApplyWhiteTheme(root);
                // 既存の背景を残し、ダミー文章と操作ヒントを取引表示に置き換える
                foreach (var label in root.GetComponentsInChildren<TMP_Text>(true)) label.gameObject.SetActive(false);
                foreach (var image in root.GetComponentsInChildren<Image>(true))
                    if (image.name.IndexOf("Item", StringComparison.OrdinalIgnoreCase) >= 0) image.gameObject.SetActive(false);
                var canvas = root.GetComponentInChildren<Canvas>(true).transform;
                var panel = new GameObject("TradeBackground", typeof(RectTransform), typeof(Image));
                panel.transform.SetParent(canvas, false);
                var panelRect = (RectTransform)panel.transform;
                panelRect.anchorMin = new Vector2(0.20f, 0.15f);
                panelRect.anchorMax = new Vector2(0.80f, 0.85f);
                panelRect.offsetMin = panelRect.offsetMax = Vector2.zero;
                panel.GetComponent<Image>().color = Color.white;
                var content = panel.transform;
                _tradeTitle = Text(content, "Title", new Vector2(0.28f, 0.89f), new Vector2(0.68f, 0.98f));
                _tradeTitle.fontSize = 34;
                var walletIcon = Picture(content, "WalletIcon", new Vector2(0.76f, 0.90f), new Vector2(0.82f, 0.97f));
                walletIcon.sprite = _assets.Shell;
                _walletTarget = walletIcon.rectTransform;
                _walletLabel = Text(content, "Wallet", new Vector2(0.82f, 0.90f), new Vector2(0.98f, 0.97f));
                _walletLabel.fontSize = 24;

                // 左の魚と右の集荷所を、入金と引き渡しの2本の矢印で結ぶ
                _fishPicture = Picture(content, "Fish", new Vector2(0.06f, 0.43f), new Vector2(0.30f, 0.66f));
                _fishLabel = Text(content, "FishName", new Vector2(0.02f, 0.32f), new Vector2(0.34f, 0.43f));
                _fishLabel.enableAutoSizing = true; _fishLabel.fontSizeMin = 16; _fishLabel.fontSizeMax = 26;
                var station = Picture(content, "CollectionPoint", new Vector2(0.72f, 0.43f), new Vector2(0.95f, 0.66f));
                station.color = Color.white;
                station.sprite = _assets.Cooler;
                _stationOrigin = station.rectTransform;
                _stationLabel = Text(station.transform, "Name", new Vector2(-0.1f, -0.35f), new Vector2(1.1f, -0.02f));
                _stationLabel.text = "集荷場";
                _receiveArrow = Arrow(content, "Receive", new Vector2(0.25f, 0.65f), new Vector2(0.76f, 0.77f), Color.black);
                _giveArrow = Arrow(content, "Give", new Vector2(0.25f, 0.34f), new Vector2(0.76f, 0.46f), Color.black);
                _receivedPicture = Picture(content, "ReceivedIcon", new Vector2(0.36f, 0.77f), new Vector2(0.46f, 0.88f));
                _receivedAmount = Text(content, "ReceivedAmount", new Vector2(0.46f, 0.77f), new Vector2(0.69f, 0.88f));
                _receivedAmount.color = Color.black;
                _receivedAmount.fontSize = 36;
                _givenAmount = Text(content, "GivenAmount", new Vector2(0.36f, 0.26f), new Vector2(0.64f, 0.34f));
                _givenAmount.fontSize = 32;
                _maximumLabel = Text(content, "Maximum", new Vector2(0.27f, 0.19f), new Vector2(0.65f, 0.26f));
                _maximumLabel.fontSize = 22;

                _decrease = Button(content, "−", new Vector2(0.18f, 0.08f), new Vector2(0.29f, 0.17f), () => ChangeQuantity(-1));
                _quantityLabel = Text(content, "Quantity", new Vector2(0.30f, 0.08f), new Vector2(0.47f, 0.17f));
                _increase = Button(content, "＋", new Vector2(0.48f, 0.08f), new Vector2(0.59f, 0.17f), () => ChangeQuantity(1));
                _confirm = Button(content, "確定 [J]", new Vector2(0.69f, 0.08f), new Vector2(0.93f, 0.17f), Execute);
                _detail = Text(content, "TradeResult", new Vector2(0.22f, 0.48f), new Vector2(0.78f, 0.61f));
                _detail.fontSize = 22;
                var hint = Text(content, "Controls", new Vector2(0.10f, 0.01f), new Vector2(0.90f, 0.06f));
                _controls = hint;
                hint.text = "A / D  数量変更     Esc  戻る"; hint.fontSize = 20;

                // 最前面の表示専用レイヤーで飛ばし、ボタン入力は遮らない
                var effect = new GameObject("ShellRewardEffect", typeof(RectTransform), typeof(ShellRewardEffect));
                effect.transform.SetParent(content, false);
                var effectRect = (RectTransform)effect.transform;
                effectRect.anchorMin = Vector2.zero; effectRect.anchorMax = Vector2.one;
                effectRect.offsetMin = effectRect.offsetMax = Vector2.zero;
                _rewardEffect = effect.GetComponent<ShellRewardEffect>();
            }
            UpdateDetail();
        }

        /// <summary>左右入力で数量を増減し長押しを一定間隔に制限する</summary>
        /// <param name="input">移動入力</param><example>詳細表示中に毎フレーム呼ぶ</example>
        public void NavigateQuantity(Vector2 input)
        {
            if (Mathf.Abs(input.x) < 0.5f) { _held = false; return; }
            if (_held && Time.unscaledTime < _nextInput) return;
            ChangeQuantity(input.x > 0 ? 1 : -1);
            _nextInput = Time.unscaledTime + (_held ? 0.12f : 0.35f); _held = true;
        }

        /// <summary>在庫または残高で可能な取引回数を返す</summary>
        /// <returns>実行可能な最大回数</returns><example>数量入力の上限に使う</example>
        private int Maximum()
        {
            if (_selected == null) return 0;
            if (_selected.AllItems) return _shownItemCount > 0 ? 1 : 0;
            if (_selected.NetUpgrade)
            {
                var nets = _service.Nets;
                var stage = nets.Settings.GetStage(nets.Level + 1);
                return nets.Count > 0 && stage != null
                    && _service.Inventory.GetCount(AutoNetSettings.WoodId) >= nets.UpgradeCost(stage.wood)
                    && _service.Inventory.GetCount(AutoNetSettings.StoneId) >= nets.UpgradeCost(stage.stone) ? 1 : 0;
            }
            if (_selected.Mode == 1 && _selected.Item.ItemId == AutoNetSettings.NetId && _service.Nets != null)
                return Math.Min(_service.Nets.Settings.MaxNets - _service.Nets.Count, _service.Inventory.Balance / _selected.Item.PurchasePrice);
            if (_selected.Mode == 1 && (_selected.Item.ItemId == InventoryData.ConsumableEffects.EnemyCompassId
                || _selected.Item.ItemId == UpgradeService.LargeFishingGearItemId))
                return _service.Inventory.GetCount(_selected.Item.ItemId) == 0
                    && _service.Inventory.Balance >= _selected.Item.PurchasePrice ? 1 : 0;
            if (_selected.Upgrade != null)
            {
                var stage = _selected.Upgrade.GetNextStage(_upgrades.GetLevel(_selected.Upgrade));
                return stage != null && _service.Inventory.Balance >= _upgrades.UpgradeCost(stage.Price) ? 1 : 0;
            }
            if (_selected.Mode == 0) return _service.SaleCount(_selected.Item);
            if (_selected.Mode == 1) return _selected.Item.PurchasePrice > 0 ? _service.Inventory.Balance / _selected.Item.PurchasePrice : 0;
            return _selected.Recipe.CostAmount > 0 ? _service.AvailableCount(_selected.Recipe.CostFish) / _selected.Recipe.CostAmount : 0;
        }

        /// <summary>数量を許容範囲内へ調整する</summary>
        /// <param name="delta">増減方向</param><example>＋ボタンは1を渡す</example>
        private void ChangeQuantity(int delta)
        {
            if (_selected?.Mode == 3 || _selected?.AllItems == true) return;
            _quantity = (int)Math.Max(1L, Math.Min(Math.Max(1, Maximum()), (long)_quantity + delta));
            _result = ""; UpdateDetail();
        }

        /// <summary>数量、金額、必要素材、結果を表示する</summary>
        /// <example>数量変更後に呼ぶ</example>
        private void UpdateDetail()
        {
            if (_detail == null || _selected == null) return;
            bool upgrading = _selected.Mode == 3;
            _decrease.gameObject.SetActive(!upgrading);
            _increase.gameObject.SetActive(!upgrading);
            _quantityLabel.gameObject.SetActive(!upgrading);
            _receiveArrow.gameObject.SetActive(!upgrading);
            _giveArrow.gameObject.SetActive(!upgrading);
            _stationOrigin.gameObject.SetActive(!upgrading);
            _fishLabel.gameObject.SetActive(!upgrading);
            _fishPicture.gameObject.SetActive(!upgrading);
            _controls.text = upgrading ? "J  強化購入     Esc  戻る"
                : _selected.Mode == 0 ? "A / D  数量変更     J  売却     Esc  戻る"
                : "A / D  数量変更     Esc  戻る";
            _detail.rectTransform.anchorMin = upgrading ? new Vector2(0.06f, 0.40f) : new Vector2(0.22f, 0.48f);
            _detail.rectTransform.anchorMax = upgrading ? new Vector2(0.94f, 0.70f) : new Vector2(0.78f, 0.61f);
            if (_selected.NetUpgrade) { UpdateNetUpgradeDetail(); return; }
            if (upgrading) { UpdateUpgradeDetail(); return; }
            if (_selected.AllItems)
            {
                bool valid = _service.TryGetSale(out var counts, out _shownRevenue);
                _shownItemCount = 0;
                foreach (var count in counts.Values) _shownItemCount += count;
                if (!valid) { _shownItemCount = 0; _shownRevenue = 0; }
                _tradeTitle.text = "全ての売り物を売る";
                _fishPicture.sprite = _assets.Shell;
                _fishPicture.color = Color.white;
                _fishLabel.text = $"売却対象 {_shownItemCount:N0}点";
                _receivedPicture.sprite = _assets.Shell;
                _receivedPicture.enabled = _assets.Shell != null;
                _receivedAmount.text = $"× {_shownRevenue:N0}";
                _givenAmount.text = $"× {_shownItemCount:N0}";
                _quantityLabel.text = "一括";
                _maximumLabel.text = "";
                _walletLabel.text = _service.Inventory.Balance.ToString("N0");
                _receiveArrow.Configure(false, true);
                _giveArrow.Configure(true, false);
                _stationLabel.text = "集荷場";
                _controls.text = "J  売却     Esc  戻る";
                _detail.text = _result;
                _confirm.interactable = valid && _shownItemCount > 0
                    && _shownRevenue <= int.MaxValue - (long)_service.Inventory.Balance;
                return;
            }
            var item = _selected.Item;
            bool exchange = _selected.Mode == 2;
            bool buying = _selected.Mode == 1;
            var source = exchange ? _selected.Recipe.CostFish : item;
            long given = exchange ? (long)_selected.Recipe.CostAmount * _quantity : _quantity;
            long received = exchange ? (long)_selected.Recipe.RewardAmount * _quantity
                : (long)(buying ? item.PurchasePrice : _service.SalePrice(item)) * _quantity;

            _tradeTitle.text = exchange ? "交換・調合" : buying ? "購入" : "売却";
            _fishPicture.sprite = source.ItemImage;
            _fishPicture.color = source.IconTint;
            _fishLabel.text = $"{source.ItemName}\n所持 × {_service.Inventory.GetCount(source.ItemId)}";
            if (buying && source.ItemId == AutoNetSettings.NetId && _service.Nets != null)
                _fishLabel.text = $"自動網\n設置数 {_service.Nets.Count} / {_service.Nets.Settings.MaxNets}";
            _receivedPicture.sprite = exchange ? item.ItemImage : _assets.Shell;
            _receivedPicture.enabled = _receivedPicture.sprite != null;
            _receivedAmount.text = $"× {received:N0}";
            _givenAmount.text = $"× {given:N0}";
            _quantityLabel.text = _quantity.ToString("N0");
            _maximumLabel.text = $"最大 {Maximum():N0}{(exchange ? "回" : source is FishDefinition ? "匹" : "個")}";
            _walletLabel.text = _service.Inventory.Balance.ToString("N0");
            _receiveArrow.Configure(buying, true);
            _giveArrow.Configure(!buying, false);
            _stationLabel.text = "集荷場";
            _detail.text = string.IsNullOrEmpty(_result) && exchange ? $"完成品：{item.ItemName}" : _result;
            if (source is FishDefinition && string.IsNullOrEmpty(_result))
            {
                int held = _service.Inventory.GetCount(source.ItemId) - _service.AvailableCount(source);
                if (_selected.Mode == 0 && _service.SalePrice(source) == 0) _detail.text = "掟により売却できない";
                else if (held > 0) _detail.text += $"\n敵に発見されるまで {held}匹を保留中";
            }
            _confirm.interactable = (buying && item.ItemId == AutoNetSettings.NetId) || Maximum() >= _quantity;
        }

        /// <summary>網の強化に必要な素材、所持数と追加効果を表示する</summary>
        /// <example>強化タブで自動網を選択した時に呼ぶ</example>
        private void UpdateNetUpgradeDetail()
        {
            var nets = _service.Nets;
            _displayedLevel = nets.Level;
            var stage = nets.Settings.GetStage(_displayedLevel + 1);
            _tradeTitle.text = "自動網の強化";
            _givenAmount.text = $"Lv {_displayedLevel} / {AutoNetSettings.MaxLevel}";
            _receivedPicture.enabled = false;
            _receivedAmount.text = "";
            _walletLabel.text = _service.Inventory.Balance.ToString("N0");

            // 素材の必要数と所持数を同じ順番で示す
            _detail.text = stage == null ? "最大まで強化済み" :
                $"木材 {nets.UpgradeCost(stage.wood)}（所持 {_service.Inventory.GetCount(AutoNetSettings.WoodId)}）　石ころ {nets.UpgradeCost(stage.stone)}（所持 {_service.Inventory.GetCount(AutoNetSettings.StoneId)}）\n"
                + $"価値ボーナス +{stage.valueBonus}　周期ごとの捕獲数 +{stage.extraCatch}";
            _confirm.interactable = Maximum() == 1;
            _maximumLabel.text = !string.IsNullOrEmpty(_result) ? _result : nets.Count == 0 ? "先に自動網を設置する"
                : stage != null && !_confirm.interactable ? "素材が不足している" : "";
        }

        /// <summary>強化の累積効果と次の価格、購入できない理由を表示する</summary>
        /// <example>強化商品を選択したときと購入後に呼ぶ</example>
        private void UpdateUpgradeDetail()
        {
            var upgrade = _selected.Upgrade;
            _displayedLevel = _upgrades.GetLevel(upgrade);
            var next = upgrade.GetNextStage(_displayedLevel);
            float current = upgrade.GetTotalEffect(_displayedLevel);
            bool catchUpgrade = upgrade.Effect == UpgradeEffect.MultiHook || upgrade.Effect == UpgradeEffect.SplitRod;
            string EffectText(int level) => upgrade.Effect == UpgradeEffect.LargeFishingGear
                ? (level == 0 ? "未解放" : "大型アカエイを釣れる")
                : upgrade.Effect == UpgradeEffect.DodgeStep
                ? (level == 0 ? "未解放" : DodgeEffectText(upgrade, level))
                : upgrade.Effect == UpgradeEffect.FishVisibility
                ? (level == 0 ? "未解放" : "発見済み魚を表示")
                : upgrade.Effect == UpgradeEffect.FishScoop
                ? (level == 0 ? "未解放" : "Kで使用可能")
                : upgrade.Effect == UpgradeEffect.Seabirds
                  ? (level == 0 ? "未解放" : $"{SeabirdFlight.Birds(level)}羽 / {SeabirdFlight.Interval(level):0}秒")
                : upgrade.Effect == UpgradeEffect.ShadowFishing
                ? (level > 0 ? $"待機 {UpgradeService.GetShadowWaitSeconds(level):0}秒 / 成功 {UpgradeService.GetShadowSuccessRate(level):P0}" : "未解放")
                : upgrade.Effect == UpgradeEffect.FishLamp ? (level > 0 ? "設置可能" : "未解放")
                : upgrade.Effect == UpgradeEffect.MultiHook
                ? $"Good {MiniGameResultPresenter.GetMainCount(MiniGameResult.Good, level)}匹 / Great {MiniGameResultPresenter.GetMainCount(MiniGameResult.Great, level)}匹"
                : $"追加魚 {level}種類まで";
            _tradeTitle.text = "強化";
            _receivedPicture.sprite = _assets.Shell;
            _receivedPicture.enabled = true;
            _receivedAmount.text = next == null ? "上限" : $"{_upgrades.UpgradeCost(next.Price):N0}";
            _detail.text = $"{upgrade.DisplayName}\n{upgrade.Description}\n"
                + (catchUpgrade || upgrade.Effect == UpgradeEffect.LargeFishingGear || upgrade.Effect == UpgradeEffect.DodgeStep || upgrade.Effect == UpgradeEffect.FishVisibility || upgrade.Effect == UpgradeEffect.FishScoop || upgrade.Effect == UpgradeEffect.Seabirds || upgrade.Effect == UpgradeEffect.ShadowFishing || upgrade.Effect == UpgradeEffect.FishLamp ? EffectText(_displayedLevel) + (next == null ? "" : " → " + EffectText(_displayedLevel + 1))
                    : next == null ? $"累積効果 +{current:P0}" : $"累積効果 +{current:P0} → +{current + next.EffectAmount:P0}");
            _givenAmount.text = upgrade.Effect == UpgradeEffect.ShadowFishing
                ? (_displayedLevel == 0 ? "未解放" : $"強化 {_displayedLevel - 1} / 5")
                : upgrade.Effect == UpgradeEffect.FishLamp ? (_displayedLevel == 0 ? "未解放" : "解放済み")
                : $"Lv {_displayedLevel} / {upgrade.MaxLevel}";
            _maximumLabel.text = next == null ? "最大まで強化済み" : Maximum() == 0 ? "所持金が不足している"
                : !string.IsNullOrEmpty(_result) ? _result : "購入すると即反映";
            _walletLabel.text = _service.Inventory.Balance.ToString("N0");
            _confirm.interactable = Maximum() == 1;
        }

        /// <summary>回避の距離と再使用までの秒数を交換所用に表示する</summary>
        /// <param name="upgrade">回避の強化定義</param>
        /// <param name="level">購入段階</param>
        /// <returns>距離と待機時間の表示</returns>
        /// <example>1段階目なら2.5m / 6秒</example>
        private static string DodgeEffectText(UpgradeDefinition upgrade, int level)
        {
            var parameters = upgrade.GetDodgeParameters(level);
            return $"{parameters.Distance:0.##}m / {parameters.Cooldown:0.##}秒";
        }

        /// <summary>現在の商品を一度確定し、成功時だけ進行を通知する</summary>
        /// <example>J入力または確定ボタンから呼ぶ</example>
        public void Execute()
        {
            if (_selected == null || _detail == null || !_detail.gameObject.activeInHierarchy || _lastFrame == Time.frameCount) return;
            _lastFrame = Time.frameCount;
            int balanceBefore = _service.Inventory.Balance;
            string error;
            bool success = _selected.AllItems ? _service.TrySellAll(_shownItemCount, _shownRevenue, out error)
                : _selected.NetUpgrade ? _service.Nets.TryUpgrade(_displayedLevel, out error)
                : _selected.Upgrade != null ? _upgrades.TryBuy(_selected.Upgrade, _displayedLevel, out error)
                : _selected.Mode == 0 ? (_selected.Item is FishDefinition fish
                    ? _service.TrySell(fish, _quantity, out error)
                    : _service.TrySell((MaterialDefinition)_selected.Item, _quantity, out error))
                : _selected.Mode == 1 ? _service.TryBuy(_selected.Item, _quantity, out error)
                : _service.TryExchange(_selected.Recipe, _quantity, out error);
            _result = success ? "取引が完了した" : error;
            if (success && (_selected.Mode == 0 || _selected.Mode == 2)) _tutorial.NotifyExchangeCompleted();
            _quantity = Math.Min(_quantity, Math.Max(1, Maximum()));

            // 売り切ったら詳細を開いたまま次の商品へ移し、次の確定で全数を売れるようにする
            RectTransform nextSale = success && !_selected.AllItems && _selected.Mode == 0 && Maximum() == 0 ? FindNextSale() : null;
            Refresh();
            if (nextSale != null)
            {
                Select(nextSale);
                _quantity = Math.Max(1, Maximum());
                _navigation.SelectItem(nextSale);
                UpdateDetail();
            }
            else if (success && !_selected.AllItems && _selected.Mode == 0 && Maximum() == 0)
            {
                _result = "売却できる商品がありません";
                UpdateDetail();
            }

            // 保存済みの増加額だけを演出し、購入、直接交換、失敗では貝殻を増やさない
            int received = _service.Inventory.Balance - balanceBefore;
            if (success && received > 0)
                _rewardEffect.Play(_stationOrigin, _walletTarget, _assets.Shell, received);
        }

        /// <summary>背景とボタンを白、既存文字を黒へ揃える</summary>
        /// <param name="root">対象のUIルート</param><example>商品画像を生成する前に呼ぶ</example>
        private static void ApplyWhiteTheme(GameObject root)
        {
            foreach (var image in root.GetComponentsInChildren<Image>(true))
                image.color = image.transform.parent != null && image.transform.parent.name == "SelectionFrame"
                    ? Color.black : Color.white;
            foreach (var text in root.GetComponentsInChildren<TMP_Text>(true)) text.color = Color.black;
            foreach (var button in root.GetComponentsInChildren<Button>(true)) StyleButton(button);
        }

        /// <summary>ボタンの全状態を白にし、黒い細線を付ける</summary>
        /// <param name="button">対象ボタン</param><example>数量ボタンの生成時に呼ぶ</example>
        private static void StyleButton(Button button)
        {
            var colors = button.colors;
            colors.normalColor = colors.highlightedColor = colors.pressedColor = colors.selectedColor = colors.disabledColor = Color.white;
            button.colors = colors;
            AddOutline(button.gameObject);
        }

        /// <summary>白い面の境界を黒い細線で示す</summary>
        /// <param name="target">Imageを持つUI</param><example>集荷所の外枠に使う</example>
        private static void AddOutline(GameObject target)
        {
            var outline = target.GetComponent<Outline>() ?? target.AddComponent<Outline>();
            outline.effectColor = Color.black; outline.effectDistance = new Vector2(1f, -1f);
        }

        /// <summary>画像や色付きの図形領域を作る</summary>
        /// <param name="parent">親</param><param name="name">名前</param><param name="min">左下</param><param name="max">右上</param>
        /// <returns>縦横比を保持するImage</returns><example>魚や貝殻の表示に使用する</example>
        private Image Picture(Transform parent, string name, Vector2 min, Vector2 max)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform; rect.anchorMin = min; rect.anchorMax = max;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var image = go.GetComponent<Image>(); image.preserveAspect = true; image.raycastTarget = false;
            return image;
        }

        /// <summary>受け渡し方向を示す曲線矢印を作る</summary>
        /// <param name="parent">親</param><param name="name">名前</param><param name="min">左下</param><param name="max">右上</param><param name="color">矢印の色</param>
        /// <returns>方向を更新できる矢印</returns><example>売却の上下の矢印に使用する</example>
        private TradeFlowArrow Arrow(Transform parent, string name, Vector2 min, Vector2 max, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TradeFlowArrow));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform; rect.anchorMin = min; rect.anchorMax = max;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var arrow = go.GetComponent<TradeFlowArrow>(); arrow.color = color;
            return arrow;
        }

        /// <summary>既存フォントを使う文字領域を作る</summary>
        /// <param name="parent">親</param><param name="name">名前</param><param name="min">左下</param><param name="max">右上</param>
        /// <returns>生成した文字</returns><example>残高表示の生成に使う</example>
        private TMP_Text Text(Transform parent, string name, Vector2 min, Vector2 max)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform; rect.anchorMin = min; rect.anchorMax = max;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var text = go.GetComponent<TMP_Text>(); text.font = _font; text.fontSize = 28;
            text.color = Color.black; text.alignment = TextAlignmentOptions.Center; text.raycastTarget = false;
            return text;
        }

        /// <summary>文字付き操作ボタンを作る</summary>
        /// <param name="parent">親</param><param name="label">表示文字</param><param name="min">左下</param><param name="max">右上</param><param name="action">実行処理</param>
        /// <returns>生成したボタン</returns><example>数量変更ボタンに使う</example>
        private Button Button(Transform parent, string label, Vector2 min, Vector2 max, UnityEngine.Events.UnityAction action)
        {
            var go = new GameObject(label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform; rect.anchorMin = min; rect.anchorMax = max;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            go.GetComponent<Image>().color = Color.white;
            Text(go.transform, "Label", Vector2.zero, Vector2.one).text = label;
            var button = go.GetComponent<Button>(); button.navigation = new Navigation { mode = Navigation.Mode.None };
            StyleButton(button);
            button.onClick.AddListener(action); return button;
        }
    }
}
