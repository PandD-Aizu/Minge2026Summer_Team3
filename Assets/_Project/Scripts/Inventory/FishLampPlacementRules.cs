namespace FishLampLogic
{
    /// <summary>集魚灯の固定スポット中心から設置候補を比較する</summary>
    public static class FishLampPlacementRules
    {
        /// <summary>水平12m未満、高低差5m以下で現在の候補より近いか返す</summary>
        /// <param name="x">足元から中心へのX差</param>
        /// <param name="y">足元から中心への高さの差</param>
        /// <param name="z">足元から中心へのZ差</param>
        /// <param name="bestSquared">現在の最短水平距離の二乗</param>
        /// <returns>設置先を更新できる場合true</returns>
        /// <example>有効なスポットごとに足元との差を渡す</example>
        public static bool IsCloserCandidate(float x, float y, float z, float bestSquared)
        {
            float distanceSquared = x * x + z * z;
            return System.Math.Abs(y) <= 5f && distanceSquared < 144f && distanceSquared < bestSquared;
        }
    }
}
