using System;
using FishLampLogic;

public static class FishLampPlacementChecks
{
    /// <summary>固定中心から設置候補の距離と高低差を検証する</summary>
    public static void Run()
    {
        Check(FishLampPlacementRules.IsCloserCandidate(11f, 5f, 0f, 144f), "境界内を選ぶ");
        Check(!FishLampPlacementRules.IsCloserCandidate(12f, 0f, 0f, 144f), "12m以上を拒否する");
        Check(!FishLampPlacementRules.IsCloserCandidate(1f, 5.01f, 0f, 144f), "高低差を超える候補を拒否する");
        Check(!FishLampPlacementRules.IsCloserCandidate(4f, 0f, 0f, 9f), "既存の近い候補を維持する");
        Check(!FishLampPlacementRules.IsCloserCandidate(float.NaN, 0f, 0f, 144f), "無効な座標を拒否する");
    }

    /// <summary>失敗した設置条件を通知する</summary>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
