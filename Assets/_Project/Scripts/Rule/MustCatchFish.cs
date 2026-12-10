using UnityEngine;

public class MustCatchFish : RuleBehaviour
{
    private bool caughtTargetFish;

    protected override void OnRuleStarted()
    {
        caughtTargetFish = false;
    }

    public void OnFishCaught(string fishName)
    {
        if (currentRule == null || caughtTargetFish || !IsTargetFish(fishName)) return;

        caughtTargetFish = true;
        Debug.Log("指定した魚を釣りました：" + fishName);
    }

    // 釣りの終了時に呼び出し、対象魚を釣れていなければ違反にします。
    public void OnFishingEnded()
    {
        if (currentRule != null && !caughtTargetFish)
            ViolateRule();
    }
}
