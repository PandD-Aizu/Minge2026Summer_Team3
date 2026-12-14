
using System.Threading;
using _Project.Scripts.Core;
using Controller;
using Cysharp.Threading.Tasks;
using GameOver;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace Dialogue
{
    public sealed class CaptureReturnDialogue
    {
        public DialogueData Data { get; }

        public CaptureReturnDialogue(DialogueData data) => Data = data;
    }

    public sealed class GameplayDialogueStartup : IAsyncStartable
    {
        private readonly GameplayDialogueController _controller;
        private readonly DialogueData _dialogue;
        private readonly CaptureReturnDialogue _captureReturnDialogue;
        private readonly DialogueData _firstNightReturnDialogue;
        private readonly GameProgress _progress;
        private readonly GameOverView _fade;
        private readonly CameraZoom _cameraZoom;
        private readonly TutorialController _tutorialController;
        private readonly TutorialGuideController _tutorialGuideController;

        public GameplayDialogueStartup(
            GameplayDialogueController controller,
            DialogueData dialogue,
            CaptureReturnDialogue captureReturnDialogue,
            DialogueData firstNightReturnDialogue,
            GameProgress progress,
            GameOverView fade,
            CameraZoom cameraZoom,
            TutorialController tutorialController,
            IObjectResolver resolver)
        {
            _controller = controller;
            _dialogue = dialogue;
            _captureReturnDialogue = captureReturnDialogue;
            _firstNightReturnDialogue = firstNightReturnDialogue;
            _progress = progress;
            _fade = fade;
            _cameraZoom = cameraZoom;
            _tutorialController = tutorialController;
            // 操作案内を配置しない通常シーンでは未登録を許容する
            resolver.TryResolve(out _tutorialGuideController);
        }

        public async UniTask StartAsync(
            CancellationToken cancellation = default)
        {
            var returningFromCapture = _progress.ConsumeCaptureReturn();
            var returningFromFirstNight = returningFromCapture &&
                (_tutorialController.CurrentStep == TutorialStep.FirstNightEncounterReturned ||
                 _tutorialController.CurrentStep == TutorialStep.RetreatFromFirstNightEncounter);

            if (returningFromCapture && !returningFromFirstNight)
                await _fade.FadeToWhiteAsync(cancellation);

            // 初回遭遇からの帰還時は、ラジオでの報告をプレイヤー操作で始める
            if (!returningFromCapture &&
                _tutorialController.CurrentStep == TutorialStep.FirstNightEncounterReturned)
            {
                return;
            }

            var dialogue = returningFromFirstNight ? _firstNightReturnDialogue : returningFromCapture
                ? _captureReturnDialogue.Data
                : _dialogue;

            if (dialogue == null)
            {
                if (returningFromFirstNight)
                    await _fade.FadeToWhiteAsync(cancellation);

                Debug.LogWarning("再生するDialogueDataが未設定です");
                return;
            }

            var zoomStarted = false;
            DialogueResult result;

            try
            {
                result = await _controller.PlayAsync(
                    dialogue,
                    cancellation,
                    () =>
                    {
                        if (returningFromCapture ||
                            _cameraZoom == null ||
                            !_cameraZoom.isActiveAndEnabled)
                        {
                            return;
                        }

                        zoomStarted = true;
                        _cameraZoom.SetZoom(true);
                    },
                    // 明転から独り言まで入力をまとめて止め、ラジオ会話への割り込みを防ぐ
                    beforeStarted: returningFromFirstNight ? _fade.FadeToWhiteAsync : null);

                if (result == DialogueResult.Rejected)
                {
                    if (returningFromFirstNight)
                        await _fade.FadeToWhiteAsync(cancellation);

                    Debug.LogWarning(
                        "シーン開始時の会話を再生できませんでした");
                }
            }
            finally
            {
                if (zoomStarted && _cameraZoom != null)
                {
                    _cameraZoom.SetZoom(false);
                }
            }

            // 初回到着時の会話終了後に操作案内を開始する
            if (!returningFromCapture &&
                (result == DialogueResult.Completed ||
                 result == DialogueResult.Skipped) &&
                _tutorialController.CurrentStep == TutorialStep.TalkToRadioFirst)
            {
                _tutorialGuideController?.BeginGuide();
            }
        }
    }
}
