
using Controller;
using Dialogue;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace LifetimeScopes
{
    /// <summary>本編用の会話UI、主人公、呼び出し対象を一組として登録する</summary>
    public sealed class GameplayDialogueLifetimeScope : LifetimeScope
    {
        [SerializeField] private DialogueUIView _dialogueView;
        [SerializeField] private PlayerInputReader _playerInputReader;

        [SerializeField, Tooltip("設定した場合、シーン開始時に自動再生する会話")]
        private DialogueData _startupDialogue;

        [SerializeField, Tooltip("敵に捕まってCampStageへ戻ったときの独り言")]
        private DialogueData _captureReturnDialogue;
        [SerializeField, Tooltip("ノルマ失敗からCampStageへ戻ったときの主人公の台詞")]
        private DialogueData _retryReturnDialogue;

        [SerializeField]
        private DialogueTrigger[] _triggers =
            System.Array.Empty<DialogueTrigger>();
        [SerializeField] private SceneLoadServices.SceneTransitionTrigger[] _morningGatedExits =
            System.Array.Empty<SceneLoadServices.SceneTransitionTrigger>();
        [SerializeField] private DialogueData _morningReminder;

        [SerializeField] private RadioTalkingAnimation _radioTalkingAnimation;

        [SerializeField, Tooltip("開始時の会話で使用するラジオ用カメラ切り替え")]
        private CameraZoom _startupCamera;

        [Header("Tutorial")]
        [SerializeField, Tooltip("操作案内を制御するTutorialGuideController")]
        private TutorialGuideController _tutorialGuideController;

        protected override void Configure(IContainerBuilder builder)
        {
            builder.RegisterDialogue(_dialogueView, _radioTalkingAnimation);
            builder.RegisterComponent(_playerInputReader);

            builder.Register<GameplayDialogueController>(Lifetime.Scoped);

            // 操作案内のControllerを登録
            if (_tutorialGuideController != null)
            {
                builder.RegisterComponent(_tutorialGuideController);
            }

            // 自動再生は呼び出し側に置き、会話単体のサービスから分離する
            if (_startupDialogue != null)
            {
                builder.RegisterInstance(_startupDialogue);
                builder.RegisterInstance(
                    new CaptureReturnDialogue(_captureReturnDialogue));
                builder.RegisterInstance(new RetryReturnDialogue(_retryReturnDialogue));

                builder.RegisterEntryPoint<GameplayDialogueStartup>()
                    .WithParameter(typeof(CameraZoom), (object)_startupCamera);
            }

            // 配置した対象を同じ会話サービスへ接続する
            builder.RegisterBuildCallback(container =>
            {
                foreach (var trigger in _triggers)
                {
                    if (trigger != null)
                        container.Inject(trigger);
                }
                if (_radioTalkingAnimation != null)
                    _radioTalkingAnimation.ConfigureSignal(_playerInputReader.transform, HasRadioEvent);

                if (_morningGatedExits.Length > 0)
                {
                    var tutorialController = container.Resolve<TutorialController>();
                    var dayStart = container.Resolve<Controller.DayStartController>();
                    var dialogue = container.Resolve<GameplayDialogueController>();
                    foreach (var exit in _morningGatedExits)
                        if (exit != null) exit.ConfigureRadioGate(tutorialController, dayStart, dialogue, _morningReminder);
                }
            });
        }

        /// <summary>登録された会話対象に未消化のイベントが残っているか確認する</summary>
        /// <returns>再生可能なイベントが一つでもあればtrue</returns>
        private bool HasRadioEvent()
        {
            foreach (var trigger in _triggers)
                if (trigger != null && trigger.HasAvailableEvent) return true;
            return false;
        }

    }
}
