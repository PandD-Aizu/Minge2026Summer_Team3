using System;
using System.Threading;
using _Project.Scripts.Core;
using Cysharp.Threading.Tasks;
using FMODUnity;
using GameOver;
using SceneLoadServices;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Controller
{
    /// <summary>初回夜の着水から振り向き終わるまでの秒数をInspectorで設定する</summary>
    [Serializable]
    public sealed class FirstNightEncounterTiming
    {
        [SerializeField, Min(0f), InspectorName("着水後の待ち時間（秒）")]
        [Tooltip("着水して波音が止まってから、主人公が振り向き始めるまでの秒数")]
        private float _waitBeforeTurn = 0.55f;

        [SerializeField, Min(0.05f), InspectorName("振り向きにかける時間（秒）")]
        [Tooltip("一人称の視点が動き始めてから、VisionEnemyの顔に向き終わるまでの秒数")]
        private float _turnDuration = 1f;

        public float WaitBeforeTurn => Mathf.Max(0f, _waitBeforeTurn);
        public float TurnDuration => Mathf.Max(0.05f, _turnDuration);
    }

    /// <summary>初回夜に主人公の目線でキャストから襲撃と帰還までを進める</summary>
    public sealed class FirstNightEncounterSequence
    {
        private const float FaceRevealSeconds = 0.48f;
        private const float FaceOpacityAtTurnEnd = 0.30f;
        private const float FaceHoldSeconds = 0.44f;
        private const float ReachSeconds = 0.23f;
        private const string CampAddress = "CampStage";

        private readonly PlayerInputReader _player;
        private readonly TutorialController _tutorial;
        private readonly GameProgress _progress;
        private readonly GameOverCameraView _captureCamera;
        private readonly CinemachineBrain _brain;
        private readonly VisionEnemyView _enemy;
        private readonly StudioEventEmitter _shorelineWaves;
        private readonly FirstNightEncounterTiming _timing;
        private readonly GameOverView _screen;
        private readonly SceneLoadService _scenes;

        /// <summary>既存の一人称位置、敵素材、音、暗転と帰還処理を受け取る</summary>
        /// <param name="player">釣り中の主人公と操作の所有者</param>
        /// <param name="tutorial">初回夜の進行状態</param>
        /// <param name="progress">暗転と到着時の会話をCampへ引き継ぐ共有進行</param>
        /// <param name="captureCamera">一人称位置と敵の演出素材を持つ既存カメラ</param>
        /// <param name="brain">一人称仮想カメラを出力するBrain</param>
        /// <param name="enemy">VisionEnemyの元の顔と描画素材</param>
        /// <param name="shorelineWaves">FishingStageの波音を再生するエミッター</param>
        /// <param name="timing">Inspectorで調整した着水後の間と振り向きにかける秒数</param>
        /// <param name="screen">シーンをまたいで表示できる暗転Canvas</param>
        /// <param name="scenes">CampStageへの共通読み込みサービス</param>
        /// <example>FishingSceneLifetimeScopeから登録する</example>
        public FirstNightEncounterSequence(PlayerInputReader player, TutorialController tutorial, GameProgress progress,
            GameOverCameraView captureCamera, CinemachineBrain brain, VisionEnemyView enemy,
            StudioEventEmitter shorelineWaves, FirstNightEncounterTiming timing, GameOverView screen, SceneLoadService scenes)
        {
            _player = player;
            _tutorial = tutorial;
            _progress = progress;
            _captureCamera = captureCamera;
            _brain = brain;
            _enemy = enemy;
            _shorelineWaves = shorelineWaves;
            _timing = timing;
            _screen = screen;
            _scenes = scenes;
        }

        /// <summary>竿を振るのと同時に一人称へ切り替えて背後に敵を置く</summary>
        /// <param name="waterPosition">浮きの着水先</param>
        /// <returns>中断時も釣り側で解放する一人称ショット</returns>
        /// <example>通常のBeginCastの直前に呼ぶ</example>
        public Shot BeginCast(Vector3 waterPosition)
        {
            if (_brain == null || _captureCamera == null || _captureCamera.FirstPersonEye == null || _enemy == null)
                throw new InvalidOperationException("初回夜の一人称位置、カメラ、VisionEnemyを確認してください");

            return new Shot(_player, _brain, _captureCamera, _enemy, waterPosition);
        }

        /// <summary>着水後に波音を止め、顔と腕を見せて暗転したまま同じ夜のCampへ戻す</summary>
        /// <param name="shot">キャストから継続する一人称ショット</param>
        /// <param name="cancellation">主人公や釣りスポットの終了を通知するトークン</param>
        /// <returns>帰還先への引き継ぎか、失敗時の後始末が終わるまでの待機</returns>
        /// <example>初回夜の浮きのHasLandedがtrueになったときだけ呼ぶ</example>
        public async UniTask PlayAfterLandingAsync(Shot shot, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!_tutorial.NotifyFirstNightEncounter()) return;

            var loadedCamp = false;
            var reservedReturn = false;
            var waitBeforeTurn = _timing.WaitBeforeTurn;
            var turnDuration = _timing.TurnDuration;
            using var inputBlock = _player.BlockGameplayInput();
            try
            {
                _screen.HideGameplayUI(_player.gameObject.scene);

                // 波音の既存インスタンスだけを止め、着水の水音は別に鳴らす
                using (PauseWaves())
                using (var splash = _captureCamera.CreateLandingAudio())
                {
                    splash.PlaySplash(0.32f);
                    if (waitBeforeTurn > 0f) await Delay(waitBeforeTurn, cancellation);
                    await AnimateAsync(turnDuration, shot.Turn, cancellation);
                }

                await AnimateAsync(FaceRevealSeconds, shot.RevealFace, cancellation);
                await Delay(FaceHoldSeconds, cancellation);
                await AnimateAsync(ReachSeconds, shot.Reach, cancellation);
                await _screen.ImpactBlackoutAsync(cancellation);

                // 共有Canvasの暗転を保ち、Camp側の開始会話に明転を引き継ぐ
                _progress.MarkCaptureReturn();
                reservedReturn = true;
                for (var attempt = 0; attempt < 3 && !loadedCamp; attempt++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    loadedCamp = await _scenes.LoadSceneAsync(CampAddress);
                    if (!loadedCamp && attempt < 2) await Delay(0.5f, cancellation);
                }

                if (!loadedCamp)
                {
                    Debug.LogError("初回遭遇後にCampStageへ帰還できませんでした");
                }
            }
            finally
            {
                if (_screen != null)
                {
                    if (!loadedCamp) _screen.ClearImmediately();
                    _screen.RestoreGameplayUI();
                }

                if (!loadedCamp && reservedReturn)
                    _progress.ClearCaptureReturn();

                if (!loadedCamp && _player != null && _player.gameObject.scene.isLoaded)
                    _tutorial.RetryFirstNightEncounter();
            }
        }

        /// <summary>波音をいったん停止し、元の再生状態に戻す操作を返す</summary>
        /// <returns>Disposeすると波音を再開する操作、停止できなかった場合はnull</returns>
        /// <example>振り向きが終わるまでusingで保持する</example>
        private IDisposable PauseWaves()
        {
            if (_shorelineWaves == null) return null;

            var wave = _shorelineWaves.EventInstance;
            if (!wave.isValid() || wave.getPaused(out bool paused) != FMOD.RESULT.OK || paused
                || wave.setPaused(true) != FMOD.RESULT.OK)
                return null;

            return R3.Disposable.Create(() =>
            {
                if (wave.isValid()) wave.setPaused(false);
            });
        }

        /// <summary>実時間で一人称の動きと襲撃の進行度を更新する</summary>
        /// <param name="seconds">動きにかける秒数</param>
        /// <param name="update">0から1までの進行度を受け取る描画処理</param>
        /// <param name="cancellation">釣り場が破棄されるときのトークン</param>
        /// <returns>最後の姿勢を設定して描画へ渡すまでの待機</returns>
        /// <example>振り向きと触手の伸びに使う</example>
        private static async UniTask AnimateAsync(float seconds, Action<float> update, CancellationToken cancellation)
        {
            var elapsed = 0f;
            update(0f);
            while (elapsed < seconds)
            {
                await UniTask.NextFrame(cancellationToken: cancellation);
                elapsed += Time.unscaledDeltaTime;
                update(Mathf.Clamp01(elapsed / seconds));
            }

            await UniTask.NextFrame(cancellationToken: cancellation);
        }

        /// <summary>指定秒数を実時間で待つ</summary>
        /// <param name="seconds">待機する秒数</param>
        /// <param name="cancellation">釣り場が破棄されるときのトークン</param>
        /// <returns>時間経過を待つ処理</returns>
        /// <example>振り向いた直後に顔を見せる間に使う</example>
        private static UniTask Delay(float seconds, CancellationToken cancellation)
        {
            return UniTask.Delay(TimeSpan.FromSeconds(seconds), DelayType.UnscaledDeltaTime,
                PlayerLoopTiming.Update, cancellation);
        }

        /// <summary>一人称カメラと背後に置く演出用VisionEnemyを同じ寿命で扱う</summary>
        public sealed class Shot : IDisposable
        {
            private readonly CinemachineBrain _brain;
            private readonly CinemachineBlendDefinition _previousBlend;
            private readonly CinemachineBlenderSettings _previousCustomBlends;
            private readonly Renderer _body;
            private readonly bool _bodyWasVisible;
            private readonly Quaternion _castRotation;
            private readonly Quaternion _faceRotation;
            private readonly Vector3 _eye;
            private readonly OceanCaptureCreature _creature;
            private readonly GameObject _cameraObject;
            private bool _disposed;

            /// <summary>主人公の目から海面を見せ、同じ目の位置から見える背後に敵を置く</summary>
            /// <param name="player">座標とシーンの基準となる主人公</param>
            /// <param name="brain">仮想カメラの切り替え先</param>
            /// <param name="source">一人称位置と敵の演出素材を持つ既存カメラ</param>
            /// <param name="enemy">元のVisionEnemy</param>
            /// <param name="waterPosition">視線の先にある浮きの着水地点</param>
            /// <example>初回夜だけBeginCastから作成する</example>
            internal Shot(PlayerInputReader player, CinemachineBrain brain, GameOverCameraView source,
                VisionEnemyView enemy, Vector3 waterPosition)
            {
                _brain = brain;
                _previousBlend = brain.DefaultBlend;
                _previousCustomBlends = brain.CustomBlends;
                _body = source.FirstPersonBody;
                _bodyWasVisible = _body != null && _body.enabled;

                _eye = source.FirstPersonEye.position;
                var castDirection = Vector3.ProjectOnPlane(waterPosition - _eye, Vector3.up);
                if (castDirection.sqrMagnitude < 0.01f) castDirection = player.transform.forward;
                // 近い魚影へ投げたときも、浮きが画面の下端より外へ出ないようにする
                var castPitch = Mathf.Clamp(Vector3.Angle(castDirection, waterPosition - _eye) - 9f, 12f, 67f);
                var castLook = Quaternion.LookRotation(castDirection, Vector3.up);
                _castRotation = castLook * Quaternion.Euler(castPitch, 0f, 0f);

                // 真後ろから少しずらし、首を回す方向と顔が画角に入る位置を揃える
                var behind = Quaternion.AngleAxis(164f, Vector3.up) * castDirection.normalized;
                var faceDistance = 2.65f;
                if (Physics.Raycast(_eye, behind, out var hit, faceDistance, Physics.DefaultRaycastLayers,
                        QueryTriggerInteraction.Ignore))
                    faceDistance = Mathf.Max(0.45f, hit.distance - 0.12f);
                var toFace = behind * faceDistance + Vector3.up * 0.06f;
                _faceRotation = Quaternion.LookRotation(toFace, Vector3.up);
                _creature = source.CreateShoreEncounter(enemy, _eye + toFace, toFace);

                _cameraObject = new GameObject("First Night First Person Camera");
                _cameraObject.SetActive(false);
                SceneManager.MoveGameObjectToScene(_cameraObject, player.gameObject.scene);
                _cameraObject.transform.SetPositionAndRotation(_eye, _castRotation);
                var camera = _cameraObject.AddComponent<CinemachineCamera>();
                camera.Priority = 30;
                var lens = LensSettings.Default;
                lens.FieldOfView = 66f;
                lens.NearClipPlane = 0.04f;
                camera.Lens = lens;

                brain.CustomBlends = null;
                brain.DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f);
                if (_body != null) _body.enabled = false;
                _cameraObject.SetActive(true);
            }

            /// <summary>主人公の目の位置を保ったまま、竿の方向から背後へ振り向く</summary>
            /// <param name="progress">振り向きの進行度、0から1</param>
            /// <example>波音が止まった後に各フレームの進行度を渡す</example>
            public void Turn(float progress)
            {
                _cameraObject.transform.rotation = Quaternion.Slerp(_castRotation, _faceRotation,
                    Mathf.SmoothStep(0f, 1f, progress));
                _creature.SetShoreFaceVisibility(FaceOpacityAtTurnEnd * Mathf.InverseLerp(0.6f, 1f, progress));
            }

            /// <summary>振り向きながら薄く見え始めた顔を静止した画面で浮かび上がらせる</summary>
            /// <param name="progress">振り向き後の出現の進行度、0から1</param>
            /// <example>振り向きが終わってから各フレームの進行度を渡す</example>
            public void RevealFace(float progress)
            {
                _creature.SetShoreFaceVisibility(Mathf.Lerp(FaceOpacityAtTurnEnd, 1f,
                    Mathf.SmoothStep(0f, 1f, progress)));
            }

            /// <summary>暗がりの顔の横から一人称カメラに向けて腕を伸ばす</summary>
            /// <param name="progress">腕の進行度、0から1</param>
            /// <example>顔を見せる間が終わった後に呼ぶ</example>
            public void Reach(float progress)
            {
                _creature.UpdateShoreReach(Mathf.SmoothStep(0f, 1f, progress), _eye);
            }

            /// <summary>一人称カメラと敵の描画物を片付け、元の表示を戻す</summary>
            /// <example>釣りが中断された場合もusingで自動的に呼ぶ</example>
            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;

                if (_cameraObject != null)
                {
                    _cameraObject.SetActive(false);
                    Object.Destroy(_cameraObject);
                }

                _creature.Dispose();
                if (_body != null) _body.enabled = _bodyWasVisible;
                if (_brain != null)
                {
                    _brain.DefaultBlend = _previousBlend;
                    _brain.CustomBlends = _previousCustomBlends;
                }
            }
        }
    }
}
