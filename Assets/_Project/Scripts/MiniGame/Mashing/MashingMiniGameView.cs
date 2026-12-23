
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace MiniGame
{
    public sealed class MashingMiniGameView : MonoBehaviour
    {
        [Header("UI")]
        [SerializeField] private Canvas _canvas;

        [Header("Gauge")]
        [SerializeField] private Image _progressFill;

        [Header("Key Button")]
        [SerializeField] private Image _buttonImage;
        [SerializeField] private TMP_Text _nextKeyText;

        [Header("Button Sprites")]
        [SerializeField] private Sprite _normalButtonSprite;
        [SerializeField] private Sprite _pressedButtonSprite;
        [SerializeField] private Sprite _dangerButtonSprite;

        [Header("Settings")]
        [SerializeField, Range(0f, 1f)]
        private float _dangerThreshold = 0.8f;

        private void Awake()
        {
            Hide();
        }

        public void Show()
        {
            if (_canvas != null)
                _canvas.enabled = true;
        }

        public void Render(
            MashingMiniGameModel model,
            bool pressed = false)
        {
            if (model == null) return;

            // 円形ゲージ
            if (_progressFill != null)
            {
                _progressFill.fillAmount = model.Progress;
            }

            // 次に押すキー
            if (_nextKeyText != null)
            {
                _nextKeyText.text = model.NextKey.ToString();
            }

            // ボタン画像
            UpdateButtonSprite(model, pressed);
        }

        private void UpdateButtonSprite(
            MashingMiniGameModel model,
            bool pressed)
        {
            if (_buttonImage == null) return;

            Sprite sprite;

            // 正しい入力直後は黄色
            if (pressed)
            {
                sprite = _pressedButtonSprite;
            }
            // 終了間際は赤色
            else if (model.Progress >= _dangerThreshold)
            {
                sprite = _dangerButtonSprite;
            }
            // 通常時は白色
            else
            {
                sprite = _normalButtonSprite;
            }

            if (sprite != null)
            {
                _buttonImage.sprite = sprite;
            }
        }

        public void Hide()
        {
            if (_canvas != null)
                _canvas.enabled = false;
        }
    }
}
