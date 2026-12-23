using System;
using FishScoopLogic;

public static class FishScoopChecks
{
    /// <summary>網の対象選択と入力条件を検証する</summary>
    public static void Run()
    {
        Check(FishScoopRules.CanStart(true, true, true, false, false, false), "購入済みで接地中なら開始できる");
        Check(!FishScoopRules.CanStart(false, true, true, false, false, false), "未購入を拒否する");
        Check(!FishScoopRules.CanStart(true, false, true, false, false, false), "空中を拒否する");
        Check(!FishScoopRules.CanStart(true, true, false, false, false, false), "操作停止中を拒否する");
        Check(!FishScoopRules.CanStart(true, true, true, true, false, false), "竿の操作中を拒否する");
        Check(!FishScoopRules.CanStart(true, true, true, false, true, false), "網の連打を拒否する");
        Check(!FishScoopRules.CanStart(true, true, true, false, false, true), "メニュー中を拒否する");
        Check(FishScoopRules.IsBetterTarget(true, true, false, 16f, 25f), "竿で接近可能なら独自射程外でも選ぶ");
        Check(!FishScoopRules.IsBetterTarget(false, true, false, 1f, 25f), "竿で接近できない魚を拒否する");
        Check(!FishScoopRules.IsBetterTarget(true, false, false, 1f, 25f), "獲得できない魚を拒否する");
        Check(!FishScoopRules.IsBetterTarget(true, true, true, 1f, 25f), "異形魚を拒否する");
        Check(!FishScoopRules.IsBetterTarget(true, true, false, 26f, 25f), "遠い魚を選ばない");
        Check(!FishScoopRules.IsBetterTarget(true, true, false, float.NaN, 25f), "無効な距離を拒否する");
        var session = new ScoopSession();
        Check(session.TryBegin(), "最初の操作を受理する");
        Check(!session.TryBegin(), "振り中の連打を拒否する");
        int commits = 0;
        Check(session.TryCommit(() => { commits++; return true; }), "保存成功を確定する");
        Check(!session.TryCommit(() => { commits++; return true; }) && commits == 1, "二重保存しない");
        Check(session.TryBegin(), "次の操作を受理する");
        Check(!session.TryCommit(() => false), "保存失敗を通知する");
        Check(session.TryBegin(), "保存失敗後に再試行できる");
        session.Cancel();
        Check(!session.TryCommit(() => true), "中断後に保存しない");
        Check(session.TryBegin(), "中断後に再開始できる");
        Check(session.TryCommit(() => !session.TryBegin()), "保存中の再開始を拒否する");
        Check(session.TryBegin(), "保存完了後に再開始できる");
        session.Cancel();
    }

    /// <summary>失敗時にケース名を通知する</summary>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
