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
        if (listPanel != null)
            listPanel.SetActive(false);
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
        if (listPanel != null)
            listPanel.SetActive(!listPanel.activeSelf);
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
            var selected = _weeklyRules.Selected;
            rulesText.enableAutoSizing = true;
            rulesText.fontSizeMax = 50;
            rulesText.text = selected == null ? "今週の掟は未選択" :
                "今週の掟\n" + selected.ruleName + "\n" + selected.DisplayDescription + _weeklyRules.ProgressText;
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
