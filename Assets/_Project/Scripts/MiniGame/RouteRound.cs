using System.Collections.Generic;
using _Project.Scripts.MiniGame;
using UnityEngine;

namespace MiniGame
{
    /// <summary>一回の釣りの残り時間、現在地、魚の逃げ先を管理する</summary>
    public sealed class RouteRound
    {
        private const int BoardSize = RouteMiniGameSettings.Columns * RouteMiniGameSettings.Rows;
        private readonly List<int> _cells = new List<int>();
        public IReadOnlyList<int> Boots { get; }
        public IReadOnlyList<int> Seaweed { get; }
        private readonly int _initialGoal;
        public IReadOnlyList<int> Cells => _cells;
        public int Step { get; private set; }
        public int Goal { get; private set; }
        public float Limit { get; }
        public float Remaining { get; private set; }
        public bool Caught => Step == Goal;
        public bool Perfect { get; private set; } = true;

        /// <summary>魚と道具に合わせて制限時間と逃げ先を決める</summary>
        /// <param name="settings">共有の海図</param>
        /// <param name="difficulty">対象魚の難易度</param>
        /// <param name="gear">釣りやすさの強化倍率</param>
        /// <param name="random">盤面生成の乱数　省略時はプレイ用のシードを使う</param>
        /// <example>釣り開始時に魚のDifficultyとFishingGainMultiplierを渡す</example>
        public RouteRound(RouteMiniGameSettings settings, Difficulty difficulty, float gear, System.Random random = null)
        {
            int rank = Mathf.Clamp((int)difficulty, 0, 3);
            gear = Mathf.Max(1, gear);
            _initialGoal = Goal = settings.Route.Length - 1;
            Limit = Remaining = 2f * Goal * gear / (1 + 0.45f * rank);

            // 高難度ほど遠くまで逃げる 強化すると時間が延び、一部の逃走も抑えられる
            int escapes = Mathf.Clamp(Mathf.FloorToInt(rank - (gear - 1) + 0.5f), 0, 2);
            int freeCount = BoardSize - settings.Boots.Length - settings.Seaweed.Length;
            int length = Mathf.Min(settings.Route.Length + escapes, freeCount);
            random ??= new System.Random(UnityEngine.Random.Range(0, int.MaxValue));

            // ランダムな順番で始点と隣接マスを探し、逃走分までつながる経路を確保する
            var candidates = new List<int>(BoardSize);
            for (int cell = 0; cell < BoardSize; cell++) candidates.Add(cell);
            Shuffle(candidates, random);
            if (!TryBuildRoute(candidates, length, 0))
                throw new System.InvalidOperationException("海図に経路を配置できない");

            // 通らないマスだけを再抽選し、長靴とわかめに重複なく配る
            candidates.RemoveAll(_cells.Contains);
            Shuffle(candidates, random);
            Boots = candidates.GetRange(0, settings.Boots.Length);
            Seaweed = candidates.GetRange(settings.Boots.Length, settings.Seaweed.Length);
        }

        /// <summary>未訪問の隣接マスをたどり、行き止まりなら一手戻って別のマスを試す</summary>
        /// <param name="candidates">探索する順に並べた盤面のマス</param>
        /// <param name="length">逃走先を含む必要なマス数</param>
        /// <param name="visited">現在の経路に含まれるマスのビット集合</param>
        /// <returns>必要な長さの経路が完成した場合はtrue</returns>
        /// <example>盤面生成時はvisitedに0を渡す</example>
        private bool TryBuildRoute(List<int> candidates, int length, int visited)
        {
            if (_cells.Count == length) return true;
            foreach (int cell in candidates)
            {
                int bit = 1 << cell;
                if ((visited & bit) != 0) continue;
                if (_cells.Count > 0 && Direction(_cells[_cells.Count - 1], cell).sqrMagnitude != 1) continue;

                _cells.Add(cell);
                if (TryBuildRoute(candidates, length, visited | bit)) return true;
                _cells.RemoveAt(_cells.Count - 1);
            }
            return false;
        }

        /// <summary>候補のマスをその場で無作為に並べ替える</summary>
        /// <param name="cells">並べ替えるマス</param>
        /// <param name="random">今回の盤面に使う乱数</param>
        /// <example>Shuffle(candidates, random)で探索順を決める</example>
        private static void Shuffle(List<int> cells, System.Random random)
        {
            for (int i = cells.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (cells[i], cells[j]) = (cells[j], cells[i]);
            }
        }

        /// <summary>二つのマスの座標差を求める</summary>
        /// <param name="from">出発点</param>
        /// <param name="to">到着点</param>
        /// <returns>右と上が正の方向ベクトル</returns>
        /// <example>Direction(4, 9)は下向き</example>
        public static Vector2Int Direction(int from, int to)
        {
            const int width = RouteMiniGameSettings.Columns;
            return new Vector2Int(to % width - from % width, from / width - to / width);
        }

        /// <summary>プレイ中の時間だけ減算する</summary>
        /// <param name="seconds">この更新で経過した秒数</param>
        /// <example>入力判定前にTick(Time.deltaTime)を呼ぶ</example>
        public void Tick(float seconds)
        {
            if (!Caught) Remaining = Mathf.Max(0, Remaining - Mathf.Max(0, seconds));
        }

        /// <summary>移動先の矢印を照合し、逃走地点では到達目標を一マス延ばす</summary>
        /// <param name="direction">押された方向</param>
        /// <returns>針が進んだ場合はtrue</returns>
        /// <example>入力後にGoalの変化から魚の移動を描画する</example>
        public bool Press(Vector2Int direction)
        {
            if (Caught || Remaining <= 0) return false;
            if (direction != Direction(_cells[Step], _cells[Step + 1]))
            {
                Perfect = false;
                return false;
            }

            Step++;
            int escapeAt = Mathf.Max(1, _initialGoal / 2) + (Goal - _initialGoal) * 2;
            if (Goal + 1 < _cells.Count && Step >= escapeAt && Step < Goal) Goal++;
            return true;
        }
    }
}
