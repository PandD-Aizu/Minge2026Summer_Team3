using _Project.Scripts.Data;
using InventoryData;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VContainer.Unity;

namespace _Project.Scripts.View
{
    /// <summary>釣り場でコンパスの方角と餌の残り時間を表示する</summary>
    public sealed class FishingEquipmentHud : IInitializable, ITickable, System.IDisposable
    {
        private readonly GameTimeView _clockView;
        private readonly InventoryData.Inventory _inventory;
        private readonly ConsumableEffects _effects;
        private readonly VisionEnemyController _enemy;
        private readonly PlayerInputReader _input;
        private readonly EconomyAssets _assets;
        private RectTransform _root;
        private RectTransform _compass;
        private Image _body;
        private Image _needle;
        private Sprite _bodySprite;
        private Sprite _needleSprite;
        private TextMeshProUGUI _bait;
        private int _shownBaitMinutes = -1;

        /// <summary>釣り場の時計、装備の状態と敵の位置を受け取る</summary>
        /// <param name="clockView">既存HUDのCanvasを取得する時計</param>
        /// <param name="inventory">コンパスの所持状態</param><param name="effects">餌の効果時間</param>
        /// <param name="enemy">探知先</param><param name="input">主人公の位置と入力状態</param>
        /// <param name="assets">HUD用の日本語フォント</param>
        /// <example>釣り場Scopeで登録する</example>
        public FishingEquipmentHud(GameTimeView clockView, InventoryData.Inventory inventory,
            ConsumableEffects effects, VisionEnemyController enemy, PlayerInputReader input, EconomyAssets assets)
        {
            _clockView = clockView;
            _inventory = inventory;
            _effects = effects;
            _enemy = enemy;
            _input = input;
            _assets = assets;
        }

        /// <summary>釣り場のHUDへ表示を追加する</summary>
        /// <example>釣り場Scopeの開始時に呼ぶ</example>
        public void Initialize()
        {
            var canvas = _clockView.GetComponentInParent<Canvas>();
            if (canvas == null) return;
            _root = (RectTransform)new GameObject("FishingEquipmentHud", typeof(RectTransform)).transform;
            _root.SetParent(canvas.transform, false);
            _root.anchorMin = Vector2.zero;
            _root.anchorMax = Vector2.one;
            _root.offsetMin = _root.offsetMax = Vector2.zero;
            _compass = (RectTransform)new GameObject("Compass", typeof(RectTransform)).transform;
            _compass.SetParent(_root, false);
            _compass.anchorMin = _compass.anchorMax = new Vector2(1f, 0.5f);
            _compass.anchoredPosition = new Vector2(-100f, 164f);
            _compass.sizeDelta = new Vector2(164f, 164f);
            _body = CreateCompassImage("CompassBody", _compass, "Compass/CompassBody");
            _body.rectTransform.anchorMin = Vector2.zero;
            _body.rectTransform.anchorMax = Vector2.one;
            _body.rectTransform.offsetMin = _body.rectTransform.offsetMax = Vector2.zero;
            _bodySprite = _body.sprite;
            _needle = CreateCompassImage("CompassNeedle", _compass, "Compass/CompassNeedle");
            _needle.rectTransform.anchorMin = Vector2.zero;
            _needle.rectTransform.anchorMax = Vector2.one;
            _needle.rectTransform.offsetMin = _needle.rectTransform.offsetMax = Vector2.zero;
            _needleSprite = _needle.sprite;
            _bait = AddLabel("AjiBait", 22, -90);
            _bait.rectTransform.anchorMin = _bait.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            Tick();
        }

        /// <summary>透過画像からHUD用のスプライトを作る</summary>
        /// <param name="name">表示名</param><param name="parent">配置先</param><param name="path">Resources内の画像パス</param>
        /// <returns>入力を遮らない画像</returns>
        private static Image CreateCompassImage(string name, Transform parent, string path)
        {
            var image = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.rectTransform.SetParent(parent, false);
            var texture = Resources.Load<Texture2D>(path);
            if (texture != null)
                image.sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f));
            image.preserveAspect = true;
            image.raycastTarget = false;
            return image;
        }

        /// <summary>表示の可否とカメラ基準の方角を更新する</summary>
        /// <example>釣り場にいる間に毎フレーム呼ぶ</example>
        public void Tick()
        {
            if (_root == null) return;
            bool show = _input.CanStartGameplayAction;
            _root.gameObject.SetActive(show);
            if (!show) return;

            var camera = Camera.main;
            bool hasTarget = _enemy.TryGetCompassTarget(out var target);
            Vector3 offset = target - _input.transform.position;
            offset.y = 0f;
            bool showCompass = hasTarget && _bodySprite != null
                && _inventory.GetCount(ConsumableEffects.EnemyCompassId) > 0;
            _compass.gameObject.SetActive(showCompass);
            bool hasDirection = showCompass && camera != null && offset.sqrMagnitude > 0.0001f;
            _needle.gameObject.SetActive(hasDirection && _needleSprite != null);
            if (hasDirection)
            {
                Vector3 right = Vector3.ProjectOnPlane(camera.transform.right, Vector3.up).normalized;
                Vector3 forward = Vector3.Cross(right, Vector3.up);
                float heading = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
                _body.rectTransform.localRotation = Quaternion.Euler(0f, 0f, heading);
                float angle = Mathf.Atan2(Vector3.Dot(offset, right), Vector3.Dot(offset, forward)) * Mathf.Rad2Deg;
                _needle.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -angle);
            }

            int minutes = Mathf.CeilToInt(_effects.AjiBaitRemaining / 60f);
            if (minutes == _shownBaitMinutes) return;
            _shownBaitMinutes = minutes;
            _bait.gameObject.SetActive(minutes > 0);
            if (minutes > 0) _bait.text = $"アジの好物　あと{minutes}分";
        }

        /// <summary>HUDに装備情報のラベルを作る</summary>
        /// <param name="name">ラベル名</param><param name="size">文字サイズ</param><param name="y">上下の位置</param>
        /// <returns>配置済みのラベル</returns>
        /// <example>餌の残り時間を表示するラベルを作る</example>
        private TextMeshProUGUI AddLabel(string name, float size, float y)
        {
            var label = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            label.rectTransform.SetParent(_root, false);
            label.rectTransform.anchoredPosition = new Vector2(0f, y);
            label.rectTransform.sizeDelta = new Vector2(252, 44);
            if (_assets.Font != null) label.font = _assets.Font;
            label.fontSize = size;
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;
            return label;
        }

        /// <summary>釣り場を離れるときに追加した表示を片付ける</summary>
        /// <example>釣り場Scopeを破棄するときに呼ぶ</example>
        public void Dispose()
        {
            if (_root != null) Object.Destroy(_root.gameObject);
            if (_bodySprite != null) Object.Destroy(_bodySprite);
            if (_needleSprite != null) Object.Destroy(_needleSprite);
        }
    }
}
