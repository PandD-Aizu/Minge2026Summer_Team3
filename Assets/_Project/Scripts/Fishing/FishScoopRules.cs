namespace FishScoopLogic
{
    /// <summary>網すくいの開始条件と射程を判定する</summary>
    public static class FishScoopRules
    {
        /// <summary>購入、接地、操作可否、競合状態から開始できるか返す</summary>
        public static bool CanStart(bool purchased, bool grounded, bool inputAllowed, bool fishing, bool scooping, bool menuOpen)
            => purchased && grounded && inputAllowed && !fishing && !scooping && !menuOpen;

        /// <summary>水平距離と高低差がそれぞれの上限以内か返す</summary>
        public static bool InReach(float horizontal, float vertical, float reach, float height)
            => horizontal >= 0f && vertical >= 0f && horizontal <= reach && vertical <= height;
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
