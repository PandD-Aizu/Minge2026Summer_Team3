using System;
using System.Threading;
using _Project.Scripts.Data.Enum;
using _Project.Scripts.Data.Fish;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace MiniGame
{
    public sealed class RippleMiniGameController : IMiniGameController
    {
        private readonly PlayerInputAction _input;
        private readonly Upgrades.UpgradeService _upgrades;
        public MiniGameType GameType => MiniGameType.Ripple;

        /// <summary>釣りに使用する入力と釣り道具の強化を共有する</summary>
        /// <param name="input">釣りフローが切り替える入力マップ</param>
        /// <param name="upgrades">現在の釣り道具の強化　nullなら未強化として扱う</param>
        /// <example>FishingSceneLifetimeScopeから登録する</example>
        public RippleMiniGameController(PlayerInputAction input, Upgrades.UpgradeService upgrades)
        {
            _input = input;
            _upgrades = upgrades;
        }

        /// <inheritdoc />
        public bool CanPlay(MiniGameSettings settings) => settings is RippleMiniGameSettings ripple && ripple.IsPlayable;

        /// <inheritdoc />
        public UniTask<MiniGameResult> PlayAsync(MiniGameSettings settings, FishDefinition fish, CancellationToken cancellation)
            => PlayWithDifficultyAsync(settings, fish, fish.Difficulty, cancellation);

        /// <summary>指定難易度で波紋合わせを開始する</summary>
        /// <param name="settings">波紋設定</param><param name="fish">対象魚</param>
        /// <param name="difficulty">円の個数の難易度</param><param name="cancellation">中断トークン</param>
        /// <returns>一戦の成績</returns><example>専用戦ではHardを渡す</example>
        public async UniTask<MiniGameResult> PlayWithDifficultyAsync(MiniGameSettings settings, FishDefinition fish,
            _Project.Scripts.MiniGame.Difficulty difficulty, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!CanPlay(settings)) throw new ArgumentException("波紋の半径、時間、書体を確認する", nameof(settings));
            var ripple = (RippleMiniGameSettings)settings;
            var root = new GameObject("波紋合わせ", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            try
            {
                var round = new RippleRound(ripple, difficulty, _upgrades?.FishingGainMultiplier ?? 1);
                var view = RippleMiniGameView.Open(root, ripple, round);
                var gate = new MiniGameInputGate();
                var stop = _input.MiniGame.Stop;
                gate.Sample(stop.IsPressed());
                float elapsed = 0;

                // ウキが一定の間隔で3回沈んでから波紋が動き出す　この間の押下は判定せず捨てる
                for (float cue = 0; cue < RippleRound.CueSeconds;)
                {
                    await UniTask.NextFrame(cancellationToken: cancellation);
                    if (Time.timeScale <= 0 || Time.deltaTime <= 0 || !_input.MiniGame.enabled)
                    {
                        gate = null;
                        continue;
                    }
                    if (gate == null) gate = new MiniGameInputGate();
                    gate.Sample(stop.IsPressed());
                    cue += Time.deltaTime;
                    view.Cue(Mathf.Clamp01(cue / RippleRound.CueSeconds));
                }

                // 入力時には直前に表示した波紋を判定してから時間を進める
                while (!round.Finished)
                {
                    await UniTask.NextFrame(cancellationToken: cancellation);
                    if (Time.timeScale <= 0 || Time.deltaTime <= 0 || !_input.MiniGame.enabled)
                    {
                        gate = null;
                        continue;
                    }
                    if (gate == null) gate = new MiniGameInputGate();
                    if (gate.Sample(stop.IsPressed()))
                    {
                        round.Press(view.Radius);
                        if (!round.Finished)
                        {
                            // 次の円は縁から開始し、入力ゲートはキーが離されるまで維持する
                            elapsed = 0;
                            view.ShowCount();
                            view.Draw(1);
                        }
                        continue;
                    }

                    elapsed += Time.deltaTime;
                    view.Draw(round.RadiusAt(elapsed));
                    if (view.Radius <= 0) round.Press(0);
                }

                // 停止位置を残し、成功時だけ中心から白い波しぶきを広げる
                for (float t = 0; t < .32f; t += Time.deltaTime)
                {
                    view.Feedback(round.Result, t / .32f);
                    await UniTask.NextFrame(cancellationToken: cancellation);
                }
                return round.Result;
            }
            finally
            {
                if (root) { root.SetActive(false); UnityEngine.Object.Destroy(root); }
            }
        }
    }
}
