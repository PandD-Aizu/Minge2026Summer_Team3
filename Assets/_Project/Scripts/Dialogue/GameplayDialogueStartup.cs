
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

    /// <summary>ノルマ失敗からキャンプへ戻ったときの主人公の台詞</summary>
    public sealed class RetryReturnDialogue
    {
        public DialogueData Data { get; }

        /// <summary>シーンに設定された、再挑戦用の一度きりの帰還会話を受け取る</summary>
        /// <param name="data">主人公の「.........」を持つ会話アセット</param>
        /// <example>GameplayDialogueLifetimeScopeで登録する</example>
        public RetryReturnDialogue(DialogueData data) => Data = data;
    }

    public sealed class GameplayDialogueStartup : IAsyncStartable
    {
        private readonly GameplayDialogueController _controller;
        private readonly DialogueData _dialogue;
        private readonly CaptureReturnDialogue _captureReturnDialogue;
        private readonly DialogueData _firstNightReturnDialogue;
        private readonly RetryReturnDialogue _retryReturnDialogue;
        private readonly Input.MenuInputService _menu;
        private readonly GameProgress _progress;
        private readonly GameOverView _fade;
        private readonly CameraZoom _cameraZoom;
        private readonly TutorialController _tutorialController;
        private readonly TutorialGuideController _tutorialGuideController;

        /// <summary>通常の到着・捕獲からの帰還・ノルマ失敗からの帰還を同じ会話UIへ接続する</summary>
        /// <param name="controller">会話中の操作と時計停止</param>
        /// <param name="dialogue">通常到着の会話</param>
        /// <param name="captureReturnDialogue">上位存在からの帰還会話</param>
        /// <param name="firstNightReturnDialogue">初回夜の遭遇からの帰還会話</param>
        /// <param name="retryReturnDialogue">ノルマ失敗からの帰還会話</param>
        /// <param name="progress">帰還予約の取り出し先</param>
        /// <param name="fade">帰還後の明転</param>
        /// <param name="cameraZoom">通常到着時のラジオカメラ</param>
        /// <param name="tutorialController">初回案内を開始する段階の判定</param>
        /// <param name="resolver">シーンの任意の案内と共有メニューの取得先</param>
        /// <example>GameplayDialogueLifetimeScopeのIAsyncStartableとして生成する</example>
        public GameplayDialogueStartup(
            GameplayDialogueController controller,
            DialogueData dialogue,
            CaptureReturnDialogue captureReturnDialogue,
            DialogueData firstNightReturnDialogue,
            RetryReturnDialogue retryReturnDialogue,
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
            _retryReturnDialogue = retryReturnDialogue;
            _progress = progress;
            _fade = fade;
            _cameraZoom = cameraZoom;
            _tutorialController = tutorialController;
            // 操作案内を配置しない通常シーンでは未登録を許容する
            resolver.TryResolve(out _tutorialGuideController);
            resolver.TryResolve(out _menu);
        }

        /// <summary>帰還理由に合う会話を一度だけ再生し、再挑戦ではGAME OVERの終了を待つ</summary>
        /// <param name="cancellation">シーン破棄に伴う待機と会話の中断</param>
        /// <returns>到着会話とカメラの後始末が終わるまでの待機</returns>
        /// <example>CampStage生成後にVContainerが呼ぶ</example>
        public async UniTask StartAsync(
            CancellationToken cancellation = default)
        {
            var returningFromCapture = _progress.ConsumeCaptureReturn();
            var returningFromRetry = _progress.ConsumeRetryReturn();
            var returningFromFirstNight = returningFromCapture && !returningFromRetry &&
                (_tutorialController.CurrentStep == TutorialStep.FirstNightEncounterReturned ||
                 _tutorialController.CurrentStep == TutorialStep.RetreatFromFirstNightEncounter);

            // GAME OVER画面がシーン読み込み後に入力所有権を返すまで待つ
            if (returningFromRetry && _menu != null)
                await UniTask.WaitUntil(() => !_menu.IsOpen, cancellationToken: cancellation);

            if (returningFromRetry || (returningFromCapture && !returningFromFirstNight))
                await _fade.FadeToWhiteAsync(cancellation);

            // 初回遭遇からの帰還時は、ラジオでの報告をプレイヤー操作で始める
            if (!returningFromCapture && !returningFromRetry &&
                _tutorialController.CurrentStep == TutorialStep.FirstNightEncounterReturned)
            {
                return;
            }

            var dialogue = returningFromRetry ? _retryReturnDialogue.Data
                : returningFromFirstNight ? _firstNightReturnDialogue : returningFromCapture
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
                        if (returningFromCapture || returningFromRetry ||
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
            if (!returningFromCapture && !returningFromRetry &&
                (result == DialogueResult.Completed ||
                 result == DialogueResult.Skipped) &&
                _tutorialController.CurrentStep == TutorialStep.TalkToRadioFirst)
            {
                _tutorialGuideController?.BeginGuide();
            }
        }
    }
}
