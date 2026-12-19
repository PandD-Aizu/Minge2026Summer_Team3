using UnityEngine;

public class CatchExactCount : RuleBehaviour
{
    private int targetFishCount;

    protected override void OnRuleStarted()
    {
        targetFishCount = 0;
    }

    public void OnFishCaught(string fishName)
    {
        if (currentRule == null || !IsTargetFish(fishName) || isViolated) return;

        targetFishCount++;
        Debug.Log(fishName + "を釣りました。現在の数：" + targetFishCount);

        if (targetFishCount > currentRule.requireCount || targetFishCount < currentRule.requireCount)
            ViolateRule();
    }
}
