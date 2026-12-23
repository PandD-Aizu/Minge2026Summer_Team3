
using System;
using Controller;
using Cysharp.Threading.Tasks;
using Dialogue;
using R3;
using SceneLoadServices;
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

        [SerializeField, Tooltip("初回夜の襲撃からCampStageへ戻った直後の独り言")]
        private DialogueData _firstNightReturnDialogue;

        [SerializeField, Tooltip("初回の上位存在遭遇から帰還した後にラジオで再生する報告会話")]
        private DialogueData _firstNightEncounterReportDialogue;

        [SerializeField, Tooltip("初回夜の準備後に再出発を促すラジオ会話")]
        private DialogueData _nightDepartureDialogue;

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

        [SerializeField, Tooltip("魚を売った後のラジオ報告まで閉じる釣り場への出口")]
        private SceneTransitionTrigger[] _fishingExits = Array.Empty<SceneTransitionTrigger>();

        [SerializeField, Tooltip("ラジオ報告前に出口に触れたときの独り言")]
        private DialogueData _fishingExitBlockedDialogue;

        private IDisposable _fishingExitSubscription;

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

            // 掟選択中の入力を管理する既存ルール画面をシーン内から登録する
            var rulePanel = FindRuleListPanel();
            var ruleManager = FindRuleManager();
            if (ruleManager != null)
            {
                builder.RegisterComponent(ruleManager);

                if (rulePanel != null)
                {
                    rulePanel.BindRuleManager(ruleManager);
                    builder.RegisterBuildCallback(container => rulePanel.BindWeeklyRules(container.Resolve<WeeklyRuleService>()));
                }

                var selectionPanel = FindTutorialRuleSelectionPanel();
                if (selectionPanel != null)
                {
                    builder.RegisterComponent(selectionPanel);
                    builder.RegisterEntryPoint<TutorialNightRuleSelectionPresenter>();
                }
            }

            // 自動再生は呼び出し側に置き、会話単体のサービスから分離する
            if (_startupDialogue != null)
            {
                builder.RegisterInstance(_startupDialogue);
                builder.RegisterInstance(
                    new CaptureReturnDialogue(_captureReturnDialogue));
                builder.RegisterInstance(new RetryReturnDialogue(_retryReturnDialogue));

                builder.RegisterEntryPoint<GameplayDialogueStartup>()
                    .WithParameter("firstNightReturnDialogue", (object)_firstNightReturnDialogue)
                    .WithParameter(typeof(CameraZoom), (object)_startupCamera);
            }

            // 配置した対象を同じ会話サービスへ接続する
            builder.RegisterBuildCallback(container =>
            {
                foreach (var trigger in _triggers)
                {
                    if (trigger != null)
                    {
                        container.Inject(trigger);
                        trigger.AppendTutorialEvent(TutorialStep.FirstNightEncounterReturned,
                            _firstNightEncounterReportDialogue, true);
                        trigger.AppendTutorialEvent(TutorialStep.TalkToRadioAfterFirstNightPreparation,
                            _nightDepartureDialogue, true);
                    }
                }
                if (_radioTalkingAnimation != null)
                    _radioTalkingAnimation.ConfigureSignal(_playerInputReader.transform, HasRadioEvent);

                ConnectFishingExits(container);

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

        /// <summary>魚の売却後からラジオ会話終了まで出口を閉じ、接触時に案内を表示する</summary>
        /// <param name="container">Campの会話と共通のチュートリアル進行を解決するコンテナ</param>
        /// <example>Campの会話Scopeの構築直後に呼ぶ</example>
        private void ConnectFishingExits(IObjectResolver container)
        {
            if (_fishingExits.Length == 0) return;

            var dialogue = container.Resolve<GameplayDialogueController>();
            var tutorial = container.Resolve<TutorialController>();
            foreach (var exit in _fishingExits)
            {
                if (exit == null) continue;
                exit.ConfigureAccessBlock(() => dialogue.PlayAsync(_fishingExitBlockedDialogue, destroyCancellationToken).Forget());
            }

            UpdateFishingExitAccess(tutorial.CurrentStep);
            _fishingExitSubscription = tutorial.OnStepChanged.Subscribe(UpdateFishingExitAccess);
        }

        /// <summary>売却後のラジオ会話を待っている段階だけ釣り場への出口を閉じる</summary>
        /// <param name="step">現在のチュートリアル段階</param>
        private void UpdateFishingExitAccess(TutorialStep step)
        {
            foreach (var exit in _fishingExits)
                if (exit != null) exit.SetAccessBlocked(step == TutorialStep.TalkToRadioBeforeFirstExchange
                    || step == TutorialStep.TalkToRadioAfterFirstExchange
                    || step == TutorialStep.TalkToRadioAfterFirstNightPreparation
                    || step == TutorialStep.TalkToRadioAfterNightFishing);
        }

        /// <summary>Campから移動するときに出口の進行購読を解除する</summary>
        protected override void OnDestroy()
        {
            _fishingExitSubscription?.Dispose();
            base.OnDestroy();
        }

        /// <summary>登録された会話対象に未消化のイベントが残っているか確認する</summary>
        /// <returns>再生可能なイベントが一つでもあればtrue</returns>
        private bool HasRadioEvent()
        {
            foreach (var trigger in _triggers)
                if (trigger != null && trigger.HasAvailableEvent) return true;
            return false;
        }

        /// <summary>現在のCampStageに配置された掟画面を取得する</summary>
        /// <returns>見つかったRuleListPanel、配置されていない場合はnull</returns>
        /// <example>Configureで同じシーンの画面をDIへ登録する</example>
        private RuleListPanel FindRuleListPanel()
        {
            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                var panel = root.GetComponentInChildren<RuleListPanel>(true);
                if (panel != null) return panel;
            }

            return null;
        }

        /// <summary>現在のCampStageに配置された掟Managerを取得する</summary>
        /// <returns>見つかったRuleManager、配置されていない場合はnull</returns>
        /// <example>Configureで掟画面とPresenterへ同じManagerを登録する</example>
        private RuleManager FindRuleManager()
        {
            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                var manager = root.GetComponentInChildren<RuleManager>(true);
                if (manager != null) return manager;
            }

            return null;
        }

        /// <summary>現在のCampStageにある掟選択専用パネルを取得する</summary>
        /// <returns>見つかった専用パネル、配置されていない場合はnull</returns>
        /// <example>Configureで掟選択Presenterへ登録する</example>
        private TutorialRuleSelectionPanel FindTutorialRuleSelectionPanel()
        {
            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                var panel = root.GetComponentInChildren<TutorialRuleSelectionPanel>(true);
                if (panel != null) return panel;
            }

            return null;
        }

    }
}
