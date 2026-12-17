using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Unity.Cinemachine;
using UnityEngine;

namespace Controller
{
    /// <summary>初回の夜にVisionEnemyを見つけたときに再生する演出</summary>
    public enum FirstNightEncounterPattern
    {
        [InspectorName("1. 突然の恐怖")]
        SuddenShock,
        [InspectorName("2. なんとなく不気味")]
        UneasyPresence,
        [InspectorName("3. 見間違い")]
        BlinkAndDoubt,
        [InspectorName("4. 安心しかけて再注視")]
        FalseCalm,
        [InspectorName("5. 遠くから見られている")]
        DistantWatcher
    }

    /// <summary>初回遭遇とInspector比較プレビューのカメラ演出を再生する</summary>
    public sealed class FirstNightEncounterPresentation
    {
        private const int InactiveEncounterCameraPriority = -1;
        private const int EncounterCameraPriority = 15;
        private const string PlayerCameraName = "FollowPlayerCamera";

        private readonly PlayerInputReader _inputReader;
        private readonly CinemachineCamera _encounterCamera;
        private readonly CinemachineBrain _cameraBrain;
        private readonly CameraShaker _cameraShaker;
        private IDisposable _cameraInputBlock;
        private CinemachineBlenderSettings _temporaryBlends;
        private CinemachineBlenderSettings _originalBlends;
        private PrioritySettings _originalPriority;
        private LensSettings _originalLens;
        private bool _originalIgnoreTimeScale;
        private bool _cameraStateCaptured;
        private bool _sequenceRunning;

        /// <summary>比較プレビューまたは本編の演出を再生中かどうか</summary>
        public bool IsPlaying => _sequenceRunning;

        /// <summary>入力、敵注視カメラ、Cinemachine Brain、Impulse発生源を受け取る</summary>
        /// <param name="inputReader">演出中のゲーム入力を一時停止するReader</param>
        /// <param name="encounterCamera">敵を画面に映す専用カメラ</param>
        /// <param name="cameraBrain">専用カメラと通常カメラの遷移を合成するBrain</param>
        /// <param name="cameraShaker">突然の恐怖でImpulseを発生させるカメラ演出</param>
        /// <example>FishingSceneLifetimeScopeでシーン単位に登録する</example>
        public FirstNightEncounterPresentation(PlayerInputReader inputReader,
            CinemachineCamera encounterCamera, CinemachineBrain cameraBrain, CameraShaker cameraShaker)
        {
            _inputReader = inputReader;
            _encounterCamera = encounterCamera;
            _cameraBrain = cameraBrain;
            _cameraShaker = cameraShaker;
        }

        /// <summary>指定した遭遇パターンを再生し、元のカメラと入力状態へ戻す</summary>
        /// <param name="pattern">再生する恐怖演出</param>
        /// <param name="cancellation">シーン破棄時に演出を中断するトークン</param>
        /// <param name="waitForCurrent">別の演出中に待機してから再生する場合はtrue</param>
        /// <returns>演出が最後まで再生された場合はtrue</returns>
        /// <example>初回検知ではtrue、Inspectorプレビューではfalseを指定する</example>
        public async UniTask<bool> PlayAsync(FirstNightEncounterPattern pattern,
            CancellationToken cancellation, bool waitForCurrent)
        {
            if (!CanPlay()) return false;

            if (_sequenceRunning)
            {
                if (!waitForCurrent) return false;
                while (_sequenceRunning)
                    await UniTask.Yield(PlayerLoopTiming.Update, cancellation);
            }

            cancellation.ThrowIfCancellationRequested();
            if (!CanPlay()) return false;

            _sequenceRunning = true;

            // カメラの既存設定を保存し、どの終了経路でも同じ値へ戻す
            _originalPriority = _encounterCamera.Priority;
            _originalBlends = _cameraBrain.CustomBlends;
            _originalLens = _encounterCamera.Lens;
            _originalIgnoreTimeScale = _cameraBrain.IgnoreTimeScale;
            _cameraStateCaptured = true;

            try
            {
                // 操作を止め、選んだパターンの画角と遷移を一時適用する
                _cameraInputBlock = _inputReader.BlockGameplayInput();
                var settings = GetSettings(pattern);
                ApplyFieldOfView(settings.FieldOfViewScale);
                _temporaryBlends = CreateEncounterBlends(settings.BlendStyle, settings.BlendDuration);
                _cameraBrain.CustomBlends = _temporaryBlends;
                _cameraBrain.IgnoreTimeScale = true;
                SetEncounterCameraActive(false);

                await PlayPatternAsync(pattern, settings, cancellation);
                return true;
            }
            finally
            {
                RestoreCameraState();
                _sequenceRunning = false;
            }
        }

        /// <summary>必要なシーン参照がそろっているか確認する</summary>
        /// <returns>入力、専用カメラ、Brainが利用可能な場合はtrue</returns>
        /// <example>本編と比較プレビューの開始前に呼ぶ</example>
        private bool CanPlay()
        {
            return _inputReader != null && _encounterCamera != null && _cameraBrain != null;
        }

        /// <summary>パターンごとの待ち時間、画角、トランジションを再生する</summary>
        /// <param name="pattern">再生する恐怖演出</param>
        /// <param name="settings">カメラの画角とブレンド設定</param>
        /// <param name="cancellation">シーン破棄時に演出を中断するトークン</param>
        /// <returns>演出が終わるまでの待機</returns>
        /// <example>PlayAsyncから一度呼び出す</example>
        private async UniTask PlayPatternAsync(FirstNightEncounterPattern pattern, PatternSettings settings,
            CancellationToken cancellation)
        {
            switch (pattern)
            {
                case FirstNightEncounterPattern.SuddenShock:
                    // 短い間を置いた直後にカットとImpulseを重ねる
                    await Delay(0.28f, cancellation);
                    SetEncounterCameraActive(true);
                    _cameraShaker?.TriggerShake();
                    await Delay(0.62f, cancellation);
                    break;

                case FirstNightEncounterPattern.UneasyPresence:
                    // 静かな待ち時間と長いイージングで違和感を積む
                    await Delay(1.45f, cancellation);
                    SetEncounterCameraActive(true);
                    await Delay(settings.BlendDuration + 0.85f, cancellation);
                    SetEncounterCameraActive(false);
                    await Delay(settings.BlendDuration, cancellation);
                    break;

                case FirstNightEncounterPattern.BlinkAndDoubt:
                    // 一瞬の出現と空振りを挟み、再度の出現で確信へ変える
                    await Delay(0.78f, cancellation);
                    SetEncounterCameraActive(true);
                    await Delay(0.18f, cancellation);
                    SetEncounterCameraActive(false);
                    await Delay(0.34f, cancellation);
                    SetEncounterCameraActive(true);
                    await Delay(0.68f, cancellation);
                    break;

                case FirstNightEncounterPattern.FalseCalm:
                    // 最初の注視を終えたように見せてから、二度目を映す
                    await Delay(1.05f, cancellation);
                    SetEncounterCameraActive(true);
                    await Delay(settings.BlendDuration + 0.42f, cancellation);
                    SetEncounterCameraActive(false);
                    await Delay(0.32f, cancellation);
                    SetEncounterCameraActive(true);
                    await Delay(settings.BlendDuration + 0.72f, cancellation);
                    break;

                case FirstNightEncounterPattern.DistantWatcher:
                    // 長い静止と広い画角で、環境内の距離感を保つ
                    await Delay(2f, cancellation);
                    SetEncounterCameraActive(true);
                    await Delay(settings.BlendDuration + 1.05f, cancellation);
                    SetEncounterCameraActive(false);
                    await Delay(settings.BlendDuration, cancellation);
                    break;

                default:
                    await Delay(1.45f, cancellation);
                    SetEncounterCameraActive(true);
                    await Delay(settings.BlendDuration + 0.85f, cancellation);
                    SetEncounterCameraActive(false);
                    await Delay(settings.BlendDuration, cancellation);
                    break;
            }
        }

        /// <summary>パターンごとの画角とカメラ遷移を返す</summary>
        /// <param name="pattern">再生する恐怖演出</param>
        /// <returns>ブレンドの形、時間、画角倍率</returns>
        /// <example>PlayAsyncで一時的なカメラ設定を作る</example>
        private static PatternSettings GetSettings(FirstNightEncounterPattern pattern)
        {
            switch (pattern)
            {
                case FirstNightEncounterPattern.SuddenShock:
                    return new PatternSettings(CinemachineBlendDefinition.Styles.Cut, 0f, 0.78f);
                case FirstNightEncounterPattern.UneasyPresence:
                    return new PatternSettings(CinemachineBlendDefinition.Styles.EaseInOut, 0.85f, 1.12f);
                case FirstNightEncounterPattern.BlinkAndDoubt:
                    return new PatternSettings(CinemachineBlendDefinition.Styles.Cut, 0f, 0.92f);
                case FirstNightEncounterPattern.FalseCalm:
                    return new PatternSettings(CinemachineBlendDefinition.Styles.EaseInOut, 0.32f, 1f);
                case FirstNightEncounterPattern.DistantWatcher:
                    return new PatternSettings(CinemachineBlendDefinition.Styles.EaseInOut, 0.72f, 1.24f);
                default:
                    return new PatternSettings(CinemachineBlendDefinition.Styles.EaseInOut, 0.85f, 1.12f);
            }
        }

        /// <summary>元の画角を基準に遭遇カメラの視野角を調整する</summary>
        /// <param name="scale">元の視野角に掛ける倍率</param>
        /// <example>遠景を見せる演出ではscaleを1より大きくする</example>
        private void ApplyFieldOfView(float scale)
        {
            var lens = _originalLens;
            lens.FieldOfView = Mathf.Clamp(_originalLens.FieldOfView * scale, 25f, 75f);
            _encounterCamera.Lens = lens;
        }

        /// <summary>通常カメラと敵注視カメラ間だけの一時ブレンド設定を作る</summary>
        /// <param name="style">カットまたはイージング</param>
        /// <param name="duration">カメラ遷移にかける秒数</param>
        /// <returns>元のブレンドを保った一時設定</returns>
        /// <example>遭遇演出開始時にCinemachineBrainへ渡す</example>
        private CinemachineBlenderSettings CreateEncounterBlends(
            CinemachineBlendDefinition.Styles style, float duration)
        {
            var previousBlends = _originalBlends != null && _originalBlends.CustomBlends != null
                ? _originalBlends.CustomBlends
                : Array.Empty<CinemachineBlenderSettings.CustomBlend>();
            var blends = new CinemachineBlenderSettings.CustomBlend[previousBlends.Length + 2];
            var blend = new CinemachineBlendDefinition(style, duration);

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

        /// <summary>敵注視カメラを切り替える</summary>
        /// <param name="active">trueなら敵注視カメラを優先する</param>
        /// <example>パターンの各カットで呼び出す</example>
        private void SetEncounterCameraActive(bool active)
        {
            _encounterCamera.Priority = active
                ? EncounterCameraPriority
                : InactiveEncounterCameraPriority;
        }

        /// <summary>指定秒数だけ実時間で待つ</summary>
        /// <param name="seconds">待ち時間</param>
        /// <param name="cancellation">シーン破棄時に演出を中断するトークン</param>
        /// <returns>待ち時間が終わるまでの待機</returns>
        /// <example>ポーズ中もシネマティックの拍を維持する</example>
        private static UniTask Delay(float seconds, CancellationToken cancellation)
        {
            return seconds <= 0f
                ? UniTask.CompletedTask
                : UniTask.Delay(TimeSpan.FromSeconds(seconds), DelayType.UnscaledDeltaTime,
                    PlayerLoopTiming.Update, cancellation);
        }

        /// <summary>カメラ、ブレンド設定、入力制限を開始前の状態へ戻す</summary>
        /// <example>演出終了、キャンセル、例外時に必ず呼ぶ</example>
        private void RestoreCameraState()
        {
            // 優先度、画角、Brain設定、ゲーム入力を必ず回収する
            if (_cameraStateCaptured)
            {
                if (_encounterCamera != null)
                {
                    _encounterCamera.Priority = _originalPriority;
                    _encounterCamera.Lens = _originalLens;
                }

                if (_cameraBrain != null)
                {
                    _cameraBrain.CustomBlends = _originalBlends;
                    _cameraBrain.IgnoreTimeScale = _originalIgnoreTimeScale;
                }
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

        /// <summary>パターンを表す一時カメラ設定</summary>
        private readonly struct PatternSettings
        {
            public CinemachineBlendDefinition.Styles BlendStyle { get; }
            public float BlendDuration { get; }
            public float FieldOfViewScale { get; }

            /// <summary>カメラ遷移、長さ、視野角倍率を設定する</summary>
            /// <param name="blendStyle">ブレンドの形</param>
            /// <param name="blendDuration">カメラ遷移にかける秒数</param>
            /// <param name="fieldOfViewScale">元の視野角に掛ける倍率</param>
            /// <example>各パターンの設定を作るときに呼ぶ</example>
            public PatternSettings(CinemachineBlendDefinition.Styles blendStyle,
                float blendDuration, float fieldOfViewScale)
            {
                BlendStyle = blendStyle;
                BlendDuration = blendDuration;
                FieldOfViewScale = fieldOfViewScale;
            }
        }
    }
}
