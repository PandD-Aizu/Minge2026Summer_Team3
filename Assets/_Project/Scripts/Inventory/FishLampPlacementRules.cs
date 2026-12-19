namespace FishLampLogic
{
    /// <summary>集魚灯の固定スポット中心から設置候補を比較する</summary>
    public static class FishLampPlacementRules
    {
        /// <summary>距離制限を設けず、現在の候補より水平距離が近いか返す</summary>
        /// <param name="x">足元から中心へのX差</param>
        /// <param name="y">足元から中心への高さの差</param>
        /// <param name="z">足元から中心へのZ差</param>
        /// <param name="bestSquared">現在の最短水平距離の二乗</param>
        /// <returns>設置先を更新できる場合true</returns>
        /// <example>有効なスポットごとに足元との差を渡す</example>
        public static bool IsCloserCandidate(float x, float y, float z, float bestSquared)
        {
            float distanceSquared = x * x + z * z;
            return !float.IsNaN(y) && !float.IsInfinity(y) && distanceSquared < bestSquared;
        }
    }
}
