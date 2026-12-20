using System;

namespace DodgeLogic
{
    /// <summary>回避開始時に確定する距離と時間</summary>
    public struct DodgeStepParameters
    {
        public readonly float Distance;
        public readonly float Duration;
        public readonly float Cooldown;

        /// <summary>回避一回分の設定を受け取る</summary>
        /// <param name="distance">最大水平距離 m</param>
        /// <param name="duration">移動にかける秒数</param>
        /// <param name="cooldown">開始から再使用までの秒数</param>
        public DodgeStepParameters(float distance, float duration, float cooldown)
        {
            Distance = distance;
            Duration = duration;
            Cooldown = cooldown;
        }

        public bool IsValid
        {
            get
            {
                return IsPositiveFinite(Distance) && IsPositiveFinite(Duration)
                    && IsPositiveFinite(Cooldown) && Cooldown >= Duration;
            }
        }

        /// <summary>移動計算に使える正の有限値か確認する</summary>
        private static bool IsPositiveFinite(float value)
        {
            return value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }

    /// <summary>回避の移動量をフレーム時間に合わせて制限する</summary>
    public static class DodgeStepRules
    {
        /// <summary>残り時間を消費し、そのフレームで進める距離を返す</summary>
        /// <param name="remaining">回避の残り秒数</param>
        /// <param name="delta">フレームの秒数</param>
        /// <param name="parameters">開始時の回避設定</param>
        /// <returns>水平移動距離</returns>
        /// <example>最終フレームで設定距離を超えないように使う</example>
        public static float TakeDistance(ref float remaining, float delta, DodgeStepParameters parameters)
        {
            if (!parameters.IsValid) return 0f;
            float step = Math.Min(Math.Max(0f, remaining), Math.Max(0f, delta));
            remaining = Math.Max(0f, remaining - step);
            return step / parameters.Duration * parameters.Distance;
        }
    }

    /// <summary>シーンをまたいで回避の再使用までの時間を管理する</summary>
    public sealed class DodgeCooldown
    {
        public float Remaining { get; private set; }

        /// <summary>条件を満たした場合だけ待機時間を開始する</summary>
        /// <param name="purchased">回避を購入済みか</param>
        /// <param name="grounded">接地中か</param>
        /// <param name="allowed">操作可能か</param>
        /// <param name="paused">時計が停止中か</param>
        /// <param name="dodging">回避中か</param>
        /// <returns>開始できた場合true</returns>
        /// <example>新しいSpace入力を受けた時だけ呼ぶ</example>
        /// <param name="parameters">購入段階の回避設定</param>
        public bool TryStart(bool purchased, bool grounded, bool allowed, bool paused, bool dodging, DodgeStepParameters parameters)
        {
            if (!purchased || !grounded || !allowed || paused || dodging || Remaining > 0f || !parameters.IsValid) return false;
            Remaining = parameters.Cooldown;
            return true;
        }

        /// <summary>停止中を除いて待機時間を減らす</summary>
        /// <param name="delta">経過秒数</param>
        /// <param name="paused">時計が停止中か</param>
        /// <example>RootのTickから一度だけ呼ぶ</example>
        public void Advance(float delta, bool paused)
        {
            if (!paused) Remaining = Math.Max(0f, Remaining - Math.Max(0f, delta));
        }

        /// <summary>新規ゲームの待機時間を初期化する</summary>
        /// <example>新規開始時に呼ぶ</example>
        public void Reset()
        {
            Remaining = 0f;
        }
    }
}
