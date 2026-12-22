
using _Project.Scripts.Data.Enum;
using _Project.Scripts.MiniGame;
using UnityEngine;

namespace MiniGame
{
    [CreateAssetMenu(
        fileName = "MashingMiniGameSettings",
        menuName = "Data/MiniGame/Mashing Settings")]
    public sealed class MashingMiniGameSettings : MiniGameSettings
    {
        public override MiniGameType GameType => MiniGameType.Mashing;

        [Header("難易度")]
        public Difficulty Difficulty = Difficulty.Normal;

        [Header("必要入力回数")]
        [Min(1)] public int EasyCount = 15;
        [Min(1)] public int NormalCount = 30;
        [Min(1)] public int HardCount = 50;
        [Min(1)] public int ExpertCount = 75;

        public int RequiredCount => Difficulty switch
        {
            Difficulty.Easy => EasyCount,
            Difficulty.Normal => NormalCount,
            Difficulty.Hard => HardCount,
            Difficulty.Expert => ExpertCount,
            _ => NormalCount
        };

        private void OnValidate()
        {
            EasyCount = Mathf.Max(1, EasyCount);
            NormalCount = Mathf.Max(1, NormalCount);
            HardCount = Mathf.Max(1, HardCount);
            ExpertCount = Mathf.Max(1, ExpertCount);
        }
    }
}
