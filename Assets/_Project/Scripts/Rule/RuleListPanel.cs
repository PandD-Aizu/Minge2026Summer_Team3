using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>ボタンで開閉する、今日の掟一覧を表示します。</summary>
public class RuleListPanel : MonoBehaviour
{
    [SerializeField] private RuleManager ruleManager;
    [SerializeField] private Button toggleButton;
    [SerializeField] private GameObject listPanel;
    [SerializeField] private TMP_Text rulesText;

    private void Awake()
    {
        if (listPanel != null)
            listPanel.SetActive(false);
    }

    private void OnEnable()
    {
        if (toggleButton != null)
            toggleButton.onClick.AddListener(TogglePanel);

        if (ruleManager != null)
            ruleManager.DailyRulesChanged += RefreshList;

        RefreshList();
    }

    private void OnDisable()
    {
        if (toggleButton != null)
            toggleButton.onClick.RemoveListener(TogglePanel);

        if (ruleManager != null)
            ruleManager.DailyRulesChanged -= RefreshList;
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
}
