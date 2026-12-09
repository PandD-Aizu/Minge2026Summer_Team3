using UnityEngine;

public class DontSellFish : RuleBehaviour
{
    private int targetFishCount;

    protected override void OnRuleStarted()
    {
        targetFishCount = 0;
    }

    // 対象の魚を一匹でも売ったら違反です。
    public void OnFishSell(string fishName)
    {
        if (currentRule == null || !IsTargetFish(fishName) || isViolated) return;

        targetFishCount++;
        Debug.Log(fishName + "を売りました。現在の数：" + targetFishCount);
        ViolateRule();
    }

    public void ChangeFish(string fishName)
    {
        if (!isViolated) return;
        // TODO: 所持している魚を参照してランダムに魚を交換
    }
}
