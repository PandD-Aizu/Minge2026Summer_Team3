using _Project.Scripts.Core;
using UnityEngine;

namespace InventoryData
{
    /// <summary>シーンをまたぐ松明と気配消しの使用期限を管理する</summary>
    public sealed class ConsumableEffects
    {
        /// <summary>松明の残り秒数と、気配消しのゲーム内期限を保持する</summary>
        public readonly struct Snapshot
        {
            internal readonly float TorchRemaining;
            internal readonly float CloakUntil;

            /// <summary>異なる時計で管理する効果の期限を保存する</summary>
            internal Snapshot(float torchRemaining, float cloakUntil)
            {
                TorchRemaining = torchRemaining;
                CloakUntil = cloakUntil;
            }
        }

        public const int TorchId = 4000;
        public const int PotionId = 3000;
        private readonly GameProgress _clock;
        private readonly Inventory _inventory;
        private float _torchUntil;
        private float _cloakUntil;

        public bool TorchLit => Time.time < _torchUntil;
        public bool Cloaked => _clock.GameSeconds.CurrentValue < _cloakUntil;

        /// <summary>使用中の効果を夜釣りの保存点へ記録する</summary>
        /// <returns>松明の残り時間と気配消しの期限</returns>
        /// <example>チュートリアルの夜釣り出発前に呼ぶ</example>
        public Snapshot CreateSnapshot() => new(Mathf.Max(0f, _torchUntil - Time.time), _cloakUntil);

        /// <summary>時計を戻した後、効果を保存点の残り時間へ戻す</summary>
        /// <param name="snapshot">夜釣り開始時の効果</param>
        /// <example>所持品と時計の復元後に呼ぶ</example>
        public void RestoreSnapshot(Snapshot snapshot)
        {
            _torchUntil = Time.time + snapshot.TorchRemaining;
            _cloakUntil = snapshot.CloakUntil;
        }

        /// <summary>地面への設置が成功した松明を手から離す</summary>
        /// <example>設置時には点火済みの1本を移すため、所持数は再度減らさない</example>
        public void ReleaseTorch() => _torchUntil = 0f;

        /// <summary>Rootが共有する時計と所持品を使用する</summary>
        /// <param name="clock">ゲーム内の累積秒数</param>
        /// <param name="inventory">保存を担当する所持品</param>
        /// <example>GameLifetimeScopeでSingletonとして生成する</example>
        public ConsumableEffects(GameProgress clock, Inventory inventory)
        {
            _clock = clock;
            _inventory = inventory;
        }

        /// <summary>効果の重複を防ぎ、消費の保存に成功した場合だけ発動する</summary>
        /// <param name="id">選択したアイテムID</param>
        /// <returns>新たに発動した場合はtrue</returns>
        /// <example>インベントリの決定時にTryUse(PotionId)を呼ぶ</example>
        public bool TryUse(int id)
        {
            switch (id)
            {
                case TorchId when !TorchLit:
                    if (!_inventory.Remove(id)) return false;
                    _torchUntil = Time.time + 60f;
                    return true;

                case PotionId when !Cloaked:
                    if (!_inventory.Remove(id)) return false;
                    // ゲーム時計で次の明け方（4時）を求め、深夜の日付変更をまたいで維持する
                    const float day = 24f * 3600f;
                    const float dawn = 4f * 3600f;
                    _cloakUntil = (Mathf.Floor((_clock.GameSeconds.CurrentValue - dawn) / day) + 1f) * day + dawn;
                    return true;

                default:
                    return false;
            }
        }
    }
}
