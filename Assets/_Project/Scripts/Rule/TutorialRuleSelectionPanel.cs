using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>掟選択専用の別パネルへ候補と決定結果を表示する</summary>
public sealed class TutorialRuleSelectionPanel : MonoBehaviour
{
    [SerializeField] private GameObject selectionPanel;
    [SerializeField] private TMPro.TMP_Text choicesText;

    /// <summary>初回夜の掟候補を別パネルに表示する</summary>
    /// <param name="rules">RuleManagerが保持する初回夜の候補</param>
    /// <param name="selectedIndex">強調する候補の0始まりの位置</param>
    /// <returns>表示に必要な参照と候補がそろっていればtrue</returns>
    /// <example>TutorialNightRuleSelectionPresenterが開始時とカーソル移動時に呼ぶ</example>
    public bool ShowChoices(IReadOnlyList<RuleData> rules, int selectedIndex)
    {
        if (selectionPanel == null || choicesText == null || rules == null || rules.Count == 0)
        {
            Debug.LogError("初回夜の掟選択パネルまたは候補が設定されていません", this);
            return false;
        }

        var text = new StringBuilder();
        text.AppendLine("今夜の掟を一つ選ぶ")
            .AppendLine("W/Sキーで選択　Jキーで決定")
            .AppendLine();

        for (var i = 0; i < rules.Count; i++)
        {
            RuleData rule = rules[i];
            if (rule == null) continue;

            text.Append(i == selectedIndex ? "▶ " : "　 ")
                .Append(i + 1).Append(". ")
                .Append(rule.ruleName);
            if (!string.IsNullOrWhiteSpace(rule.description))
                text.AppendLine().Append("　 ").Append(rule.description);
            text.AppendLine().AppendLine();
        }

        choicesText.text = text.ToString();
        selectionPanel.SetActive(true);
        return true;
    }

    /// <summary>確定した掟を確認用に選択専用パネルへ表示する</summary>
    /// <param name="rule">RuleManagerで確定した掟</param>
    /// <example>初回夜の候補を決定した直後に呼ぶ</example>
    public void ShowSelectionResult(RuleData rule)
    {
        if (selectionPanel == null || choicesText == null || rule == null) return;

        choicesText.text = "今夜の掟に決めたネ\n\n◆ " + rule.ruleName;
        if (!string.IsNullOrWhiteSpace(rule.description))
            choicesText.text += "\n" + rule.description;

        selectionPanel.SetActive(true);
    }

    /// <summary>掟選択専用パネルを閉じる</summary>
    /// <example>確認表示の時間が終わったとき、またはシーンを移るときに呼ぶ</example>
    public void Hide()
    {
        if (selectionPanel != null)
            selectionPanel.SetActive(false);
    }
}
