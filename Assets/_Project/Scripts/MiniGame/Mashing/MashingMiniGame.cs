
using System;
using System.Threading;
using _Project.Scripts.Data.Enum;
using _Project.Scripts.Data.Fish;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace MiniGame
{
    public sealed class MashingMiniGame : IMiniGameController
    {
        private readonly MashingMiniGameView _view;
        private readonly PlayerInputAction _input;

        public MiniGameType GameType => MiniGameType.Mashing;

        public MashingMiniGame(
            MashingMiniGameView view,
            PlayerInputAction input)
        {
            _view = view;
            _input = input;
        }

        public bool CanPlay(MiniGameSettings settings)
        {
            return settings is MashingMiniGameSettings;
        }

        public async UniTask<MiniGameResult> PlayAsync(
            MiniGameSettings settings,
            FishDefinition fish,
            CancellationToken cancellation)
        {
            if (settings is not MashingMiniGameSettings mashing)
                throw new ArgumentException(nameof(settings));

            cancellation.ThrowIfCancellationRequested();

            var model = new MashingMiniGameModel(
                mashing.RequiredCount);

            var jGate = new MiniGameInputGate();
            var fGate = new MiniGameInputGate();

            try
            {
                _view.Show();
                _view.Render(model);

                while (!model.IsFinished)
                {
                    cancellation.ThrowIfCancellationRequested();

                    await UniTask.Yield(
                        PlayerLoopTiming.Update,
                        cancellation);

                    bool jPressed = jGate.Sample(
                        _input.MiniGame.Stop.IsPressed());

                    bool fPressed = fGate.Sample(
                        _input.MiniGame.PressF.IsPressed());

                    // 今回のフレームで正解入力があったか
                    bool correctInput = false;

                    // 同時押しは入力として扱わない
                    if (jPressed && !fPressed)
                    {
                        correctInput = model.TryInput(
                            MashingMiniGameModel.InputKey.J);
                    }
                    else if (fPressed && !jPressed)
                    {
                        correctInput = model.TryInput(
                            MashingMiniGameModel.InputKey.F);
                    }

                    // 正解入力時は黄色のボタン画像を表示
                    _view.Render(model, correctInput);
                }

                return model.Result;
            }
            finally
            {
                if (_view != null)
                    _view.Hide();
            }
        }
    }
}
