using System;
using System.Threading;
using Enemy;
using Cysharp.Threading.Tasks;
using R3;
using Unity.Cinemachine;
using UnityEngine;
using VContainer.Unity;

namespace Controller
{
    /// <summary>釣り場シーンへの到着をチュートリアルへ通知する</summary>
    public sealed class TutorialFishingStageEntryPoint : IInitializable
    {
        private readonly TutorialController _tutorialController;

        /// <summary>チュートリアル進行を受け取る</summary>
        /// <param name="tutorialController">到着イベントを進行条件として扱うController</param>
        /// <example>FishingSceneLifetimeScopeから登録する</example>
        public TutorialFishingStageEntryPoint(TutorialController tutorialController)
        {
            _tutorialController = tutorialController;
        }

        /// <summary>釣り場シーンの初期化時に到着を通知する</summary>
        /// <example>昼釣りまたは夜釣りのシーンを開いたときにVContainerが呼ぶ</example>
        public void Initialize()
        {
            _tutorialController.NotifyEnteredFishingStage();
        }
    }

    /// <summary>集荷所シーンへの帰還をチュートリアルへ通知する</summary>
    public sealed class TutorialCollectionReturnEntryPoint : IInitializable
    {
        private readonly TutorialController _tutorialController;

        /// <summary>チュートリアル進行を受け取る</summary>
        /// <param name="tutorialController">帰還イベントと夜への切替を扱うController</param>
        /// <example>集荷所のGameplayDialogueLifetimeScopeから登録する</example>
        public TutorialCollectionReturnEntryPoint(TutorialController tutorialController)
        {
            _tutorialController = tutorialController;
        }

        /// <summary>集荷所シーンの初期化時に帰還を通知する</summary>
        /// <example>集荷所シーンを開いたときにVContainerが呼ぶ</example>
        public void Initialize()
        {
            _tutorialController.NotifyReturnedToCollection();
        }
    }

    /// <summary>敵の初回発見通知をチュートリアルの撤退段階へ接続する</summary>
    public sealed class TutorialUpperBeingEncounterEntryPoint : IInitializable, IDisposable
    {
        private const int InactiveEncounterCameraPriority = -1;
        private const int EncounterCameraPriority = 15;
        private const float PlayerCameraLeadDurationSeconds = 2f;
        private const float EncounterBlendDurationSeconds = 0.55f;
        private const float FocusHoldDurationSeconds = 0.7f;
        private const string PlayerCameraName = "FollowPlayerCamera";

        private readonly VisionEnemyDetectSensor _detectSensor;
        private readonly TutorialController _tutorialController;
        private readonly PlayerInputReader _inputReader;
        private readonly CinemachineCamera _encounterCamera;
        private readonly CinemachineBrain _cameraBrain;
        private readonly CancellationTokenSource _lifetimeCancellation = new();
        private IDisposable _encounterSubscription;
        private IDisposable _cameraInputBlock;
        private CinemachineBlenderSettings _temporaryBlends;
        private CinemachineBlenderSettings _originalBlends;
        private PrioritySettings _originalPriority;
        private bool _cameraStateCaptured;
        private bool _sequenceRunning;
        private bool _disposed;

        /// <summary>敵の発見、進行段階、遭遇カメラと入力制限を受け取る</summary>
        /// <param name="detectSensor">プレイヤー発見を通知する敵Sensor</param>
        /// <param name="tutorialController">初回遭遇と撤退を管理するController</param>
        /// <param name="inputReader">カメラ演出中のゲーム入力を一時停止するReader</param>
        /// <param name="encounterCamera">敵を画面に映す専用Cinemachineカメラ</param>
        /// <param name="cameraBrain">専用カメラと通常カメラの遷移を合成するBrain</param>
        /// <example>FishingSceneLifetimeScopeから登録する</example>
        public TutorialUpperBeingEncounterEntryPoint(
            VisionEnemyDetectSensor detectSensor,
            TutorialController tutorialController,
            PlayerInputReader inputReader,
            CinemachineCamera encounterCamera,
            CinemachineBrain cameraBrain)
        {
            _detectSensor = detectSensor;
            _tutorialController = tutorialController;
            _inputReader = inputReader;
            _encounterCamera = encounterCamera;
            _cameraBrain = cameraBrain;
        }

        /// <summary>敵の初回発見を購読し、範囲内で始まった場合も同じ処理へつなぐ</summary>
        /// <example>FishingSceneLifetimeScopeの初期化時にVContainerが呼ぶ</example>
        public void Initialize()
        {
            if (_disposed) return;

            _encounterSubscription = _detectSensor.DetectCollisionEnter
                .Subscribe(_ => HandleEncounterDetected());

            if (_detectSensor.PlayerInside) HandleEncounterDetected();
        }

        /// <summary>敵発見と進行段階を確認し、初回だけカメラ演出を始める</summary>
        /// <example>敵の検知イベント、または検知範囲内でのシーン開始時に呼ぶ</example>
        private void HandleEncounterDetected()
        {
            if (_disposed || _sequenceRunning || !_tutorialController.NotifyFirstNightEncounter()) return;

            _sequenceRunning = true;
            PlayEncounterCameraSequenceAsync(_lifetimeCancellation.Token).Forget();
        }

        /// <summary>通常カメラでプレイヤーを映してから敵へ視点を移し、通常カメラへ戻す</summary>
        /// <param name="cancellation">釣り場シーン破棄時の中断トークン</param>
        /// <returns>注視と通常カメラへの復帰が終わるまでの待機</returns>
        /// <example>初回の敵発見を受けたときに非同期で呼ぶ</example>
        private async UniTask PlayEncounterCameraSequenceAsync(CancellationToken cancellation)
        {
            _originalPriority = _encounterCamera.Priority;
            _originalBlends = _cameraBrain.CustomBlends;
            _cameraStateCaptured = true;

            try
            {
                _cameraInputBlock = _inputReader.BlockGameplayInput();
                _temporaryBlends = CreateEncounterBlends();
                _cameraBrain.CustomBlends = _temporaryBlends;
                _encounterCamera.Priority = InactiveEncounterCameraPriority;

                await UniTask.Delay(TimeSpan.FromSeconds(PlayerCameraLeadDurationSeconds),
                    DelayType.UnscaledDeltaTime, PlayerLoopTiming.Update, cancellation);

                _encounterCamera.Priority = EncounterCameraPriority;

                await UniTask.Delay(TimeSpan.FromSeconds(
                        EncounterBlendDurationSeconds + FocusHoldDurationSeconds),
                    DelayType.UnscaledDeltaTime, PlayerLoopTiming.Update, cancellation);

                _encounterCamera.Priority = _originalPriority;
                await UniTask.Delay(TimeSpan.FromSeconds(EncounterBlendDurationSeconds),
                    DelayType.UnscaledDeltaTime, PlayerLoopTiming.Update, cancellation);
            }
            finally
            {
                RestoreCameraState();
                _sequenceRunning = false;
            }
        }

        /// <summary>通常カメラと敵注視カメラ間だけ短いブレンドを定義する</summary>
        /// <returns>シーン設定へ保存しない一時ブレンド設定</returns>
        /// <example>初回遭遇演出の開始時にCinemachineBrainへ設定する</example>
        private CinemachineBlenderSettings CreateEncounterBlends()
        {
            var previousBlends = _originalBlends != null && _originalBlends.CustomBlends != null
                ? _originalBlends.CustomBlends
                : Array.Empty<CinemachineBlenderSettings.CustomBlend>();
            var blends = new CinemachineBlenderSettings.CustomBlend[previousBlends.Length + 2];
            var blend = new CinemachineBlendDefinition(
                CinemachineBlendDefinition.Styles.EaseInOut,
                EncounterBlendDurationSeconds);

            blends[0] = new CinemachineBlenderSettings.CustomBlend
            {
                From = PlayerCameraName,
                To = _encounterCamera.gameObject.name,
                Blend = blend
            };
            blends[1] = new CinemachineBlenderSettings.CustomBlend
            {
                From = _encounterCamera.gameObject.name,
                To = PlayerCameraName,
                Blend = blend
            };
            Array.Copy(previousBlends, 0, blends, 2, previousBlends.Length);

            var settings = ScriptableObject.CreateInstance<CinemachineBlenderSettings>();
            settings.CustomBlends = blends;
            return settings;
        }

        /// <summary>カメラ優先度、Brain設定、一時入力制限を元へ戻す</summary>
        /// <example>演出終了、キャンセル、シーン破棄時に呼ぶ</example>
        private void RestoreCameraState()
        {
            if (_cameraStateCaptured)
            {
                if (_encounterCamera != null) _encounterCamera.Priority = _originalPriority;
                if (_cameraBrain != null) _cameraBrain.CustomBlends = _originalBlends;
                _cameraStateCaptured = false;
            }

            _cameraInputBlock?.Dispose();
            _cameraInputBlock = null;

            if (_temporaryBlends != null)
            {
                UnityEngine.Object.Destroy(_temporaryBlends);
                _temporaryBlends = null;
            }
        }

        /// <summary>敵発見の購読を解放し、演出を中断して所有状態を戻す</summary>
        /// <example>FishingStageを離れるときにVContainerが呼ぶ</example>
        public void Dispose()
        {
            if (_disposed) return;

            _disposed = true;
            _encounterSubscription?.Dispose();
            _encounterSubscription = null;
            _lifetimeCancellation.Cancel();
            RestoreCameraState();
            _lifetimeCancellation.Dispose();
        }
    }
}
