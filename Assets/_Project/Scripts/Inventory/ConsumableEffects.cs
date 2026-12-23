using _Project.Scripts.Core;
using SaveSettings;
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
            internal readonly float AjiBaitUntil;

            /// <summary>異なる時計で管理する効果の期限を保存する</summary>
            internal Snapshot(float torchRemaining, float cloakUntil, float ajiBaitUntil)
            {
                TorchRemaining = torchRemaining;
                CloakUntil = cloakUntil;
                AjiBaitUntil = ajiBaitUntil;
            }
        }

        public const int TorchId = 4000;
        public const int PotionId = 3000;
        public const int AjiBaitId = 4004;
        public const int EnemyCompassId = 5001;
        private const int AjiId = 1001;
        private const float AjiBaitDuration = 3600f;
        private readonly GameProgress _clock;
        private readonly Inventory _inventory;
        private float _torchUntil;
        private float _cloakUntil;
        private float _ajiBaitUntil;

        public bool TorchLit => Time.time < _torchUntil;
        public bool Cloaked => _clock.GameSeconds.CurrentValue < _cloakUntil;
        public float AjiBaitRemaining => Mathf.Max(0f, _ajiBaitUntil - _clock.GameSeconds.CurrentValue);

        /// <summary>使用中の効果を夜釣りの保存点へ記録する</summary>
        /// <returns>松明の残り時間と気配消しの期限</returns>
        /// <example>チュートリアルの夜釣り出発前に呼ぶ</example>
        public Snapshot CreateSnapshot() => new(Mathf.Max(0f, _torchUntil - Time.time), _cloakUntil, _ajiBaitUntil);

        /// <summary>松明の残り秒数と気配消しのゲーム内期限を保存形式へ写す</summary>
        /// <returns>現在の効果を再開できるデータ</returns>
        /// <example>GameSaveCoordinatorが朝やポーズで取得する</example>
        public void CapturePersistentData(GameplaySaveData data)
        {
            if (data == null) return;
            data.torchRemaining = Mathf.Max(0f, _torchUntil - Time.time);
            data.cloakUntil = _cloakUntil;
            data.ajiBaitUntil = _ajiBaitUntil;
        }

        /// <summary>保存された効果時間を検証して現在の時計へ適用する</summary>
        /// <param name="data">効果を含むゲーム保存データ</param>
        /// <returns>値が有効ならtrue</returns>
        /// <example>時計を復元した後に呼ぶ</example>
        public bool TryRestorePersistentData(GameplaySaveData data)
        {
            if (!IsValidPersistentData(data)) return false;

            _torchUntil = Time.time + data.torchRemaining;
            _cloakUntil = data.cloakUntil;
            _ajiBaitUntil = data.ajiBaitUntil;
            return true;
        }

        /// <summary>新しいゲームに前回の松明と気配消しの効果を持ち越さない</summary>
        /// <example>タイトルから新規開始するときに呼ぶ</example>
        public void ResetForNewGame()
        {
            _torchUntil = 0f;
            _cloakUntil = 0f;
            _ajiBaitUntil = 0f;
        }

        /// <summary>保存された効果時間が有限かつ非負かを検査する</summary>
        /// <param name="data">検査するゲーム保存データ</param>
        /// <returns>値が有効ならtrue</returns>
        /// <example>全状態を復元する前に呼ぶ</example>
        public static bool IsValidPersistentData(GameplaySaveData data)
        {
            return data != null && !float.IsNaN(data.torchRemaining) && !float.IsInfinity(data.torchRemaining)
                && data.torchRemaining >= 0f && !float.IsNaN(data.cloakUntil)
                && !float.IsInfinity(data.cloakUntil) && data.cloakUntil >= 0f
                && !float.IsNaN(data.ajiBaitUntil) && !float.IsInfinity(data.ajiBaitUntil) && data.ajiBaitUntil >= 0f;
        }

        /// <summary>時計を戻した後、効果を保存点の残り時間へ戻す</summary>
        /// <param name="snapshot">夜釣り開始時の効果</param>
        /// <example>所持品と時計の復元後に呼ぶ</example>
        public void RestoreSnapshot(Snapshot snapshot)
        {
            _torchUntil = Time.time + snapshot.TorchRemaining;
            _cloakUntil = snapshot.CloakUntil;
            _ajiBaitUntil = snapshot.AjiBaitUntil;
        }

        /// <summary>抽選対象になった魚の重みを返す</summary>
        /// <param name="fishId">通常抽選で有効と判定した魚のID</param>
        /// <returns>餌の効果中のアジなら3、それ以外は1</returns>
        /// <example>魚の候補を一件ずつ集計するときに呼ぶ</example>
        public int GetFishWeight(int fishId) => fishId == AjiId && AjiBaitRemaining > 0f ? 3 : 1;

        /// <summary>餌の消費と有効期限を同じ保存で確定する</summary>
        /// <param name="saveProgress">消費と効果を含めた進行保存</param>
        /// <returns>新たな効果を保存できた場合true</returns>
        /// <example>道具画面でアジの好物を選んだときに呼ぶ</example>
        internal bool TryUseAjiBait(System.Func<bool> saveProgress)
        {
            if (AjiBaitRemaining > 0f) return false;

            float previous = _ajiBaitUntil;
            _ajiBaitUntil = _clock.GameSeconds.CurrentValue + AjiBaitDuration;
            bool saved = false;
            try { return saved = _inventory.TryConsumeWithProgress(AjiBaitId, saveProgress); }
            finally { if (!saved) _ajiBaitUntil = previous; }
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
        public bool TryUse(int id) => TryUse(id, null);

        /// <summary>消費と効果の期限を同時に保存し、失敗時は元に戻す</summary>
        /// <param name="id">松明または薬のID</param>
        /// <param name="saveProgress">進行の保存処理、経済単体ではnull</param>
        /// <returns>消費と効果を確定できた場合true</returns>
        /// <example>TryUse(PotionId, coordinator.SaveManual)</example>
        public bool TryUse(int id, System.Func<bool> saveProgress)
        {
            var before = CreateSnapshot();
            switch (id)
            {
                case TorchId when !TorchLit:
                    _torchUntil = Time.time + 60f;
                    break;

                case PotionId when !Cloaked:
                    // ゲーム時計で次の明け方（4時）を求め、深夜の日付変更をまたいで維持する
                    const float day = 24f * 3600f;
                    const float dawn = 4f * 3600f;
                    _cloakUntil = (Mathf.Floor((_clock.GameSeconds.CurrentValue - dawn) / day) + 1f) * day + dawn;
                    break;

                default:
                    return false;
            }

            bool saved = false;
            try
            {
                return saved = saveProgress == null ? _inventory.Remove(id)
                    : _inventory.TryConsumeWithProgress(id, saveProgress);
            }
            finally
            {
                if (!saved) RestoreSnapshot(before);
            }
        }
    }
}
