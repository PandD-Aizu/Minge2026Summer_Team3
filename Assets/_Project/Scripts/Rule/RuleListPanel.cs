using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>ボタンで開閉する、今日の掟一覧と選択済み初回夜の掟を表示する</summary>
public class RuleListPanel : MonoBehaviour
{
    [SerializeField] private RuleManager ruleManager;
    [SerializeField] private Button toggleButton;
    [SerializeField] private GameObject listPanel;
    [SerializeField] private TMP_Text rulesText;

    private RuleManager _subscribedManager;
    private WeeklyRuleService _weeklyRules;
    private float _refreshAt;
    private ScrollRect _scroll;

    /// <summary>掟一覧を開いている間だけ進捗と効果の期限を更新する</summary>
    /// <example>夜の活動時間や日替わり時の表示を追従させる</example>
    private void Update()
    {
        if (listPanel == null || !listPanel.activeInHierarchy || _weeklyRules == null
            || Time.unscaledTime < _refreshAt) return;
        _refreshAt = Time.unscaledTime + 0.25f;
        RefreshList();
    }

    /// <summary>本編で選択した掟の共有先を表示へ接続する</summary>
    /// <param name="rules">Rootの週の掟</param>
    /// <example>各シーンのScope構築後に呼ぶ</example>
    public void BindWeeklyRules(WeeklyRuleService rules)
    {
        _weeklyRules = rules;
        RefreshList();
    }

    private void Awake()
    {
        if (listPanel == null) return;
        if (rulesText != null) ConfigureScrolling();
        listPanel.SetActive(false);
    }

    /// <summary>文字の大きさを保ち、ルール帳に縦スクロールを設定する</summary>
    /// <example>ルール帳を最初に初期化するときに呼ぶ</example>
    private void ConfigureScrolling()
    {
        var text = rulesText.rectTransform;
        var viewport = new GameObject("RuleDetails", typeof(RectTransform), typeof(RectMask2D));
        viewport.layer = text.gameObject.layer;
        var rect = (RectTransform)viewport.transform;
        rect.SetParent(listPanel.transform, false);
        rect.SetSiblingIndex(text.GetSiblingIndex());
        rect.anchorMin = new Vector2(0.05f, 0.10f);
        rect.anchorMax = new Vector2(0.95f, 0.93f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = new Vector2(-32, 0);

        text.SetParent(rect, false);
        text.anchorMin = new Vector2(0, 1);
        text.anchorMax = new Vector2(1, 1);
        text.pivot = new Vector2(0.5f, 1);
        text.anchoredPosition = Vector2.zero;
        text.sizeDelta = Vector2.zero;
        var fitter = text.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        rulesText.enableAutoSizing = false;

        _scroll = listPanel.AddComponent<UnityEngine.UI.ScrollRect>();
        _scroll.viewport = rect;
        _scroll.content = text;
        _scroll.horizontal = false;
        _scroll.movementType = ScrollRect.MovementType.Clamped;
        _scroll.scrollSensitivity = 40;
        _scroll.verticalScrollbar = CreateScrollbar();
        _scroll.verticalScrollbarVisibility = UnityEngine.UI.ScrollRect.ScrollbarVisibility.Permanent;
    }

    /// <summary>ルール帳の右端につまみをドラッグできる縦スクロールバーを作る</summary>
    /// <returns>表示範囲と同期させるスクロールバー</returns>
    /// <example>ルール帳の初期化時にScrollRectへ登録する</example>
    private UnityEngine.UI.Scrollbar CreateScrollbar()
    {
        var track = new GameObject("RuleScrollbar", typeof(RectTransform),
            typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.Scrollbar));
        track.layer = listPanel.layer;
        var trackRect = (RectTransform)track.transform;
        trackRect.SetParent(listPanel.transform, false);
        trackRect.anchorMin = new Vector2(0.95f, 0.10f);
        trackRect.anchorMax = new Vector2(0.95f, 0.93f);
        trackRect.offsetMin = new Vector2(-20, 0);
        trackRect.offsetMax = Vector2.zero;
        track.GetComponent<UnityEngine.UI.Image>().color = new Color(0.1f, 0.14f, 0.18f, 0.85f);

        var handle = new GameObject("Handle", typeof(RectTransform), typeof(UnityEngine.UI.Image));
        handle.layer = track.layer;
        var handleRect = (RectTransform)handle.transform;
        handleRect.SetParent(trackRect, false);
        handleRect.offsetMin = new Vector2(2, 1);
        handleRect.offsetMax = new Vector2(-2, -1);
        var handleImage = handle.GetComponent<UnityEngine.UI.Image>();
        handleImage.color = new Color(0.88f, 0.91f, 0.93f);

        var scrollbar = track.GetComponent<UnityEngine.UI.Scrollbar>();
        scrollbar.direction = UnityEngine.UI.Scrollbar.Direction.BottomToTop;
        scrollbar.handleRect = handleRect;
        scrollbar.targetGraphic = handleImage;
        return scrollbar;
    }

    private void OnEnable()
    {
        if (toggleButton != null)
            toggleButton.onClick.AddListener(TogglePanel);

        SubscribeRuleManager();
        RefreshList();
    }

    private void OnDisable()
    {
        if (toggleButton != null)
            toggleButton.onClick.RemoveListener(TogglePanel);

        UnsubscribeRuleManager();
    }

    /// <summary>既存のルール表示パネルへシーン内RuleManagerを接続する</summary>
    /// <param name="manager">選択済みの掟を保持するシーン内Manager</param>
    /// <example>各シーンのLifetimeScopeから既存パネルへ呼ぶ</example>
    public void BindRuleManager(RuleManager manager)
    {
        if (ruleManager == manager)
        {
            RefreshList();
            return;
        }

        UnsubscribeRuleManager();
        ruleManager = manager;
        SubscribeRuleManager();
        RefreshList();
    }

    private void TogglePanel()
    {
        RefreshList();
        if (listPanel == null) return;
        listPanel.SetActive(!listPanel.activeSelf);
        if (listPanel.activeSelf && _scroll != null)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(_scroll.content);
            _scroll.verticalNormalizedPosition = 1;
        }
    }

    private void RefreshList()
    {
        if (rulesText == null || (ruleManager == null && _weeklyRules == null))
            return;

        RuleData currentRule = ruleManager != null ? ruleManager.CurrentRule : null;
        if (_weeklyRules?.Selected == null && currentRule != null && currentRule.ruleType == RuleType.TutorialNarrative)
        {
            var selectedRuleText = new StringBuilder("今夜の掟\n").Append(currentRule.ruleName);
            if (!string.IsNullOrWhiteSpace(currentRule.description))
                selectedRuleText.AppendLine().Append(currentRule.description);

            rulesText.text = selectedRuleText.ToString();
            return;
        }

        if (_weeklyRules != null)
        {
            rulesText.text = _weeklyRules.GetRuleBookText();
            return;
        }

        var text = new StringBuilder();
        for (int i = 0; i < ruleManager.DailyRules.Count; i++)
        {
            RuleData rule = ruleManager.DailyRules[i];
            if (rule == null) continue;

            if (text.Length > 0) text.AppendLine().AppendLine();
            text.Append(i + 1).Append(". ").Append(rule.ruleName);
            if (!string.IsNullOrWhiteSpace(rule.description))
                text.AppendLine().Append(rule.description);
        }

        rulesText.text = text.Length == 0 ? "今日の掟はありません" : text.ToString();
    }

    private void SubscribeRuleManager()
    {
        if (!isActiveAndEnabled || ruleManager == null || _subscribedManager == ruleManager) return;

        _subscribedManager = ruleManager;
        _subscribedManager.DailyRulesChanged += RefreshList;
        _subscribedManager.CurrentRuleChanged += HandleCurrentRuleChanged;
    }

    private void UnsubscribeRuleManager()
    {
        if (_subscribedManager == null) return;

        _subscribedManager.DailyRulesChanged -= RefreshList;
        _subscribedManager.CurrentRuleChanged -= HandleCurrentRuleChanged;
        _subscribedManager = null;
    }

    private void HandleCurrentRuleChanged(RuleData rule)
    {
        RefreshList();
    }
}
