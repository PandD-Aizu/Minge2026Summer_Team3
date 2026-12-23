using System;
using System.Threading;
using _Project.Scripts.Core;
using _Project.Scripts.Data.Enum;
using Controller;
using Cysharp.Threading.Tasks;
using Enemy;
using FMODServices;
using FMODSettings;
using GameOver;
using R3;
using SceneLoadServices;
using UnityEngine;
using VContainer.Unity;

/// <summary>敵の捕獲通知から演出、CampStageへの帰還までを順に実行する</summary>
public sealed class GameOverPresenter : IInitializable, IDisposable
{
    private readonly VisionEnemyDeathSensor _sensor;
    private readonly VisionEnemyController _enemyController;
    private readonly VisionEnemyView _enemyView;
    private readonly GameOverView _view;
    private readonly GameOverCameraView _camera;
    private readonly PlayerInputReader _input;
    private readonly GameProgress _progress;
    private readonly SceneLoadService _sceneLoader;
    private readonly FMODSEService _se;
    private readonly TutorialController _tutorial;
    private readonly CancellationTokenSource _lifetimeCancellation = new();

    private IDisposable _deathSubscription;
    private IDisposable _inputBlock;
    private bool _capturing;
    private bool _disposed;

    /// <summary>SceneとRootに登録された捕獲演出の依存関係を受け取る</summary>
    /// <param name="sensor">敵との接触通知</param>
    /// <param name="enemyController">通常追跡の停止</param>
    /// <param name="enemyView">水中に出現するタコの描画元</param>
    /// <param name="view">暗転Canvas</param>
    /// <param name="camera">一人称視点の仮想カメラ</param>
    /// <param name="input">主人公の操作</param>
    /// <param name="progress">帰還時の一回限りの会話予約</param>
    /// <param name="sceneLoader">CampStageの読み込み</param>
    /// <param name="se">出現時の主人公の声を再生するサービス</param>
    /// <param name="tutorial">初回夜の襲撃が通常捕獲に優先する進行状態</param>
    public GameOverPresenter(VisionEnemyDeathSensor sensor, VisionEnemyController enemyController,
        VisionEnemyView enemyView, GameOverView view, GameOverCameraView camera,
        PlayerInputReader input, GameProgress progress, SceneLoadService sceneLoader, FMODSEService se,
        TutorialController tutorial)
    {
        _sensor = sensor;
        _enemyController = enemyController;
        _enemyView = enemyView;
        _view = view;
        _camera = camera;
        _input = input;
        _progress = progress;
        _sceneLoader = sceneLoader;
        _se = se;
        _tutorial = tutorial;
    }

    /// <summary>捕獲用Sensorの通知を一度だけ購読する</summary>
    /// <example>FishingSceneLifetimeScopeのEntryPointから呼ばれる</example>
    public void Initialize()
    {
        _deathSubscription = _sensor.DeathCollisionEnter.Subscribe(OnDeathCollisionEnter);
    }

    /// <summary>同時接触による演出の多重起動を防ぐ</summary>
    /// <param name="type">接触した敵の種類</param>
    private void OnDeathCollisionEnter(EnemyType type)
    {
        if (type != EnemyType.Vision || _capturing || _disposed || _tutorial.ControlsFirstNightEncounter) return;
        _capturing = true;
        _progress.NotifyCaptureStarted();
        RunCaptureAsync(_lifetimeCancellation.Token).Forget();
    }

    /// <summary>水面を覗く主観視点からタコに捕まって海へ沈み、帰還する</summary>
    /// <param name="cancellation">Scene破棄時の中断トークン</param>
    /// <returns>捕獲演出とScene読み込みの完了まで待つUniTask</returns>
    private async UniTask RunCaptureAsync(CancellationToken cancellation)
    {
        var loadedCamp = false;
        try
        {
            _enemyController.BeginCapture();
            _inputBlock = _input.BlockGameplayInput();
            _view.HideGameplayUI();
            await _view.FadeToBlackAsync(cancellation);

            await _camera.ActivateAsync(cancellation);
            _camera.PrepareWaterAmbush(_enemyView);
            await _view.FadeToWhiteAsync(cancellation);

            await _camera.PlayWaterAmbushAsync(cancellation,
                () => _se.PlayOneShot(FMODEventPath.SE_PLAYER_DEATH_VOICE.Reference),
                () => _se.PlayOneShot(FMODEventPath.SE_PLAYER_DEATH.Reference));
            // 水中の余韻を見せてから意識が遠のくように暗転する
            await _view.FadeToBlackAsync(cancellation);
            await UniTask.Delay(TimeSpan.FromSeconds(0.6f),
                DelayType.UnscaledDeltaTime, PlayerLoopTiming.Update, cancellation);

            // 帰還後の会話はSceneを読み込む前に予約する
            _progress.MarkCaptureReturn();
            loadedCamp = await _sceneLoader.LoadSceneAsync("CampStage");
            if (!loadedCamp) _progress.ClearCaptureReturn();
        }
        catch (OperationCanceledException)
        {
            _progress.ClearCaptureReturn();
        }
        catch (Exception exception)
        {
            _progress.ClearCaptureReturn();
            Debug.LogException(exception);
        }
        finally
        {
            _inputBlock?.Dispose();
            _inputBlock = null;

            if (!loadedCamp)
            {
                if (_view != null)
                {
                    _view.ClearImmediately();
                    _view.RestoreGameplayUI();
                }
                if (!_disposed)
                {
                    if (_camera != null) _camera.Deactivate();
                    if (_enemyView != null) _enemyView.RestoreCaptureVisuals();
                    _enemyController.EndCapture();
                }
                _capturing = false;
            }
        }
    }

    /// <summary>Sceneを離れる際に購読と入力制限を解放する</summary>
    /// <example>FishingSceneLifetimeScopeの破棄時に呼ばれる</example>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _deathSubscription?.Dispose();
        _lifetimeCancellation.Cancel();
        if (_camera != null) _camera.Deactivate();
        if (_view != null) _view.RestoreGameplayUI();
        _inputBlock?.Dispose();
        _inputBlock = null;
        _lifetimeCancellation.Dispose();
    }
}
