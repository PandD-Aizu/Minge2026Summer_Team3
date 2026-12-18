using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using VContainer;

namespace Quota
{
    /// <summary>現在のノルマと進捗を画面に表示する</summary>
    public sealed class QuotaView : MonoBehaviour
    {
        [SerializeField] private GameObject _progressPanel;
        [SerializeField] private TMP_Text _goal;
        [SerializeField] private TMP_Text _deadline;
        [SerializeField] private TMP_Text _progress;
        [SerializeField] private UnityEngine.UI.Slider _progressSlider;
        private Canvas _canvas;
        private RectTransform _panelRectTransform;
        private Input.MenuInputService _menuInput;
        private bool _awaitingConfirmation;
        private bool _waitForAdvanceKeyRelease;
        private bool _exchangeVisible;
        private bool _hasPanel;
        private Coroutine _bounce;

        /// <summary>中央表示中のゲーム操作を制限する共有サービスを受け取る</summary>
        /// <param name="menuInput">メニュー入力の所有権を管理するサービス</param>
        /// <example>RootのLifetimeScopeがPrefab生成時に注入する</example>
        [Inject]
        public void Construct(Input.MenuInputService menuInput) => _menuInput = menuInput;

        /// <summary>初期表示を閉じ、シーンごとの表示を監視する</summary>
        /// <example>UnityがCanvasを生成したときに呼ぶ</example>
        private void Awake()
        {
            _canvas = GetComponent<Canvas>();
            _panelRectTransform = _progressPanel.GetComponent<RectTransform>();
            // 進捗は表示専用とし、方向入力で値が変わらないようにする
            _progressSlider.transition = UnityEngine.UI.Selectable.Transition.None;
            _progressSlider.interactable = false;
            _progressSlider.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
            Hide();
            UpdateSceneVisibility(default, SceneManager.GetActiveScene());
            SceneManager.activeSceneChanged += UpdateSceneVisibility;
        }

        /// <summary>中央表示中はJキーの新しい押下で右上の常設表示へ切り替える</summary>
        /// <example>会話終了のJキーを離し、もう一度Jキーを押すと切り替わる</example>
        private void Update()
        {
            if (!_awaitingConfirmation) return;
            if (!_canvas.enabled || !_progressPanel.activeInHierarchy)
            {
                _menuInput?.Release(this);
                return;
            }
            if (_menuInput != null && !_menuInput.TryAcquire(this)) return;

            var keyboard = Keyboard.current;
            if (keyboard == null) return;

            // ノルマ発表に使われたJキーでは閉じず、次の押下を待つ
            if (_waitForAdvanceKeyRelease)
            {
                if (!keyboard.jKey.isPressed) _waitForAdvanceKeyRelease = false;
                return;
            }

            if (keyboard.jKey.wasPressedThisFrame) ShowCompact();
        }

        /// <summary>タイトルや設定画面でゲーム中のノルマ表示を隠す</summary>
        /// <example>SceneManagerが拠点からタイトルへ切り替わったときに呼ぶ</example>
        private void UpdateSceneVisibility(Scene previous, Scene current)
        {
            _canvas.enabled = current.name is not ("Title" or "Option" or "IntroScene");
            if (!_canvas.enabled) _menuInput?.Release(this);
        }

        /// <summary>Canvasを破棄するときにシーンの監視を解除する</summary>
        /// <example>UnityがPlayモード終了時に呼ぶ</example>
        private void OnDestroy()
        {
            SceneManager.activeSceneChanged -= UpdateSceneVisibility;
            _menuInput?.Release(this);
        }

        /// <summary>外部からCanvasを無効化した場合も入力の所有権を返す</summary>
        /// <example>親オブジェクトを非表示にしたときにUnityが呼ぶ</example>
        private void OnDisable()
        {
            StopBounce();
            _menuInput?.Release(this);
        }

        /// <summary>新しい目標と期限を現在のノルマとして表示する</summary>
        /// <param name="goal">達成すべき目標の説明</param>
        /// <param name="deadline">期限の説明</param>
        /// <param name="announce">falseなら帰還Dialogueを妨げず、右上に通常サイズで表示する</param>
        /// <example>Present("魚を1匹釣る", "明日の朝まで")で中央に表示する</example>
        public void Present(string goal, string deadline, bool announce = true)
        {
            StopBounce();
            _goal.text = goal;
            _deadline.text = $"期限　{deadline}";

            // 前のノルマが右上にあっても、新しいノルマは中央で確認を待つ
            _panelRectTransform.anchorMin = _panelRectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            _panelRectTransform.pivot = new Vector2(0.5f, 0.5f);
            _panelRectTransform.anchoredPosition = Vector2.zero;
            _panelRectTransform.localScale = new Vector3(2, 2, 1);
            _awaitingConfirmation = true;
            _hasPanel = true;
            _waitForAdvanceKeyRelease = Keyboard.current?.jKey.isPressed ?? false;
            _progressPanel.SetActive(true);
            if (!announce)
            {
                ShowCompact();
                return;
            }
            if (_canvas.enabled && isActiveAndEnabled) _menuInput?.TryAcquire(this);
        }

        /// <summary>進捗の数字とバーを更新する</summary>
        /// <param name="current">達成済みの数量</param>
        /// <param name="target">目標数量</param>
        /// <example>SetProgress(1, 1)で達成を表示する</example>
        public void SetProgress(int current, int target)
        {
            _progress.text = current >= target ? $"{current} / {target}　達成" : $"{current} / {target}";
            _progressSlider.normalizedValue = Mathf.Clamp01((float)current / target);
        }

        /// <summary>右上の進捗を現在の匹数と同じ回数だけ弾ませる</summary>
        /// <param name="count">現在のノルマに加算された累計匹数</param>
        /// <example>魚の進捗更新後にBounceProgress(current)を呼ぶ</example>
        public void BounceProgress(int count)
        {
            if (count <= 0 || !_hasPanel || _awaitingConfirmation || !_canvas.enabled
                || !_progressPanel.activeInHierarchy || !isActiveAndEnabled) return;

            StopBounce();
            _bounce = StartCoroutine(PlayProgressBounce(count));
        }

        /// <summary>匹数が多いほど一回の弾みを短くし、各回を最後まで再生する</summary>
        /// <param name="count">再生する弾みの回数</param>
        /// <returns>各フレームの表示更新を待つ列挙子</returns>
        private IEnumerator PlayProgressBounce(int count)
        {
            Vector2 origin = _panelRectTransform.anchoredPosition;
            float duration = 0.38f / (1f + 0.45f * Mathf.Log(count));

            for (int i = 0; i < count; i++)
            {
                float elapsed = 0f;
                while (elapsed < duration)
                {
                    elapsed += Time.unscaledDeltaTime;
                    float height = Mathf.Sin(Mathf.Clamp01(elapsed / duration) * Mathf.PI);
                    _panelRectTransform.anchoredPosition = origin + Vector2.up * (12f * height);
                    _panelRectTransform.localScale = Vector3.one * (1f + 0.06f * height);
                    yield return null;
                }
            }

            _panelRectTransform.anchoredPosition = origin;
            _panelRectTransform.localScale = Vector3.one;
            _bounce = null;
        }

        /// <summary>再生中の弾みを止めて右上の通常位置と大きさへ戻す</summary>
        private void StopBounce()
        {
            if (_bounce == null) return;
            StopCoroutine(_bounce);
            _bounce = null;
            _panelRectTransform.anchoredPosition = new Vector2(-32, -32);
            _panelRectTransform.localScale = Vector3.one;
        }

        /// <summary>現在のノルマ表示を閉じる</summary>
        /// <example>チュートリアル完了時に呼ぶ</example>
        public void Hide()
        {
            StopBounce();
            _awaitingConfirmation = false;
            _hasPanel = false;
            _menuInput?.Release(this);
            _progressPanel.SetActive(false);
        }

        /// <summary>交換所の表示中は右上のノルマを隠し、閉じたら表示を戻す</summary>
        /// <param name="visible">交換所が表示中ならtrue</param>
        public void SetExchangeVisible(bool visible)
        {
            if (visible) StopBounce();
            _exchangeVisible = visible;
            if (_progressPanel != null)
                _progressPanel.SetActive(_hasPanel && (!visible || _awaitingConfirmation));
        }

        /// <summary>中央の拡大表示を消し、画面右上に通常サイズで表示する</summary>
        /// <example>中央表示を確認するJキーの押下時に呼ぶ</example>
        private void ShowCompact()
        {
            _awaitingConfirmation = false;
            _panelRectTransform.anchorMin = _panelRectTransform.anchorMax = Vector2.one;
            _panelRectTransform.pivot = Vector2.one;
            _panelRectTransform.anchoredPosition = new Vector2(-32, -32);
            _panelRectTransform.localScale = Vector3.one;
            _progressPanel.SetActive(!_exchangeVisible && _hasPanel);
            _menuInput?.Release(this);
        }
    }
}
