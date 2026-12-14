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
        if (listPanel != null)
            listPanel.SetActive(!listPanel.activeSelf);
    }

    private void RefreshList()
    {
        if (rulesText == null || ruleManager == null)
            return;

        RuleData currentRule = ruleManager.CurrentRule;
        if (currentRule != null && currentRule.ruleType == RuleType.TutorialNarrative)
        {
            var selectedRuleText = new StringBuilder("今夜の掟\n").Append(currentRule.ruleName);
            if (!string.IsNullOrWhiteSpace(currentRule.description))
                selectedRuleText.AppendLine().Append(currentRule.description);

            rulesText.text = selectedRuleText.ToString();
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
