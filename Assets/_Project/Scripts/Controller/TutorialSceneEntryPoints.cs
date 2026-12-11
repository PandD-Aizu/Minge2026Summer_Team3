using System;
using System.Threading;
using Enemy;
using Cysharp.Threading.Tasks;
using R3;
using SceneLoadServices;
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
        private readonly VisionEnemyDetectSensor _detectSensor;
        private readonly TutorialController _tutorialController;
        private readonly PlayerInputReader _inputReader;
        private readonly FirstNightEncounterPresentation _presentation;
        private readonly FirstNightEncounterPattern _pattern;
        private readonly SceneLoadService _sceneLoader;
        private readonly CancellationTokenSource _lifetimeCancellation = new();
        private IDisposable _encounterSubscription;
        private IDisposable _retreatInputBlock;
        private bool _sequenceRunning;
        private bool _disposed;

        /// <summary>敵発見、進行状態、選択中の恐怖演出を受け取る</summary>
        /// <param name="detectSensor">プレイヤー発見を通知する敵Sensor</param>
        /// <param name="tutorialController">初回遭遇と撤退を管理するController</param>
        /// <param name="inputReader">遭遇から帰還まで操作を止めるReader</param>
        /// <param name="presentation">初回遭遇のカメラ演出を再生するサービス</param>
        /// <param name="pattern">本編で使う初回遭遇パターン</param>
        /// <param name="sceneLoader">帰還先のCampStageを読み込む共通サービス</param>
        /// <example>FishingSceneLifetimeScopeから登録する</example>
        public TutorialUpperBeingEncounterEntryPoint(
            VisionEnemyDetectSensor detectSensor,
            TutorialController tutorialController,
            PlayerInputReader inputReader,
            FirstNightEncounterPresentation presentation,
            FirstNightEncounterPattern pattern,
            SceneLoadService sceneLoader)
        {
            _detectSensor = detectSensor;
            _tutorialController = tutorialController;
            _inputReader = inputReader;
            _presentation = presentation;
            _pattern = pattern;
            _sceneLoader = sceneLoader;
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
            _retreatInputBlock = _inputReader.BlockGameplayInput();
            PlayEncounterPatternAsync().Forget();
        }

        /// <summary>選択中の恐怖演出を再生し、同じ夜のCampStageへ自動帰還する</summary>
        /// <returns>演出と帰還の読み込みが終わるまでの待機</returns>
        /// <example>初回検知後に一度呼ぶ</example>
        private async UniTaskVoid PlayEncounterPatternAsync()
        {
            try
            {
                await _presentation.PlayAsync(_pattern, _lifetimeCancellation.Token, true);

                // 一時的な読み込み失敗でも操作を戻さず、同じ夜のキャンプ帰還を再試行する
                var returned = false;
                for (var attempt = 0; attempt < 3 && !returned; attempt++)
                {
                    returned = await _sceneLoader.LoadSceneAsync("CampStage");
                    if (!returned && attempt < 2)
                    {
                        await UniTask.Delay(TimeSpan.FromSeconds(0.5f),
                            DelayType.UnscaledDeltaTime, PlayerLoopTiming.Update,
                            _lifetimeCancellation.Token);
                    }
                }

                if (!returned)
                    Debug.LogError("初回遭遇後にCampStageへ帰還できませんでした", _detectSensor);
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                _retreatInputBlock?.Dispose();
                _retreatInputBlock = null;
                _sequenceRunning = false;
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
            _retreatInputBlock?.Dispose();
            _retreatInputBlock = null;
            _lifetimeCancellation.Dispose();
        }
    }
}
