using System.Collections.Generic;
using UnityEngine;

namespace _Project.Scripts.Data.Fish
{
    public static class FishSpawnLottery
    {
        /// <summary>通常魚の出現頻度を保ち、希少な魚ほど掟による補正を強くする</summary>
        /// <param name="fish">抽選対象</param>
        /// <param name="rarity">最高ランクの重み倍率</param>
        /// <returns>ランクに応じた抽選の重み</returns>
        /// <example>Weight(fish, 1f)で元の重みが得られる</example>
        public static int Weight(FishDefinition fish, float rarity) =>
            Mathf.RoundToInt(fish.SpawnWeight * Mathf.Lerp(1f, rarity, (fish.Rank - 1) / 4f));

        /// <summary>絞り込み済みの魚候補から出現重みで1匹を抽選する</summary>
        /// <param name="candidates">1件以上の有効な魚候補</param>
        /// <param name="rarity">最高ランクの重み倍率</param>
        /// <returns>選ばれた魚の一覧内の番号</returns>
        /// <example>candidates[DrawIndex(candidates)] で抽選結果を取得する</example>
        public static int DrawIndex(IReadOnlyList<FishDefinition> candidates, float rarity = 1f)
        {
            int total = 0;
            foreach (var fish in candidates)
                total += Weight(fish, rarity);

            int roll = Random.Range(0, total);
            for (int i = 0; i < candidates.Count - 1; i++)
            {
                roll -= Weight(candidates[i], rarity);
                if (roll < 0) return i;
            }
            return candidates.Count - 1;
        }
    }
}
