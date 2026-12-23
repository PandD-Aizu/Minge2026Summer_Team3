using _Project.Scripts.Data.Enum;
using UnityEngine;

namespace MiniGame
{
    [CreateAssetMenu(menuName = "Fishing/Ripple")]
    public sealed class RippleMiniGameSettings : MiniGameSettings
    {
        public override MiniGameType GameType => MiniGameType.Ripple;
        public float Duration = 2f;
        public float Inner = .60f, GreatInner = .68f, GreatOuter = .74f, Outer = .82f;
        public Font Typeface;
        public Sprite BobberSprite;
        public Sprite Water, FishShadow;
        public bool IsPlayable => Typeface && Duration > 0 && !float.IsInfinity(Duration)
            && 0 < Inner && Inner < GreatInner && GreatInner < GreatOuter && GreatOuter < Outer && Outer < 1;

        /// <summary>赤線の中心半径を黄色の帯と照合する</summary>
        /// <param name="radius">開始時を1とした表示半径</param>
        /// <returns>停止位置に対応する釣果</returns>
        /// <example>設定初期値ではJudge(.71f)がGreatを返す</example>
        public MiniGameResult Judge(float radius) =>
            radius >= GreatInner && radius <= GreatOuter ? MiniGameResult.Great :
            radius >= Inner && radius <= Outer ? MiniGameResult.Good : MiniGameResult.Miss;
    }
}
