using UnityEngine;

public class HardMinigame : RuleBehaviour
{
    // ミニゲーム側から成功・失敗を通知します。
    public void OnMinigameCompleted(bool succeeded)
    {
        if (currentRule == null || succeeded) return;
        ViolateRule();
    }
}
