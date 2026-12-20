using System;
using DodgeLogic;

public static class DodgeStepChecks
{
    /// <summary>購入条件、移動時間、待機とリセットを検証する</summary>
    public static void Run()
    {
        var state = new DodgeCooldown();
        var first = new DodgeStepParameters(2.5f, 0.25f, 6f);
        Check(!state.TryStart(false, true, true, false, false, first), "未購入を拒否");
        Check(!state.TryStart(true, false, true, false, false, first), "空中を拒否");
        Check(!state.TryStart(true, true, false, false, false, first), "操作停止を拒否");
        Check(!state.TryStart(true, true, true, true, false, first), "時計停止を拒否");
        Check(!state.TryStart(true, true, true, false, true, first), "回避中を拒否");
        Check(!state.TryStart(true, true, true, false, false, default(DodgeStepParameters)), "未設定を拒否");
        Check(state.TryStart(true, true, true, false, false, first), "開始");
        state.Advance(4f, true);
        Check(state.Remaining == 6f, "停止中は減らさない");
        state.Advance(5.9f, false);
        Check(!state.TryStart(true, true, true, false, false, first), "連打を拒否");
        state.Advance(0.2f, false);
        var last = new DodgeStepParameters(4.5f, 0.25f, 4f);
        Check(state.TryStart(true, true, true, false, false, last) && state.Remaining == 4f, "段階別の再使用");
        state.Reset();
        Check(state.Remaining == 0f, "新規開始で解除");
        float time = last.Duration;
        float distance = 0f;
        for (int i = 0; i < 10; i++) distance += DodgeStepRules.TakeDistance(ref time, 0.03f, last);
        Check(Math.Abs(distance - 4.5f) < 0.0001f && time == 0f, "最終フレームを制限");
    }

    /// <summary>失敗した条件を通知する</summary>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
