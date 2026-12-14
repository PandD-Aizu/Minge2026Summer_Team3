using _Project.Scripts.Core;
using _Project.Scripts.Data.Enum;
using UnityEngine;

namespace MiniGame
{
    /// <summary>海図と針が通る順序を保持する マス番号は左上から横に数える</summary>
    [CreateAssetMenu(menuName = "Data/MiniGame/Tidal Route")]
    public sealed class RouteMiniGameSettings : MiniGameSettings
    {
        public override MiniGameType GameType => MiniGameType.TidalRoute;
        public const int Columns = 5;
        public const int Rows = 4;
        // Chartは夜の盤面 朝と夕方の盤面が未設定なら夜の盤面で代用する　Sunも未設定なら月の時計で代用する
        public Sprite Chart, MorningChart, EveningChart, Sun, Focus, Hook, Arrow, Boot, Kelp, Moon;
        public Font Typeface;
        // 基準配置の長さと各障害物の個数を使い、実際のマスは釣り開始時に抽選する
        public int[] Route = { 4, 9, 14, 13, 12, 17, 16, 15, 10, 5 };
        public int[] Boots = { 6, 8 };
        public int[] Seaweed = { 2, 7, 11, 18 };

        /// <summary>指定手の移動先へ入る方向を返す</summary>
        /// <param name="step">始点を0とした移動先の手数</param>
        /// <returns>右と上が正の方向ベクトル</returns>
        /// <example>EntryDirection(1)で最初の矢印を取得する</example>
        public Vector2Int EntryDirection(int step)
        {
            int from = Route[step - 1], to = Route[step];
            return RouteRound.Direction(from, to);
        }

        /// <summary>時間帯に合う盤面の海を返す</summary>
        /// <param name="time">釣りを始めた時点の時間帯</param>
        /// <returns>明け方と昼は朝、夕方は夕方、夜は夜の盤面　未設定の盤面は夜の盤面で代用する</returns>
        /// <example>ChartAt(TimeOfDay.Evening)で夕日の盤面を取得する</example>
        public Sprite ChartAt(TimeOfDay time)
        {
            var chart = time switch
            {
                TimeOfDay.Day or TimeOfDay.Dawn => MorningChart,
                TimeOfDay.Evening => EveningChart,
                _ => Chart,
            };
            return chart ? chart : Chart;
        }

        /// <summary>時間帯に合う残り時間の時計を返す</summary>
        /// <param name="time">釣りを始めた時点の時間帯</param>
        /// <returns>夜は月、明け方・昼・夕方は太陽　太陽が未設定なら月</returns>
        /// <example>ClockAt(TimeOfDay.Day)で太陽の時計を取得する</example>
        public Sprite ClockAt(TimeOfDay time) => time != TimeOfDay.Night && Sun ? Sun : Moon;

        /// <summary>素材と全マスを確認し、最後までたどれる配置か返す</summary>
        /// <returns>各素材があり、経路が連続し、障害物と重複しなければtrue</returns>
        /// <example>抽選候補の検証時に呼ぶ</example>
        public bool IsPlayable()
        {
            if (!Chart || !Focus || !Hook || !Arrow || !Boot || !Kelp || !Moon || !Typeface ||
                Route == null || Route.Length < 2 || Boots == null || Seaweed == null) return false;

            int occupied = 0;
            foreach (var group in new[] { Route, Boots, Seaweed })
            {
                foreach (int cell in group)
                {
                    if ((uint)cell >= Columns * Rows || (occupied & (1 << cell)) != 0) return false;
                    occupied |= 1 << cell;
                }
            }

            for (int i = 1; i < Route.Length; i++)
                if (EntryDirection(i).sqrMagnitude != 1) return false;
            return true;
        }
    }
}
