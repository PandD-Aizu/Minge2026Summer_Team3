using System.Collections.Generic;
using UnityEngine;

namespace _Project.Scripts.Data.Fish
{
    public static class FishSpawnLottery
    {
        /// <summary>絞り込み済みの魚候補から出現重みで1匹を抽選する</summary>
        /// <param name="candidates">1件以上の有効な魚候補</param>
        /// <returns>選ばれた魚の一覧内の番号</returns>
        /// <example>candidates[DrawIndex(candidates)] で抽選結果を取得する</example>
        public static int DrawIndex(IReadOnlyList<FishDefinition> candidates)
        {
            int total = 0;
            foreach (var fish in candidates)
                total += fish.SpawnWeight;

            int roll = Random.Range(0, total);
            for (int i = 0; i < candidates.Count - 1; i++)
            {
                roll -= candidates[i].SpawnWeight;
                if (roll < 0) return i;
            }
            return candidates.Count - 1;
        }
    }
}
