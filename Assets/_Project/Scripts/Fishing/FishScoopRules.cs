namespace FishScoopLogic
{
    /// <summary>網すくいの開始条件と射程を判定する</summary>
    public static class FishScoopRules
    {
        /// <summary>購入、接地、操作可否、競合状態から開始できるか返す</summary>
        public static bool CanStart(bool purchased, bool grounded, bool inputAllowed, bool fishing, bool scooping, bool menuOpen)
            => purchased && grounded && inputAllowed && !fishing && !scooping && !menuOpen;

        /// <summary>竿で接近可能な通常魚が現在の候補より近いか返す</summary>
        /// <param name="canInteract">魚影の接近と予約の判定</param>
        /// <param name="allowed">現在の魚を獲得できるか</param>
        /// <param name="abnormal">異形魚か</param>
        /// <param name="distanceSquared">水平距離の二乗</param>
        /// <param name="bestSquared">現在の最短水平距離の二乗</param>
        /// <returns>候補を更新できる場合true</returns>
        /// <example>各スポットを調べる際に最短の魚影を選ぶ</example>
        public static bool IsBetterTarget(bool canInteract, bool allowed, bool abnormal, float distanceSquared, float bestSquared)
            => canInteract && allowed && !abnormal && distanceSquared >= 0f && distanceSquared < bestSquared;
    }

    /// <summary>一振りにつき一度だけ保存を試みる操作状態</summary>
    public sealed class ScoopSession
    {
        private bool _active;
        private bool _committing;

        /// <summary>操作中でなければ開始する</summary>
        public bool TryBegin()
        {
            if (_active || _committing) return false;
            _active = true;
            return true;
        }

        /// <summary>操作を終了して保存処理を一度だけ呼ぶ</summary>
        public bool TryCommit(System.Func<bool> save)
        {
            if (!_active || _committing || save == null) return false;
            _active = false;
            _committing = true;
            try { return save(); }
            finally { _committing = false; }
        }

        /// <summary>保存せずに操作を終了する</summary>
        public void Cancel() => _active = false;
    }
}
