using _Project.Scripts.MiniGame;
using UnityEngine;

namespace MiniGame
{
    /// <summary>一回の波紋合わせの円の個数、到達タイミングと釣果を管理する</summary>
    public sealed class RippleRound
    {
        // 波紋が動き出す前に、ウキが沈む予兆を見せる秒数　拍の間隔はこの3分の1
        public const float CueSeconds = 1.2f;
        public const int CueBeats = 3;

        // 道具の強化倍率1.0から1.0増えるごとに、時間と帯の幅を広げる割合
        private const float GearEase = 0.5f;

        private readonly float[] _approach;
        public int Count => _approach.Length;
        public int Completed { get; private set; }
        public MiniGameResult Result { get; private set; } = MiniGameResult.Great;
        public bool Finished => Result == MiniGameResult.Miss || Completed == Count;

        public float Travel { get; }
        public float Inner { get; }
        public float GreatInner { get; }
        public float GreatOuter { get; }
        public float Outer { get; }

        /// <summary>設定の帯を基準に、魚と道具に合わせた速さと幅を求める</summary>
        /// <param name="settings">基準の帯と時間　未強化のときにそのまま使う</param>
        /// <param name="difficulty">対象魚の難易度　高いほど押す円が増える</param>
        /// <param name="gear">釣りゲージ増加速度の強化倍率　1未満は1として扱う</param>
        /// <param name="random">円ごとの到達時間を抽選する乱数　省略時はプレイ用のシードを使う</param>
        /// <example>new RippleRound(settings, fish.Difficulty, upgrades.FishingGainMultiplier)</example>
        public RippleRound(RippleMiniGameSettings settings, Difficulty difficulty, float gear, System.Random random = null)
        {
            int rank = Mathf.Clamp((int)difficulty, 0, 3);
            float ease = 1 + GearEase * (Mathf.Max(1, gear) - 1);

            // 帯に入った後の速さと幅は道具の強化だけで決める
            Travel = settings.Duration * ease;
            float width = ease;
            float center = (settings.Inner + settings.Outer) / 2, half = (settings.Outer - settings.Inner) / 2 * width;
            float greatCenter = (settings.GreatInner + settings.GreatOuter) / 2, greatHalf = (settings.GreatOuter - settings.GreatInner) / 2 * width;

            // 帯が水面の縁やウキに届かないよう端を抑え、大当たりは帯の内側に収める
            Outer = Mathf.Min(center + half, 0.95f);
            Inner = Mathf.Max(center - half, 0.2f);
            GreatOuter = Mathf.Min(greatCenter + greatHalf, Outer - 0.01f);
            GreatInner = Mathf.Max(greatCenter - greatHalf, Inner + 0.01f);

            // 白い円が帯に入るまでの秒数を一つずつ抽選する
            random ??= new System.Random(UnityEngine.Random.Range(0, int.MaxValue));
            _approach = new float[rank + 1];
            for (int i = 0; i < Count; i++)
                _approach[i] = (.20f + .45f * (float)random.NextDouble()) * Travel;
        }

        /// <summary>進行中の円が水面の縁から縮んだ半径を求める</summary>
        /// <param name="seconds">この円が動き出してからの秒数</param>
        /// <returns>縁を1、中心を0とした半径</returns>
        /// <example>プレイ中にDraw(RadiusAt(elapsed))で表示する</example>
        public float RadiusAt(float seconds)
        {
            float approach = _approach[Completed];
            if (seconds < approach) return Mathf.Lerp(1, Outer, seconds / approach);
            return Mathf.Max(0, Outer - (seconds - approach) / Travel);
        }

        /// <summary>表示中の円を判定し、成功なら次の円へ進む</summary>
        /// <param name="radius">押した瞬間の表示半径　時間切れは0</param>
        /// <example>Press(view.Radius)の後にFinishedとResultを確認する</example>
        public void Press(float radius)
        {
            if (Finished) return;
            var hit = Judge(radius);
            if (hit != MiniGameResult.Great) Result = hit;
            if (hit != MiniGameResult.Miss) Completed++;
        }

        /// <summary>波紋の半径を今回の帯と照合する</summary>
        /// <param name="radius">水面の縁を1とした波紋の半径</param>
        /// <returns>大当たりの範囲ならGreat、帯の中ならGood、それ以外はMiss　境界は含む</returns>
        /// <example>Normal・未強化ではJudge(.71f)がGreatを返す</example>
        public MiniGameResult Judge(float radius) =>
            radius >= GreatInner && radius <= GreatOuter ? MiniGameResult.Great :
            radius >= Inner && radius <= Outer ? MiniGameResult.Good : MiniGameResult.Miss;
    }
}
