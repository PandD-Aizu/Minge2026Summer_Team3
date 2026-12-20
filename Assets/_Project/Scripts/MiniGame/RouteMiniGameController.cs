using System;
using System.Threading;
using _Project.Scripts.Core;
using _Project.Scripts.Data.Enum;
using _Project.Scripts.Data.Fish;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace MiniGame
{
    /// <summary>移動先の矢印と押下を照合して釣果を返す</summary>
    public sealed class RouteMiniGameController : IMiniGameController
    {
        private readonly PlayerInputAction _input;
        private readonly Upgrades.UpgradeService _upgrades;
        private readonly GameProgress _progress;
        public MiniGameType GameType => MiniGameType.TidalRoute;

        /// <summary>釣りフローが切り替える入力マップを受け取る</summary>
        /// <param name="input">共有入力</param>
        /// <param name="upgrades">現在の釣り道具の強化</param>
        /// <param name="progress">盤面の海を選ぶための現在の時間帯　nullなら夜の盤面を使う</param>
        /// <example>FishingSceneLifetimeScopeで登録する</example>
        public RouteMiniGameController(PlayerInputAction input, Upgrades.UpgradeService upgrades, GameProgress progress)
        {
            _input = input;
            _upgrades = upgrades;
            _progress = progress;
        }

        /// <inheritdoc />
        public bool CanPlay(MiniGameSettings settings) => settings is RouteMiniGameSettings route && route.IsPlayable();

        /// <inheritdoc />
        public UniTask<MiniGameResult> PlayAsync(MiniGameSettings settings, FishDefinition fish, CancellationToken cancellation)
            => PlayWithDifficultyAsync(settings, fish, fish.Difficulty, cancellation);

        /// <summary>指定難易度で潮路を開始する</summary>
        /// <param name="settings">海図設定</param><param name="fish">対象魚</param>
        /// <param name="difficulty">逃走数と時間の難易度</param><param name="cancellation">中断トークン</param>
        /// <returns>一戦の成績</returns><example>専用戦ではHardを渡す</example>
        public async UniTask<MiniGameResult> PlayWithDifficultyAsync(MiniGameSettings settings, FishDefinition fish,
            _Project.Scripts.MiniGame.Difficulty difficulty, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!CanPlay(settings)) throw new ArgumentException("海図の設定を確認する", nameof(settings));
            var chart = (RouteMiniGameSettings)settings;
            var screen = new GameObject("潮路の釣り", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            try
            {
                var view = screen.AddComponent<RouteMiniGameView>();
                var round = new RouteRound(chart, difficulty, _upgrades.FishingGainMultiplier);
                view.Open(chart, fish, round, _progress?.CurrentTimeOfDay ?? TimeOfDay.Night);
                int openFrame = Time.frameCount;

                // 開始に使った入力は捨て、新しいキー押下だけを一手として扱う
                while (!round.Caught)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, cancellation);
                    if (Time.deltaTime <= 0 || !_input.MiniGame.enabled || Time.frameCount == openFrame) continue;
                    round.Tick(Time.deltaTime);
                    view.ShowTime(round);
                    if (round.Remaining <= 0)
                    {
                        view.ShowTimeout();
                        await UniTask.Delay(550, cancellationToken: cancellation);
                        return MiniGameResult.Miss;
                    }

                    var direction = ReadPress(Keyboard.current);
                    if (direction == Vector2Int.zero) continue;
                    int oldGoal = round.Goal;
                    if (!round.Press(direction))
                    {
                        view.ShowMistake();
                        continue;
                    }
                    view.Advance(round, oldGoal);
                }

                // 最後の針の移動を見せてから共通の結果画面へ渡す
                await UniTask.Delay(440, cancellationToken: cancellation);
                return round.Perfect ? MiniGameResult.Great : MiniGameResult.Good;
            }
            finally
            {
                if (screen != null)
                {
                    screen.SetActive(false);
                    UnityEngine.Object.Destroy(screen);
                }
            }
        }

        /// <summary>このフレームで押された矢印キーを読む</summary>
        /// <param name="keyboard">現在のキーボード</param>
        /// <returns>入力方向、無入力と同時押しはゼロ</returns>
        /// <example>入力更新後にReadPress(Keyboard.current)で取得する</example>
        private static Vector2Int ReadPress(Keyboard keyboard)
        {
            if (keyboard == null) return Vector2Int.zero;
            int x = (keyboard.rightArrowKey.wasPressedThisFrame ? 1 : 0) - (keyboard.leftArrowKey.wasPressedThisFrame ? 1 : 0);
            int y = (keyboard.upArrowKey.wasPressedThisFrame ? 1 : 0) - (keyboard.downArrowKey.wasPressedThisFrame ? 1 : 0);
            if ((keyboard.leftArrowKey.wasPressedThisFrame && keyboard.rightArrowKey.wasPressedThisFrame) ||
                (keyboard.upArrowKey.wasPressedThisFrame && keyboard.downArrowKey.wasPressedThisFrame) ||
                (x != 0 && y != 0)) return Vector2Int.zero;
            return new Vector2Int(x, y);
        }
    }
}
