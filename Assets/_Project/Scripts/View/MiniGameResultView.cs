using TMPro;
using UnityEngine;
using System.Threading;
using System.Collections.Generic;
using _Project.Scripts.Data.Fish;
using Cysharp.Threading.Tasks;
using Unity.Cinemachine;
using UnityEngine.InputSystem;

namespace _Project.Scripts.View
{
    public class MiniGameResultView : MonoBehaviour
    {
        [SerializeField] private Canvas _canvas;
        [SerializeField] private TextMeshProUGUI _resultText;
        [Header("釣り上げ演出")]
        [SerializeField, Tooltip("敵の落水演出と共用する水しぶきのWAVデータ")]
        private TextAsset _catchSplashSound;
        [SerializeField] private TMP_FontAsset _fishFont;
        [SerializeField] private Sprite _messageBackground;
        [SerializeField] private Sprite _fishBubble;
        [SerializeField] private Sprite _resultWater;
        [SerializeField] private Sprite _resultFrame;
        private RectTransform _resultPlate;
        [SerializeField, Min(0.1f)] private float _zoomSeconds = 0.7f;
        [SerializeField, Min(0.01f)] private float _fishFadeSeconds = 0.3f;
        [SerializeField, Min(1f)] private float _fishDisplaySeconds = 5f;
        [SerializeField, Range(0.3f, 1f)] private float _cameraDistanceRatio = 0.65f;
        [SerializeField] private Vector3 _fishOffset = new(0f, 2.4f, 0f);

        private RectTransform _fishRoot;
        private CanvasGroup _fishCanvasGroup;
        private RectTransform _fishHeader;
        private UnityEngine.UI.Image _fishImage;
        private TextMeshProUGUI _fishName;
        private TextMeshProUGUI _fishDescription;
        private readonly List<UnityEngine.UI.Image> _extraFishImages = new();
        private readonly List<TextMeshProUGUI> _extraFishLabels = new();

        /// <summary>釣果をフェードで表示し、時間経過またはJキーでフェードアウトしてカメラを戻す</summary>
        /// <param name="fish">釣った魚の画像、名前、説明</param>
        /// <param name="player">頭上表示の基準となるプレイヤー</param>
        /// <param name="quantity">保存済みの獲得匹数</param>
        /// <param name="cancellation">シーン終了時に演出を中断するトークン</param>
        /// <param name="extraCount">分裂竿で追加された各魚種の獲得数</param>
        /// <param name="bonus">海底の宝で同時に獲得した貝の数</param>
        /// <returns>釣果表示とカメラ復帰が完了するまでの待機</returns>
        /// <example>魚の追加後にawait ShowFishAsync(fish, player, token)を呼ぶ</example>
        public async UniTask ShowFishAsync(FishDefinition fish, Transform player, CancellationToken cancellation,
            int count = 1, IReadOnlyList<FishDefinition> extras = null, int extraCount = 1, int bonus = 0)
        {
            if (fish == null || player == null) return;
            EnsureFishUI();

            // 釣り開始時に確定したSOを使い、次の魚の抽選には影響されないようにする
            _fishImage.sprite = fish.ItemImage;
            _fishImage.color = fish.IconTint;
            _fishImage.enabled = fish.ItemImage != null;
            _fishName.text = $"{fish.ItemName} ×{count}";
            _fishDescription.text = bonus > 0 ? $"海底の宝　＋{bonus}貝\n{fish.Description}" : fish.Description;
            UpdateExtraFishImages(extras, extraCount);
            HideResult();
            _canvas.enabled = true;
            _fishCanvasGroup.alpha = 0f;
            _fishRoot.gameObject.SetActive(true);
            _fishHeader.gameObject.SetActive(false);

            // 魚の表示開始に合わせ、入水音の冒頭だけを一度再生する
            PlayCatchSplashAsync(cancellation).Forget();

            var outputCamera = Camera.main;
            var brain = outputCamera != null ? outputCamera.GetComponent<CinemachineBrain>() : null;
            var activeCamera = brain != null ? brain.ActiveVirtualCamera as CinemachineCamera : null;
            var composer = activeCamera != null ? activeCamera.GetComponent<CinemachinePositionComposer>() : null;
            float originalDistance = composer != null ? composer.CameraDistance : 0f;
            float closeDistance = originalDistance * _cameraDistanceRatio;
            float elapsed = 0f;
            float fadeSeconds = Mathf.Max(0.01f, _fishFadeSeconds);
            float exitElapsed = 0f;
            float exitStartAlpha = 0f;
            float exitStartDistance = originalDistance;
            bool isFadingOut = false;
            // 判定に使ったJキーを押したままでも、釣果表示を即座に飛ばさない
            bool skipKeyReady = Keyboard.current == null || !Keyboard.current.jKey.isPressed;

            try
            {
                while (true)
                {
                    // Cinemachineの更新後に画面座標を求め、カメラ移動中も頭上へ追従する
                    await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate, cancellation);
                    if (player == null || !isActiveAndEnabled) break;
                    if (brain != null && !ReferenceEquals(brain.ActiveVirtualCamera, activeCamera)) break;

                    // 個別ゲームの終了後なので、演出内だけでスキップ用のJキーを確認する
                    // キャンセル例外にせず通常終了させ、魚の獲得後の進行通知を維持する
                    var keyboard = Keyboard.current;
                    bool skipRequested = false;
                    if (keyboard != null)
                    {
                        if (!keyboard.jKey.isPressed) skipKeyReady = true;
                        else if (skipKeyReady && keyboard.jKey.wasPressedThisFrame) skipRequested = true;
                    }
                    elapsed += Time.deltaTime;

                    // 途中でスキップしても、現在の透明度とカメラ距離から滑らかに終了する
                    if (!isFadingOut && (skipRequested || elapsed >= _zoomSeconds + _fishDisplaySeconds))
                    {
                        isFadingOut = true;
                        exitStartAlpha = _fishCanvasGroup.alpha;
                        exitStartDistance = composer != null ? composer.CameraDistance : originalDistance;
                    }

                    if (isFadingOut)
                    {
                        exitElapsed += Time.deltaTime;
                        _fishCanvasGroup.alpha = Mathf.Lerp(exitStartAlpha, 0f,
                            Mathf.SmoothStep(0f, 1f, exitElapsed / fadeSeconds));
                        if (composer != null)
                            composer.CameraDistance = Mathf.Lerp(exitStartDistance, originalDistance,
                                Mathf.SmoothStep(0f, 1f, exitElapsed / _zoomSeconds));
                        if (exitElapsed >= Mathf.Max(_zoomSeconds, fadeSeconds)) break;
                    }
                    else
                    {
                        _fishCanvasGroup.alpha = Mathf.SmoothStep(0f, 1f, elapsed / fadeSeconds);
                        if (composer != null)
                            composer.CameraDistance = Mathf.Lerp(originalDistance, closeDistance,
                                Mathf.SmoothStep(0f, 1f, elapsed / _zoomSeconds));
                    }

                    if (outputCamera != null)
                    {
                        var screen = outputCamera.WorldToScreenPoint(player.position + _fishOffset);
                        var uiCamera = _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
                        RectTransformUtility.ScreenPointToLocalPointInRectangle(_fishRoot, screen, uiCamera, out var local);
                        _fishHeader.anchoredPosition = local;
                        _fishHeader.gameObject.SetActive(screen.z > 0f);
                    }
                    else
                    {
                        _fishHeader.anchoredPosition = new Vector2(0f, 140f);
                        _fishHeader.gameObject.SetActive(true);
                    }
                }
            }
            finally
            {
                // Jスキップ、シーン離脱、別カメラへの切替でもズームと釣果表示を残さない
                if (composer != null) composer.CameraDistance = originalDistance;
                if (_fishCanvasGroup != null) _fishCanvasGroup.alpha = 0f;
                if (_fishRoot != null) _fishRoot.gameObject.SetActive(false);
            }
        }

        /// <summary>追加魚の画像を説明パネルに並べ、前回の画像を片付ける</summary>
        /// <param name="extras">今回釣れた追加魚</param>
        /// <param name="extraCount">追加魚1種類あたりの獲得数</param>
        /// <example>UpdateExtraFishImages(extras)を釣果表示前に呼ぶ</example>
        private void UpdateExtraFishImages(IReadOnlyList<FishDefinition> extras, int extraCount = 1)
        {
            int total = extras?.Count ?? 0;
            int count = Mathf.Min(total, 5);
            var panel = _fishDescription.rectTransform.parent;
            for (int i = 0; i < count; i++)
            {
                if (i == _extraFishImages.Count)
                {
                    var rect = CreateRect("ExtraFish", panel, new Vector2(72f, 56f), Vector2.zero);
                    var image = rect.gameObject.AddComponent<UnityEngine.UI.Image>();
                    image.preserveAspect = true;
                    image.raycastTarget = false;
                    _extraFishImages.Add(image);
                    var createdLabel = CreateText("ExtraFishName", panel, new Vector2(145f, 56f), Vector2.zero, 24f);
                    createdLabel.color = new Color(0.19607843f, 0.19607843f, 0.19607843f, 1f);
                    createdLabel.fontSizeMin = 14f;
                    createdLabel.textWrappingMode = TextWrappingModes.NoWrap;
                    _extraFishLabels.Add(createdLabel);
                }
                var icon = _extraFishImages[i];
                var iconRect = icon.rectTransform;
                float left = 0.05f + 0.9f * i / count;
                float width = 0.9f / count;
                iconRect.anchorMin = iconRect.anchorMax = new Vector2(left + width * 0.19f, 1f);
                iconRect.sizeDelta = new Vector2(72f, 56f);
                iconRect.anchoredPosition = new Vector2(0f, -36f);
                bool summary = total > count && i == count - 1;
                icon.sprite = summary ? null : extras[i].ItemImage;
                icon.enabled = icon.sprite != null;
                var label = _extraFishLabels[i];
                label.gameObject.SetActive(true);
                label.rectTransform.anchorMin = new Vector2(left + width * 0.38f, 1f);
                label.rectTransform.anchorMax = new Vector2(left + width * 0.98f, 1f);
                label.rectTransform.sizeDelta = new Vector2(0f, 56f);
                label.rectTransform.anchoredPosition = new Vector2(0f, -36f);
                label.text = summary ? $"ほか{total - count + 1}種類" : "＋" + extras[i].ItemName;
                if (!summary && extraCount > 1) label.text += $" ×{extraCount}";
            }
            for (int i = count; i < _extraFishImages.Count; i++)
            {
                _extraFishImages[i].enabled = false;
                _extraFishLabels[i].gameObject.SetActive(false);
            }
            _fishDescription.rectTransform.offsetMax = new Vector2(-32f, count > 0 ? -74f : -20f);
        }

        /// <summary>共用の入水音から短い水しぶきを再生し、水中の余韻に入る前に終了する</summary>
        /// <param name="cancellation">シーン終了時に音も中断するトークン</param>
        /// <returns>水しぶきの再生と音声リソースの解放までの待機</returns>
        /// <example>魚の頭上表示を開始するときに一度だけ呼ぶ</example>
        private async UniTask PlayCatchSplashAsync(CancellationToken cancellation)
        {
            if (_catchSplashSound == null || !FMODUnity.RuntimeManager.IsInitialized) return;
            cancellation.ThrowIfCancellationRequested();

            // 完了とキャンセルのどちらでもチャンネルを止めて音声メモリを解放する
            using var audio = new OceanCaptureAudio(_catchSplashSound);
            audio.PlaySplash(0.5f);
            float elapsed = 0f;
            while (elapsed < 0.8f)
            {
                await UniTask.Yield(PlayerLoopTiming.Update, cancellation);
                elapsed += Time.unscaledDeltaTime;
                audio.SetSplashVolume(0.5f * (1f - Mathf.InverseLerp(0.5f, 0.8f, elapsed)));
            }
        }

        /// <summary>既存の結果Canvasと日本語フォントを使い、再利用する釣果UIを一度だけ作る</summary>
        /// <example>初回のShowFishAsyncから呼ぶ</example>
        private void EnsureFishUI()
        {
            if (_fishRoot != null) return;
            _fishRoot = CreateRect("CaughtFish", _canvas.transform, Vector2.zero, Vector2.zero);
            _fishRoot.anchorMin = Vector2.zero;
            _fishRoot.anchorMax = Vector2.one;
            _fishRoot.offsetMin = Vector2.zero;
            _fishRoot.offsetMax = Vector2.zero;

            // 吹き出し、魚名、魚画像、説明欄を同じ透明度でまとめてフェードする
            _fishCanvasGroup = _fishRoot.gameObject.AddComponent<CanvasGroup>();
            _fishCanvasGroup.alpha = 0f;
            _fishCanvasGroup.interactable = false;
            _fishCanvasGroup.blocksRaycasts = false;

            // 頭上の画像と名前はひとまとまりとしてプレイヤーへ追従する
            _fishHeader = CreateRect("FishHeader", _fishRoot, new Vector2(620f, 300f), Vector2.zero);

            // 魚より先に描画する吹き出しで、明るい海面や暗い夜景との重なりを防ぐ
            if (_fishBubble != null)
            {
                // 上段の魚名と下段の魚画像を、しっぽを除いた吹き出しの内側に収める
                var bubbleRect = CreateRect("FishBubble", _fishHeader, new Vector2(620f, 300f), new Vector2(0f, 80f));
                var bubble = bubbleRect.gameObject.AddComponent<UnityEngine.UI.Image>();
                bubble.sprite = _fishBubble;
                bubble.color = new Color(1f, 0.9673854f, 0.89622635f, 1f);
                bubble.raycastTarget = false;
                var bubbleShadow = bubbleRect.gameObject.AddComponent<UnityEngine.UI.Shadow>();
                bubbleShadow.effectColor = new Color(0.04f, 0.06f, 0.08f, 0.7f);
                bubbleShadow.effectDistance = new Vector2(3f, -4f);
            }

            var imageRect = CreateRect("FishImage", _fishHeader, new Vector2(220f, 120f), new Vector2(0f, 40f));
            _fishImage = imageRect.gameObject.AddComponent<UnityEngine.UI.Image>();
            _fishImage.preserveAspect = true;
            _fishImage.raycastTarget = false;
            var imageShadow = imageRect.gameObject.AddComponent<UnityEngine.UI.Shadow>();
            imageShadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
            imageShadow.effectDistance = new Vector2(4f, -4f);
            _fishName = CreateText("FishName", _fishHeader, new Vector2(440f, 64f), new Vector2(25f, 135f), 44f);
            ApplyFishNameStyle();

            // 説明は画面下の背景付きパネルに置き、海や魚影と重なっても読めるようにする
            var panel = CreateRect("FishDescriptionPanel", _fishRoot, Vector2.zero, Vector2.zero);
            panel.anchorMin = new Vector2(0.12f, 0.04f);
            panel.anchorMax = new Vector2(0.88f, 0.25f);
            var background = panel.gameObject.AddComponent<UnityEngine.UI.Image>();
            background.sprite = _messageBackground;
            background.color = new Color(1f, 0.9673854f, 0.89622635f, 1f);
            background.raycastTarget = false;
            _fishDescription = CreateText("FishDescription", panel, Vector2.zero, Vector2.zero, 32f);
            _fishDescription.color = new Color(0.19607843f, 0.19607843f, 0.19607843f, 1f);
            _fishDescription.rectTransform.anchorMin = Vector2.zero;
            _fishDescription.rectTransform.anchorMax = Vector2.one;
            _fishDescription.rectTransform.offsetMin = new Vector2(32f, 20f);
            _fishDescription.rectTransform.offsetMax = new Vector2(-32f, -20f);
        }

        /// <summary>魚名を吹き出し内で読める濃い文字色にし、長い名前も一行に収める</summary>
        /// <example>魚名テキストの生成後にApplyFishNameStyle()を呼ぶ</example>
        private void ApplyFishNameStyle()
        {
            _fishName.color = new Color(0.19607843f, 0.19607843f, 0.19607843f, 1f);
            _fishName.fontSizeMin = 26f;
            _fishName.textWrappingMode = TextWrappingModes.NoWrap;
        }

        /// <summary>指定した親の中央に表示用のRectTransformを作る</summary>
        /// <param name="objectName">生成するオブジェクト名</param>
        /// <param name="parent">配置先</param>
        /// <param name="size">表示サイズ</param>
        /// <param name="position">中央からの位置</param>
        /// <returns>生成したRectTransform</returns>
        /// <example>CreateRect("FishImage", parent, new Vector2(220, 150), Vector2.zero)</example>
        private static RectTransform CreateRect(string objectName, Transform parent, Vector2 size, Vector2 position)
        {
            var rect = new GameObject(objectName, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = size;
            rect.anchoredPosition = position;
            return rect;
        }

        /// <summary>会話用の日本語フォントで可変サイズのテキストを作る</summary>
        /// <param name="objectName">生成するオブジェクト名</param>
        /// <param name="parent">配置先</param>
        /// <param name="size">表示サイズ</param>
        /// <param name="position">中央からの位置</param>
        /// <param name="fontSize">文字サイズの上限</param>
        /// <returns>生成したテキスト</returns>
        /// <example>CreateText("FishName", parent, new Vector2(620, 65), Vector2.zero, 38)</example>
        private TextMeshProUGUI CreateText(string objectName, Transform parent, Vector2 size, Vector2 position, float fontSize)
        {
            var text = CreateRect(objectName, parent, size, position).gameObject.AddComponent<TextMeshProUGUI>();
            text.font = _fishFont;
            text.color = Color.white;
            text.alignment = TextAlignmentOptions.Center;
            text.enableAutoSizing = true;
            text.fontSizeMin = 18f;
            text.fontSizeMax = fontSize;
            text.richText = false;
            text.raycastTarget = false;
            return text;
        }

        void Start()
        {
            _canvas.enabled = false;
        }

        public void GreatResult()
        {
            BringToFront();
            _canvas.enabled = true;
            _resultText.enabled = true;
            _resultText.text = "Great";
        }

        public void GoodResult()
        {
            BringToFront();
            _canvas.enabled = true;
            _resultText.enabled = true;
            _resultText.text = "Good";
        }

        public void MissResult()
        {
            BringToFront();
            _canvas.enabled = true;
            _resultText.enabled = true;
            _resultText.text = "Miss!";
        }

        public void HideResult()
        {
            _resultText.enabled = false;
            if (_resultPlate != null) _resultPlate.gameObject.SetActive(false);
        }

        /// <summary>成績を表示する間だけ共通の水面タイルと金枠を文字の背面へ置く</summary>
        /// <example>GreatResultから呼び出し、HideResultで閉じる</example>
        private void BringToFront()
        {
            transform.SetAsLastSibling();
            if (_resultPlate == null && _resultWater && _resultFrame)
            {
                var label = _resultText.rectTransform;
                _resultPlate = CreateRect("ResultPlate", label.parent, new Vector2(620, 204), label.anchoredPosition);
                _resultPlate.anchorMin = label.anchorMin;
                _resultPlate.anchorMax = label.anchorMax;
                var water = _resultPlate.gameObject.AddComponent<UnityEngine.UI.Image>();
                water.sprite = _resultWater;
                water.type = UnityEngine.UI.Image.Type.Tiled;
                water.color = new Color(0.36f, 0.45f, 0.57f);
                water.raycastTarget = false;
                var frame = CreateRect("Frame", _resultPlate, _resultPlate.sizeDelta, Vector2.zero)
                    .gameObject.AddComponent<UnityEngine.UI.Image>();
                frame.sprite = _resultFrame;
                frame.type = UnityEngine.UI.Image.Type.Sliced;
                frame.raycastTarget = false;
            }
            if (_resultPlate != null)
            {
                _resultPlate.gameObject.SetActive(true);
                _resultPlate.SetAsLastSibling();
            }
            _resultText.transform.SetAsLastSibling();
        }
    }


}
