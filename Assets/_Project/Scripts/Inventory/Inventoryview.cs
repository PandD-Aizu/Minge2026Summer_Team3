using _Project.Scripts.Data.Item;
using R3;
using UnityEngine;
using UnityEngine.UI;
using TMPro; // 文字を表示するために必須の宣言
using ItemMenus;

public class InventoryView : MonoBehaviour
{
    [SerializeField] private ItemMenuNavigation _navigation;
    public ItemMenuNavigation Navigation => _navigation;
    private readonly Subject<int> _itemSelected = new();
    private readonly Subject<ItemType> _tabSelected = new();
    private readonly Subject<Unit> _closeClicked = new();

    public Observable<int> OnItemSelected => _itemSelected;
    public Observable<ItemType> OnTabSelected => _tabSelected;
    public Observable<Unit> OnCloseClicked => _closeClicked;

    // --- ここからインスペクターで紐付けるための枠 ---
    [Header("タブボタン")]
    [SerializeField] private Button rodButton;
    [SerializeField] private Button ingredientButton;
    [SerializeField] private Button fishButton;

    [Header("切り替えるスクロールビュー")]
    [SerializeField] private GameObject scrollViewRod;
    [SerializeField] private GameObject scrollViewIngredient;
    [SerializeField] private GameObject scrollViewFish;

    [Header("アイテム枠テンプレート")]
    [SerializeField] private GameObject itemSlotTemplate;

    [Header("閉じるボタン")]
    [SerializeField] private Button closeButton;
    [SerializeField] private TextMeshProUGUI controls;
    private string _defaultControls;
    private TMP_FontAsset _defaultFont;
    private float _defaultFontSize;

    [Header("詳しく出す説明(DetailView)のパーツ")]
    [SerializeField] private GameObject detailView; // マスの下のはみ出し部屋(Empty)
    [SerializeField] private Image detailIcon;        // イラスト
    [SerializeField] private TextMeshProUGUI detailNameText; // 名前（あれば）
    [SerializeField] private TextMeshProUGUI detailDescriptionText; // 「よさ」などの説明
    [SerializeField] private TextMeshProUGUI detailCountText;       // 個数（下に出す場合用）

    // プロジェクト内にItemTypeがない場合のエラーを防ぐための仮定義（すでにある場合は削除してください）


    /// <summary>タブと使用・閉じるボタンの操作を接続する</summary>
    /// <example>Prefabの生成時にUnityが呼ぶ</example>
    private void Awake()
    {
        // 掟を選んでいない時はPrefabの操作説明をそのまま使う
        if (controls != null)
        {
            _defaultControls = controls.text;
            _defaultFont = controls.font;
            _defaultFontSize = controls.fontSize;
        }

        // 1. 各タブボタンが押された時の処理
        if (_navigation != null)
        {
            _navigation.OnTabSelected.Subscribe(HandleTabSelected).AddTo(this);
        }
        else
        {
            // 既存のUI確認用シーンでは従来のボタン参照を利用する
            if (rodButton != null) rodButton.OnClickAsObservable()
                .Subscribe(_ => { SwitchTab(0); _tabSelected.OnNext(ItemType.Gear); }).AddTo(this);
            if (ingredientButton != null) ingredientButton.OnClickAsObservable()
                .Subscribe(_ => { SwitchTab(1); _tabSelected.OnNext(ItemType.Material); }).AddTo(this);
            if (fishButton != null) fishButton.OnClickAsObservable()
                .Subscribe(_ => { SwitchTab(2); _tabSelected.OnNext(ItemType.Fish); }).AddTo(this);
            SwitchTab(0);
        }

        // 2. 閉じるボタンが押された時の処理
        if (closeButton != null) closeButton.OnClickAsObservable()
            .Subscribe(_ => _closeClicked.OnNext(Unit.Default)).AddTo(this);

        // 起動時は、詳細画面（DetailView）を隠しておく
        if (detailView != null) detailView.SetActive(false);
        if (itemSlotTemplate != null) itemSlotTemplate.SetActive(false);

    }

    /// <summary>共通ナビゲーションのタブ番号を既存の通知へ変換する</summary>
    /// <param name="index">画面左から釣り具、魚、素材の順のタブ番号</param>
    /// <example>魚タブを確定した場合はFishを通知する</example>
    private void HandleTabSelected(int index) => _tabSelected.OnNext(
        index == 0 ? ItemType.Gear : index == 1 ? ItemType.Fish : ItemType.Material);

    /// <summary>Viewが所有する通知ストリームを解放する</summary>
    /// <example>Prefabの破棄時にUnityが呼ぶ</example>
    private void OnDestroy()
    {
        _itemSelected.Dispose();
        _tabSelected.Dispose();
        _closeClicked.Dispose();
    }

    // タブのスクロールビューを一括で切り替える内部関数
    private void SwitchTab(int tabIndex)
    {
        if (scrollViewRod != null) scrollViewRod.SetActive(false);
        if (scrollViewIngredient != null) scrollViewIngredient.SetActive(false);
        if (scrollViewFish != null) scrollViewFish.SetActive(false);

        switch (tabIndex)
        {
            case 0: if (scrollViewRod != null) scrollViewRod.SetActive(true); break;
            case 1: if (scrollViewIngredient != null) scrollViewIngredient.SetActive(true); break;
            case 2: if (scrollViewFish != null) scrollViewFish.SetActive(true); break;
        }
    }

    // --- ここからテンプレートの関数の中身を実装 ---

    /// <summary>インベントリを表示し、選択枠を初期化する</summary>
    /// <example>Fで開くときにPresenterから呼ぶ</example>
    public void Show()
    {
        gameObject.SetActive(true);
        _navigation?.SelectFirst();
    }

    /// <summary>インベントリ全体を非表示にする</summary>
    /// <example>FまたはEscで閉じるときに呼ぶ</example>
    public void Hide()
    {
        if (controls != null && _defaultControls != null)
        {
            controls.text = _defaultControls;
            controls.font = _defaultFont;
            controls.fontSize = _defaultFontSize;
        }

        gameObject.SetActive(false);
    }

    /// <summary>掟の専用操作や危険度を既存の操作説明欄に表示する</summary>
    /// <param name="message">所持品画面の案内文</param>
    /// <param name="font">日本語が表示できる取引用フォント</param>
    /// <example>魚を食べる前の確認で危険度を表示する</example>
    public void ShowRuleHint(string message, TMP_FontAsset font)
    {
        if (controls == null) return;
        controls.font = font;
        controls.fontSize = 23;
        controls.text = message + "\nF / Esc　閉じる";
    }

    /// <summary>掟で支給された赤い餌を通常の餌とは別の素材枠に表示する</summary>
    /// <param name="bait">アイコンの元になる餌</param>
    /// <param name="font">日本語のラベルを表示するフォント</param>
    /// <param name="scatter">撒く操作の確定時に呼ぶ処理</param>
    /// <example>赤い餌の掟を選択中、所持品一覧の作成時に呼ぶ</example>
    public void AddRedBait(ItemDefinition bait, TMP_FontAsset font, UnityEngine.Events.UnityAction scatter)
    {
        var content = GetContent(scrollViewIngredient);
        if (bait == null || content == null) return;
        var slot = CreateItemSlot(bait, 1, content, false);
        if (slot == null) return;

        // 元のアイコンと所持数は変更せず、この枠だけを赤くする
        slot.name = "RedBait";
        var icon = FindIconImage(slot);
        if (icon != null) icon.color = new Color32(255, 60, 70, 255);
        var label = slot.GetComponentInChildren<TextMeshProUGUI>(true);
        if (label != null)
        {
            label.font = font;
            label.color = new Color32(162, 15, 25, 255);
            label.text = "赤い餌";
        }

        var button = slot.GetComponent<Button>() ?? slot.AddComponent<Button>();
        button.onClick.AddListener(scatter);
    }

    // アイテムが選択されたときに、そのアイテムのデータをUIに流し込む（セットする）
    public void SetSelectedItem(ItemDefinition definition, int count, bool showCount = true)
    {
        if (definition == null) return;

        // 1. 非表示になっていた説明(DetailView)を表示する
        if (detailView != null) detailView.SetActive(true);

        // 2. 各UIパーツにアイテムの情報を流し込む
        if (detailIcon != null)
        {
            detailIcon.sprite = definition.ItemImage;
            detailIcon.color = definition.IconTint;
        }
        if (detailDescriptionText != null) detailDescriptionText.text = definition.Description; // 「よさ：〇〇」などを代入
        if (detailCountText != null) detailCountText.text = showCount ? count.ToString() : string.Empty;
        if (detailNameText != null) detailNameText.text = definition.ItemName;
    }

    /// <summary>一覧に表示しているアイテム枠を削除する</summary>
    /// <example>インベントリを開くたびにPresenterから呼ぶ</example>
    public void ClearItems()
    {
        ClearPage(scrollViewRod);
        ClearPage(scrollViewIngredient);
        ClearPage(scrollViewFish);

        if (detailView != null) detailView.SetActive(false);
    }

    /// <summary>アイテム一覧に1つ分の表示枠を追加する</summary>
    /// <param name="definition">表示するアイテム定義</param>
    /// <param name="count">所持数</param>
    /// <example>AddItem(itemDefinition, 3)で所持数3の枠を追加する</example>
    public void AddItem(ItemDefinition definition, int count, bool showCount = true)
    {
        if (definition == null || count <= 0) return;

        Transform content = GetContent(definition.ItemType);
        if (content == null) return;

        GameObject slot = CreateItemSlot(definition, count, content, showCount);
        if (slot == null) return;

        Button button = slot.GetComponent<Button>();
        if (button == null) button = slot.AddComponent<Button>();
        button.onClick.AddListener(() =>
        {
            SetSelectedItem(definition, count, showCount);
            _itemSelected.OnNext(definition.ItemId);
        });
    }

    private void ClearPage(GameObject page)
    {
        Transform content = GetContent(page);
        if (content == null) return;

        for (int i = content.childCount - 1; i >= 0; i--)
        {
            Transform child = content.GetChild(i);
            if (child.gameObject == itemSlotTemplate) continue;

            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }
    }

    private Transform GetContent(ItemType itemType)
    {
        return itemType switch
        {
            ItemType.Gear => GetContent(scrollViewRod),
            ItemType.Fish => GetContent(scrollViewFish),
            ItemType.Material => GetContent(scrollViewIngredient),
            ItemType.Tool => GetContent(scrollViewIngredient),
            _ => null
        };
    }

    private static Transform GetContent(GameObject page)
    {
        if (page == null) return null;

        ScrollRect scrollRect = page.GetComponentInChildren<ScrollRect>(true);
        return scrollRect != null ? scrollRect.content : null;
    }

    private GameObject CreateItemSlot(ItemDefinition definition, int count, Transform parent, bool showCount)
    {
        if (itemSlotTemplate == null)
        {
            Debug.LogError("InventoryViewにItemSlotTemplateを設定してください", this);
            return null;
        }

        GameObject slot = Instantiate(itemSlotTemplate, parent);
        slot.name = $"InventoryItem_{definition.ItemId}";
        slot.SetActive(true);

        Image icon = FindIconImage(slot);
        if (icon != null)
        {
            icon.sprite = definition.ItemImage;
            icon.color = definition.IconTint;
            icon.preserveAspect = true;
        }

        TextMeshProUGUI countText = slot.GetComponentInChildren<TextMeshProUGUI>(true);
        if (countText != null)
            countText.text = showCount ? count.ToString() : string.Empty;

        return slot;
    }

    private static Image FindIconImage(GameObject slot)
    {
        Transform iconTransform = slot.transform.Find("ItemSlotSprite");
        if (iconTransform != null && iconTransform.TryGetComponent(out Image namedIcon))
            return namedIcon;

        Image[] images = slot.GetComponentsInChildren<Image>(true);
        return images.Length > 1 ? images[1] : images.Length == 1 ? images[0] : null;
    }
}
