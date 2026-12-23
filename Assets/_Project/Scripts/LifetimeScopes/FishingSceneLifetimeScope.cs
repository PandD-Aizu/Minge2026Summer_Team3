using _Project.Scripts.Enemy;
using _Project.Scripts.Fishing;
using _Project.Scripts.View;
using Controller;
using Dialogue;
using Enemy;
using FMODUnity;
using MiniGame;
using PauseMenu;
using Presentation;
using Unity.Cinemachine;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace LifetimeScopes
{
    public class FishingSceneLifetimeScope : LifetimeScope
    {
        [SerializeField] private AutoNets.AutoNetAnchorGroup _autoNetAnchors;
        [SerializeField] private PlayerInputReader _playerInputReader;
        [SerializeField] private ShadowFishingActor _shadowFishingPrefab;
        [SerializeField] private RotationMiniGameView _rotationMiniGameView;
        [SerializeField] private GaugeMiniGameView _gaugeMiniGameView;
        [SerializeField] private FishingBiteSettings _fishingBiteSettings;
        [SerializeField] private MiniGameResultView _miniGameResultView;
        [SerializeField] private RotationMiniGameSettings _rotationMiniGameSettings;
        [SerializeField] private DialogueUIView _dialogueView;
        [SerializeField] private FishingMonologuePresenter _fishingMonologuePresenter;
        [SerializeField] private TimeOfDayView _timeOfDayView;
        [SerializeField] private TimeOfDayLightingSettings _timeOfDayLighting = new();
        [SerializeField] private PauseMenuView _pauseMenuView;
        [SerializeField] private Transform _firstFishApproach;
        [SerializeField] private MashingMiniGameView _mashingMiniGameView;
        [SerializeField, Tooltip("初回釣果後に案内するCampStageへのワープ地点")]
        private Transform _firstCatchReturnTarget;
        [SerializeField] private View.NavigationArrowView _navigationView;
        [SerializeField, Tooltip("初回遭遇時に敵へ視点を移す専用Cinemachineカメラ")]
        private CinemachineCamera _firstNightEncounterCamera;
        [SerializeField, Tooltip("初回夜の着水直後に一時停止する海岸の波音")]
        private StudioEventEmitter _shorelineWaves;
        [SerializeField, InspectorName("初回遭遇の振り向き時間")]
        private FirstNightEncounterTiming _firstNightEncounterTiming = new();
        [SerializeField] private FishingDebugTrigger _fishingDebugTrigger;

        protected override void Configure(IContainerBuilder builder)
        {
            // シーン上のViewを登録
            _timeOfDayView.ConfigureLighting(_timeOfDayLighting);
            builder.RegisterComponent(_rotationMiniGameView);
            builder.RegisterComponent(_gaugeMiniGameView);
            builder.RegisterInstance(_fishingBiteSettings);
            builder.RegisterComponent(_miniGameResultView);
            builder.RegisterComponent(_timeOfDayView);
            builder.RegisterComponent(_mashingMiniGameView);

            // CampStageと同じ時計・日付表示を進行データへ接続する
            builder.RegisterComponentInHierarchy<GameTimeView>();
            builder.RegisterDialogue(_dialogueView);
            builder.Register<GameplayDialogueController>(Lifetime.Scoped);

            // 設定用のScriptableObjectを登録
            builder.RegisterInstance(_rotationMiniGameSettings);

            // 子の釣り場Scopeから解決しても、シーン内で同じ実行元と進行管理を共有する
            builder.Register<RotationMiniGameController>(Lifetime.Singleton)
                .AsSelf()
                .As<IMiniGameController>();
            builder.Register<GaugeMiniGameController>(Lifetime.Singleton).AsSelf().As<IMiniGameController>();
            builder.Register<RouteMiniGameController>(Lifetime.Singleton).As<IMiniGameController>();
            builder.Register<RippleMiniGameController>(Lifetime.Singleton).As<IMiniGameController>();
            builder.Register<MiniGameRegistry>(Lifetime.Singleton);
            builder.Register<MiniGameSelector>(Lifetime.Singleton);
            builder.Register<FishingBiteController>(Lifetime.Singleton);
            builder.RegisterEntryPoint<SeabirdFlight>().AsSelf();
            builder.RegisterEntryPoint<FishScoopPresenter>();
            builder.Register<FishingFlowPresenter>(Lifetime.Singleton);
            builder.Register<MashingMiniGame>(Lifetime.Singleton).AsSelf().As<IMiniGameController>();

            // ミニゲーム全体の進行と結果表示を登録
            builder.Register<MiniGameResultPresenter>(Lifetime.Singleton);
            builder.Register<MiniGameFlowPresenter>(Lifetime.Singleton);

            // テスト用
            //builder.RegisterEntryPoint<RotationMiniGameTestEntryPoint>();

            // 入力の受付
            builder.RegisterComponent(_playerInputReader);
            if (_shadowFishingPrefab != null)
                builder.RegisterEntryPoint<ShadowFishingPresenter>()
                    .WithParameter(typeof(ShadowFishingActor), (object)_shadowFishingPrefab);
            builder.RegisterEntryPoint<InventoryData.FishLampPresenter>();

            // 網を設置する釣り場だけで入力と表示を購読する
            if (_autoNetAnchors != null)
            {
                builder.RegisterComponent(_autoNetAnchors);
                builder.RegisterEntryPoint<AutoNets.AutoNetPresenter>();
            }

            // 初回夜に決めた掟を再到着後もルール画面から確認できるよう登録する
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

            // 初回の魚へ、キャンプと同じ縦横の経路と光の粒で案内する
            if (_firstFishApproach != null && _navigationView != null)
            {
                builder.RegisterComponent(_navigationView);
                Vector3? returnPosition = _firstCatchReturnTarget != null ? _firstCatchReturnTarget.position : null;
                builder.RegisterInstance(new NavigationArrowServices.NavigationArrowService(
                    _playerInputReader.transform, _firstFishApproach.position, guideFirstFish: true,
                    firstCatchReturnPosition: returnPosition));
                builder.RegisterEntryPoint<NavigationArrowPresenter>();
            }

            // 敵の判断は通常のC#クラスで行い、Scene上の表示、移動、判定を渡す
            builder.RegisterComponentInHierarchy<PlayerMovement>().As<IPlayerPosition>();
            builder.RegisterComponentInHierarchy<VisionEnemyView>();
            builder.RegisterComponentInHierarchy<VisionEnemyDetectSensor>();
            builder.RegisterComponentInHierarchy<VisionEnemyDeathSensor>();
            builder.RegisterEntryPoint<VisionEnemyController>().AsSelf();
            builder.RegisterEntryPoint<FishingEquipmentHud>();
            builder.RegisterComponentInHierarchy<VisionEnemyNavigator>();

            // GameOverの演出関連
            builder.RegisterComponentInHierarchy<CameraShaker>();
            builder.RegisterComponentInHierarchy<GameOverCameraView>();
            builder.RegisterComponent(_firstNightEncounterCamera);
            builder.RegisterComponentInHierarchy<CinemachineBrain>();
            builder.Register<FirstNightEncounterPresentation>(Lifetime.Scoped);
            builder.RegisterInstance(_firstNightEncounterTiming);
            builder.Register<FirstNightEncounterSequence>(Lifetime.Scoped)
                .WithParameter(typeof(StudioEventEmitter), (object)_shorelineWaves);
            builder.RegisterEntryPoint<GameOverPresenter>();


            // 釣り場への到着をチュートリアルへ通知する
            builder.RegisterEntryPoint<TutorialFishingStageEntryPoint>();
            builder.RegisterEntryPoint<TimeOfDayPresenter>();

            if (_pauseMenuView != null)
            {
                builder.RegisterComponent(_pauseMenuView);
                builder.RegisterEntryPoint<PauseMenuPresenter>();
            }

            // シーンに置いた独り言Presenterへ会話と進行を注入する
            builder.RegisterBuildCallback(container => container.Inject(_fishingMonologuePresenter));

            // テスト用
            if (_fishingDebugTrigger != null)
            {
                builder.RegisterComponent(_fishingDebugTrigger);
            }
        }

        /// <summary>現在のFishingStageに配置された掟画面を取得する</summary>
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

        /// <summary>現在のFishingStageに配置された掟Managerを取得する</summary>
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

        /// <summary>現在のFishingStageにある掟選択専用パネルを取得する</summary>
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
