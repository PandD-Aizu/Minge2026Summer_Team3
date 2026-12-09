using UnityEngine;

/// <summary>RuleManager から各ルールへ共通の開始・終了操作を提供します。</summary>
public abstract class RuleBehaviour : MonoBehaviour
{
    protected RuleData currentRule;
    protected bool isViolated;

    public virtual void SetRule(RuleData rule)
    {
        currentRule = rule;
        isViolated = false;
        OnRuleStarted();
    }

    public virtual void ClearRule()
    {
        currentRule = null;
        isViolated = false;
    }

    protected virtual void OnRuleStarted() { }

    protected bool IsTargetFish(string fishName)
    {
        return currentRule != null && currentRule.targetFish != null &&
               fishName == currentRule.targetFish.ItemName;
    }

    protected void ViolateRule()
    {
        if (isViolated) return;
        isViolated = true;
        Debug.Log("掟を破りました！");
        Debug.Log("異常現象が発生");
        // TODO: 異常現象の処理をここから呼び出す
    }
}
