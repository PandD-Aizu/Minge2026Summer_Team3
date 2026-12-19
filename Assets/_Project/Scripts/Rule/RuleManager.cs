using UnityEngine;
using System;
using System.Collections.Generic;

public class RuleManager : MonoBehaviour
{
    [SerializeField] private RuleData currentRule;
    [SerializeField] private List<RuleData> dailyRules = new List<RuleData>();
    [SerializeField] private List<RuleData> firstNightTutorialRules = new List<RuleData>();
    [SerializeField] private CatchExactCount catchExactCount;
    [SerializeField] private DontSellFish dontSellFish;
    [SerializeField] private MustCatchFish mustCatchFish;
    [SerializeField] private HardMinigame hardMinigame;

    private RuleBehaviour activeRule;

    public RuleData CurrentRule => currentRule;
    public IReadOnlyList<RuleData> DailyRules => dailyRules;
    public IReadOnlyList<RuleData> FirstNightTutorialRules => firstNightTutorialRules;
    public event Action<RuleData> CurrentRuleChanged;
    public event Action DailyRulesChanged;

    public void SetDailyRules(IEnumerable<RuleData> rules)
    {
        dailyRules.Clear();
        if (rules != null)
        {
            foreach (RuleData rule in rules)
            {
                if (rule != null)
                    dailyRules.Add(rule);
            }
        }
        DailyRulesChanged?.Invoke();
    }

    public void AddDailyRule(RuleData rule)
    {
        if (rule == null || dailyRules.Contains(rule)) return;

        dailyRules.Add(rule);
        DailyRulesChanged?.Invoke();
    }

    /// <summary>初回夜の候補から掟を選び、既存ルール帳へ確定を通知する</summary>
    /// <param name="rule">確定するTutorialNarrative RuleData</param>
    /// <returns>候補に登録された掟を選べた場合はtrue</returns>
    /// <example>夜の掟選択Presenterが決定入力を受けたときに呼ぶ</example>
    public bool SelectTutorialRule(RuleData rule)
    {
        if (rule == null || rule.ruleType != RuleType.TutorialNarrative
            || firstNightTutorialRules == null || !firstNightTutorialRules.Contains(rule))
            return false;

        if (activeRule != null)
            activeRule.ClearRule();

        activeRule = null;
        currentRule = rule;
        CurrentRuleChanged?.Invoke(currentRule);
        return true;
    }

    public void ActivateRule()
    {
        if (currentRule == null)
        {
            Debug.LogWarning("適用する RuleData が設定されていません。");
            return;
        }

        RuleBehaviour nextRule = GetRuleBehaviour(currentRule.ruleType);
        if (nextRule == null)
        {
            Debug.LogError("RuleType に対応するルールコンポーネントが設定されていません：" + currentRule.ruleType);
            return;
        }

        if (activeRule != null)
            activeRule.ClearRule();

        activeRule = nextRule;
        activeRule.SetRule(currentRule);
        CurrentRuleChanged?.Invoke(currentRule);
        Debug.Log("ルールを開始：" + currentRule.ruleName);
    }

    public void EndRule()
    {
        if (activeRule == mustCatchFish && mustCatchFish != null)
            mustCatchFish.OnFishingEnded();

        if (activeRule != null)
            activeRule.ClearRule();

        activeRule = null;
        currentRule = null;
        CurrentRuleChanged?.Invoke(currentRule);
    }

    // ゲーム内イベントの入口。釣り・販売側から RuleManager に通知します。
    public void OnFishCaught(string fishName)
    {
        if (activeRule == null) return;

        if (activeRule == catchExactCount && catchExactCount != null) catchExactCount.OnFishCaught(fishName);
        else if (activeRule == mustCatchFish && mustCatchFish != null) mustCatchFish.OnFishCaught(fishName);
    }

    public void OnFishSold(string fishName)
    {
        if (activeRule == dontSellFish && dontSellFish != null) dontSellFish.OnFishSell(fishName);
    }

    public void OnMinigameCompleted(bool succeeded)
    {
        if (activeRule == hardMinigame && hardMinigame != null) hardMinigame.OnMinigameCompleted(succeeded);
    }

    private RuleBehaviour GetRuleBehaviour(RuleType ruleType)
    {
        switch (ruleType)
        {
            case RuleType.CatchExactCount: return catchExactCount;
            case RuleType.MustCatchFish: return mustCatchFish;
            case RuleType.DontSellFish: return dontSellFish;
            case RuleType.HardMinigame: return hardMinigame;
            default: return null;
        }
    }
}
