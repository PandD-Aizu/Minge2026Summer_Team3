using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.UI;

namespace _Project.Scripts.Fishing
{
    /// <summary>大型アカエイの浮上を追従と背後の画角で再生する</summary>
    [DefaultExecutionOrder(10000)]
    public sealed class AkaEiCatchPresentation : MonoBehaviour, IDisposable
    {
        private static AkaEiCatchPresentation _ending;
        private FishingCastView _cast;
        private GameObject _model;
        private Transform _socket;
        private CinemachineCamera _camera;
        private CinemachineBrain _brain;
        private CinemachineBlendDefinition _blend;
        private CinemachineBlenderSettings _customBlends;
        private bool _cameraCaptured;
        private Vector3 _water, _center, _player;
        private Quaternion _orientation;
        private readonly List<(Transform bone, Quaternion rotation, bool tail)> _bones = new();
        private float _progress;
        private float _sizeRatio = 1f;
        private OceanCaptureParticles _splash;
        private AsyncOperationHandle<Material> _material;
        private bool _splashed;
        private bool _disposed;
        private int _cut;
        private Image _flash;
        private Canvas _flashCanvas;
        private float _flashElapsed = -1f;
        private const float FlashDuration = 0.22f;

        /// <summary>専用素材と釣り道具を準備して浮上を再生する</summary>
        /// <param name="cast">竿と糸の表示元</param>
        /// <param name="water">着水位置</param>
        /// <param name="modelWidth">魚影と共有するモデルの横幅</param>
        /// <param name="token">釣りの中断通知</param>
        /// <returns>保存後の暗転まで保持する演出</returns>
        /// <example>専用4戦成功後に一度だけ呼ぶ</example>
        public static async UniTask<AkaEiCatchPresentation> PlayAsync(FishingCastView cast, Vector3 water, float modelWidth, CancellationToken token)
        {
            var assets = Resources.Load<AkaEiPresentationAssets>("AkaEiPresentation");
            if (assets == null || assets.Model == null || Camera.main == null)
                throw new InvalidOperationException("アカエイ演出の素材またはカメラが未設定");
            var root = new GameObject("AkaEi Catch Presentation");
            var presentation = root.AddComponent<AkaEiCatchPresentation>();
            try
            {
                presentation.Initialize(assets.Model, cast, water, modelWidth);
                await presentation.PlayCutsAsync(token);
                return presentation;
            }
            catch
            {
                presentation.Dispose();
                throw;
            }
        }

        /// <summary>浮上モデル、骨、カメラと飛沫素材を準備する</summary>
        private void Initialize(GameObject prefab, FishingCastView cast, Vector3 water, float modelWidth)
        {
            _cast = cast;
            _sizeRatio = Mathf.Max(1f, modelWidth / 8.4f);
            _water = water;
            _player = cast.SpecialHandPosition;
            _model = Instantiate(prefab, transform);
            foreach (var child in _model.GetComponentsInChildren<Transform>(true))
            {
                if (child.name == "FishingLineSocket") _socket = child;
                if (child.name.StartsWith("Fin_") || child.name.StartsWith("Tail_"))
                    _bones.Add((child, child.localRotation, child.name.StartsWith("Tail_")));
            }
            if (_socket == null) throw new InvalidOperationException("FishingLineSocket が見つからない");
            var renderers = _model.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) throw new InvalidOperationException("アカエイの描画モデルがない");
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
            // 魚影と同じ横幅で引き上げモデルを表示する
            float width = Mathf.Max(bounds.size.x, bounds.size.z);
            if (width > 0.001f)
            {
                _model.transform.localScale *= modelWidth / width;
                bounds = renderers[0].bounds;
                foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
            }
            _center = bounds.center - _model.transform.position;

            // 口元が主人公側を向くよう、水平方向だけ回す
            var from = _socket.position - bounds.center;
            var to = _player - water;
            from.y = to.y = 0;
            _orientation = from.sqrMagnitude > 0.001f && to.sqrMagnitude > 0.001f
                ? Quaternion.FromToRotation(from, to) : Quaternion.identity;
            _model.transform.rotation = _orientation * _model.transform.rotation;
            _center = _orientation * _center;
            _brain = Camera.main.GetComponent<CinemachineBrain>();
            if (_brain != null)
            {
                _blend = _brain.DefaultBlend;
                _customBlends = _brain.CustomBlends;
                _cameraCaptured = true;
            }
            var cameraObject = new GameObject("AkaEi Cinemachine Camera");
            cameraObject.transform.SetParent(transform);
            _camera = cameraObject.AddComponent<CinemachineCamera>();
            _camera.Priority = -10000;
            _material = Addressables.LoadAssetAsync<Material>("FishingCatchSplash");
            _cast.BeginSpecialTackle();
        }

        /// <summary>同じ浮上を追従、背後の順に再生する</summary>
        private async UniTask PlayCutsAsync(CancellationToken token)
        {
            for (int cut = 0; cut < 2; cut++)
            {
                _cut = cut;
                _progress = 0f;
                _splashed = false;
                SetCamera(cut);
                float elapsed = 0f;
                float duration = cut == 1 ? 2.2f : 1.45f;
                while (elapsed < duration)
                {
                    token.ThrowIfCancellationRequested();
                    elapsed += Time.deltaTime;
                    _progress = Mathf.Clamp01(elapsed / 1.45f);
                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                }
            }
            ClearFlash();
        }

        /// <summary>岸と主人公の位置からカットの画角を決める</summary>
        private void SetCamera(int cut)
        {
            if (cut == 0) return;
            if (_brain != null)
            {
                _brain.CustomBlends = null;
                _brain.DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f);
            }
            var forward = _water - _player;
            forward.y = 0;
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
            forward.Normalize();
            _camera.transform.position = _player - forward * (2.4f * _sizeRatio) + Vector3.up * (0.8f * _sizeRatio);
            _camera.transform.rotation = Quaternion.LookRotation(_water + Vector3.up * (2.1f * _sizeRatio) - _camera.transform.position);
            _camera.Priority = 10000;
        }

        /// <summary>骨の姿勢を反映した後に糸を口元へ合わせる</summary>
        private void LateUpdate()
        {
            if (_disposed || _model == null || _socket == null) return;
            float t = Mathf.SmoothStep(0f, 1f, _progress);
            _model.transform.position = _water - _center + Vector3.up * (Mathf.Lerp(-4f, 2.4f, t) * _sizeRatio);
            foreach (var (bone, rotation, tail) in _bones)
            {
                float wave = Mathf.Sin(_progress * 9f + bone.name.Length * 0.45f);
                bone.localRotation = rotation * Quaternion.Euler(tail ? 0f : wave * 13f, tail ? wave * 12f : 0f, 0f);
            }
            _cast.UpdateSpecialTackle(_socket.position, t);
            if (!_splashed && _progress >= 0.45f)
            {
                _splashed = true;
                if (_splash == null && _material.IsValid() && _material.Status == AsyncOperationStatus.Succeeded)
                    _splash = new OceanCaptureParticles(_material.Result.shader, gameObject.scene, false);
                _splash?.Clear();
                _splash?.Splash(_water, true, 1.6f);
                // 背後のリプレイで水面を破る瞬間だけ白く光らせる
                if (_cut == 1) StartFlash();
            }
            if (_flash != null && _flashElapsed > 0f)
            {
                _flashElapsed += Time.unscaledDeltaTime;
                float alpha = 0.72f * (1f - Mathf.Clamp01(_flashElapsed / FlashDuration));
                _flash.color = new Color(1f, 1f, 1f, alpha);
                if (_flashElapsed >= FlashDuration) _flashElapsed = -1f;
            }
            else if (_flashElapsed == 0f) _flashElapsed = Mathf.Epsilon;
        }

        /// <summary>入力を遮らない白い表示を一度だけ作る</summary>
        private void StartFlash()
        {
            if (_flash != null) return;
            var canvasObject = new GameObject("AkaEi White Flash", typeof(RectTransform), typeof(Canvas));
            canvasObject.transform.SetParent(transform, false);
            _flashCanvas = canvasObject.GetComponent<Canvas>();
            _flashCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _flashCanvas.sortingOrder = 1000;
            var imageObject = new GameObject("White", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            imageObject.transform.SetParent(canvasObject.transform, false);
            _flash = imageObject.GetComponent<Image>();
            _flash.raycastTarget = false;
            var rect = _flash.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            _flash.color = new Color(1f, 1f, 1f, 0.72f);
            _flashElapsed = 0f;
        }

        /// <summary>暗転への移行前に白表示を無効化する</summary>
        private void ClearFlash()
        {
            if (_flashCanvas != null) _flashCanvas.enabled = false;
            _flashElapsed = -1f;
        }

        /// <summary>保存成功後の演出を暗転完了まで保持する</summary>
        public void HoldUntilBlack() => _ending = this;

        /// <summary>結果画面が完全に暗くなった時点で演出を解放する</summary>
        public static void ReleaseAtBlack()
        {
            if (_ending != null) _ending.Dispose();
            _ending = null;
        }

        /// <summary>カメラ設定と釣り道具を復元し、演出資源を解放する</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ClearFlash();
            if (_ending == this) _ending = null;
            if (_camera != null) _camera.gameObject.SetActive(false);
            if (_cameraCaptured && _brain != null)
            {
                _brain.DefaultBlend = _blend;
                _brain.CustomBlends = _customBlends;
            }
            if (_cast != null) _cast.Hide();
            _splash?.Dispose();
            if (_material.IsValid()) Addressables.Release(_material);
            Destroy(gameObject);
        }

        /// <summary>シーン破棄時にも専用資源を解放する</summary>
        private void OnDestroy()
        {
            if (!_disposed) Dispose();
        }
    }
}
