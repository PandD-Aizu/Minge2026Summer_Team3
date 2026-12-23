using System.Collections.Generic;
using _Project.Scripts.Data.Fish;
using _Project.Scripts.InteractableObject;
using AutoNets.Visual;
using UnityEngine;

namespace AutoNets
{
    /// <summary>網のモデル・演出と回収案内を差し込む表示口</summary>
    /// <remarks>見た目の組み立てと動きはAutoNetRig、回収の通知はAutoNetToastへ任せる</remarks>
    [RequireComponent(typeof(InteractableConnector))]
    public sealed class AutoNetView : MonoBehaviour
    {
        // 普通の魚は水色、異形魚は紫寄りのしぶきにして夜の捕獲を目立たせる
        private static readonly Color NormalSplash = new(0.72f, 0.9f, 1f);
        private static readonly Color AbnormalSplash = new(0.72f, 0.5f, 1f);

        private InteractableConnector _connector;
        private AutoNetRig _rig;

        public InteractableConnector Connector => _connector != null ? _connector : _connector = GetComponent<InteractableConnector>();
        private AutoNetRig Rig => _rig != null ? _rig : _rig = GetComponent<AutoNetRig>();

        /// <summary>設置した網に表示を対応付ける</summary>
        /// <param name="netIndex">設置順の番号</param><example>生成時にInitialize(0)を呼ぶ</example>
        public void Initialize(int netIndex) => gameObject.name = $"自動網 {netIndex + 1}";

        /// <summary>網の中の魚の合計を表示する</summary>
        /// <param name="totalCount">未回収の魚数</param><param name="animate">更新演出を行うか</param>
        /// <remarks>戻り値はなし 捕獲の演出はPlayCatchが担うため、ここでは数の表示だけを更新する</remarks>
        /// <example>シーン復帰時はSetStoredFish(count, false)を呼ぶ</example>
        public void SetStoredFish(int totalCount, bool animate)
        {
            if (Rig != null) Rig.SetStoredCount(totalCount);
        }

        /// <summary>魚一匹の捕獲演出を再生する</summary>
        /// <param name="fish">捕獲した魚</param><example>保存後の捕獲通知で呼ぶ</example>
        public void PlayCatch(FishDefinition fish)
        {
            if (Rig != null) Rig.PlayCatch(fish != null && fish.IsAbnormal ? AbnormalSplash : NormalSplash);
        }

        /// <summary>回収した魚の内訳を表示する</summary>
        /// <param name="collected">魚定義と回収数の対応</param><example>回収成功後に呼ぶ</example>
        public void PlayCollected(IReadOnlyDictionary<FishDefinition, int> collected)
        {
            // 網を持ち上げる揺れと、画面上部の回収通知を同時に出す
            if (Rig != null) Rig.PlayCollected();
            AutoNetToast.Get(gameObject.scene, Rig != null ? Rig.Font : null).Show(collected);

            // 空になったので案内文を「まだ何もかかっていない」に切り替える
            SetPromptVisible(Connector.IsPlayerNearby);
        }

        /// <summary>回収操作の案内表示を切り替える</summary>
        /// <param name="visible">プレイヤーが接近中ならtrue</param><example>範囲退出時はfalseを渡す</example>
        public void SetPromptVisible(bool visible)
        {
            if (Rig != null) Rig.SetPromptVisible(visible);
        }
    }
}
