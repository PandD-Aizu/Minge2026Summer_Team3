using System.Collections.Generic;
using System.Text;
using _Project.Scripts.Data.Fish;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace AutoNets.Visual
{
    /// <summary>網から回収した魚を画面上部に短く通知する</summary>
    /// <remarks>シーンごとに1つだけ作り、連続で回収した場合は表示を差し替えて時間を延ばす</remarks>
    public sealed class AutoNetToast : MonoBehaviour
    {
        private const float ShowSeconds = 2.4f;
        private const float FadeSeconds = 0.25f;
        private static readonly Dictionary<Scene, AutoNetToast> Instances = new();

        private CanvasGroup _group;
        private RectTransform _panel;
        private TextMeshProUGUI _title;
        private TextMeshProUGUI _detail;
        private readonly List<Image> _icons = new();
        private float _remaining;

        /// <summary>指定シーンの通知を取得し、無ければ作る</summary>
        /// <param name="scene">表示するシーン</param><param name="font">日本語フォント、nullならTMPの既定</param>
        /// <returns>そのシーンの通知</returns>
        /// <example>AutoNetToast.Get(gameObject.scene, font).Show(collected)</example>
        public static AutoNetToast Get(Scene scene, TMP_FontAsset font)
        {
            if (Instances.TryGetValue(scene, out var existing) && existing != null) return existing;
            var root = new GameObject("AutoNetToast", typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
            SceneManager.MoveGameObjectToScene(root, scene);
            var toast = root.AddComponent<AutoNetToast>();
            toast.Build(font);
            Instances[scene] = toast;
            return toast;
        }

        /// <summary>回収した魚の種類と数を表示する</summary>
        /// <param name="collected">魚ごとの回収数</param>
        /// <example>AutoNetView.PlayCollectedから呼ぶ</example>
        public void Show(IReadOnlyDictionary<FishDefinition, int> collected)
        {
            if (collected == null || collected.Count == 0) return;

            // 多い順に並べ、先頭3種類のアイコンと名前を出す
            var entries = new List<KeyValuePair<FishDefinition, int>>(collected);
            entries.Sort((a, b) => b.Value.CompareTo(a.Value));
            int total = 0;
            foreach (var entry in entries) total += entry.Value;
            var detail = new StringBuilder();
            for (int i = 0; i < entries.Count && i < 3; i++)
            {
                if (i > 0) detail.Append("　");
                var fish = entries[i].Key;
                string name = fish != null ? fish.ItemName : "魚";
                if (fish != null && fish.IsAbnormal) detail.Append("<color=#C9A6FF>").Append(name).Append("</color>");
                else detail.Append(name);
                detail.Append(" ×").Append(entries[i].Value);
            }
            if (entries.Count > 3) detail.Append("　ほか").Append(entries.Count - 3).Append("種");
            _title.text = $"網から {total}匹 回収";
            _detail.text = detail.ToString();
            for (int i = 0; i < _icons.Count; i++)
            {
                var sprite = i < entries.Count ? entries[i].Key?.ItemImage : null;
                _icons[i].sprite = sprite;
                _icons[i].gameObject.SetActive(sprite != null);
            }

            _remaining = ShowSeconds;
            gameObject.SetActive(true);
        }

        /// <summary>表示時間に合わせて出し入れのフェードと下からの移動を行う</summary>
        /// <example>Unityが毎フレーム呼ぶ</example>
        private void Update()
        {
            if (_remaining <= 0f) return;
            _remaining -= Time.unscaledDeltaTime;
            float shown = ShowSeconds - _remaining;
            float alpha = Mathf.Min(Mathf.Clamp01(shown / FadeSeconds), Mathf.Clamp01(_remaining / FadeSeconds));
            _group.alpha = alpha;
            _panel.anchoredPosition = new Vector2(0f, -40f + 12f * (1f - Mathf.Clamp01(shown / FadeSeconds)));
            if (_remaining <= 0f) _group.alpha = 0f;
        }

        /// <summary>シーン破棄時に登録を外す</summary>
        /// <example>Unityが破棄時に呼ぶ</example>
        private void OnDestroy()
        {
            if (Instances.TryGetValue(gameObject.scene, out var current) && current == this) Instances.Remove(gameObject.scene);
        }

        /// <summary>画面上部中央の帯と文字、魚アイコンを作る</summary>
        /// <param name="font">日本語フォント</param>
        /// <example>Getから一度だけ呼ぶ</example>
        private void Build(TMP_FontAsset font)
        {
            var canvas = GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 80;
            var scaler = GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            _group = GetComponent<CanvasGroup>();
            _group.alpha = 0f;
            _group.blocksRaycasts = false;
            _group.interactable = false;

            // 交換所の白テーマに合わせた、角を感じさせない濃紺の帯
            var panelObject = new GameObject("Panel", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(ContentSizeFitter));
            panelObject.transform.SetParent(transform, false);
            _panel = (RectTransform)panelObject.transform;
            _panel.anchorMin = _panel.anchorMax = new Vector2(0.5f, 1f);
            _panel.pivot = new Vector2(0.5f, 1f);
            _panel.anchoredPosition = new Vector2(0f, -40f);
            var background = panelObject.GetComponent<Image>();
            background.color = new Color(0.07f, 0.14f, 0.22f, 0.88f);
            background.raycastTarget = false;
            var layout = panelObject.GetComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(28, 32, 14, 14);
            layout.spacing = 10f;
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            var fitter = panelObject.GetComponent<ContentSizeFitter>();
            fitter.horizontalFit = fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // 魚アイコンを最大3つ
            for (int i = 0; i < 3; i++)
            {
                var iconObject = new GameObject("Icon" + i, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                iconObject.transform.SetParent(_panel, false);
                var element = iconObject.GetComponent<LayoutElement>();
                element.preferredWidth = element.preferredHeight = 56f;
                var icon = iconObject.GetComponent<Image>();
                icon.preserveAspect = true;
                icon.raycastTarget = false;
                iconObject.SetActive(false);
                _icons.Add(icon);
            }

            // 見出しと内訳の2行
            var textColumn = new GameObject("Texts", typeof(RectTransform), typeof(VerticalLayoutGroup));
            textColumn.transform.SetParent(_panel, false);
            var column = textColumn.GetComponent<VerticalLayoutGroup>();
            column.childControlWidth = column.childControlHeight = true;
            column.childForceExpandWidth = column.childForceExpandHeight = false;
            column.spacing = 2f;
            _title = CreateText(textColumn.transform, font, 34f, new Color(1f, 0.96f, 0.86f));
            _detail = CreateText(textColumn.transform, font, 24f, new Color(0.78f, 0.88f, 0.96f));
        }

        /// <summary>折り返さない1行のUIテキストを作る</summary>
        /// <param name="parent">親</param><param name="font">フォント</param><param name="size">文字サイズ</param><param name="color">文字色</param>
        /// <returns>生成したテキスト</returns>
        /// <example>CreateText(column, font, 34f, Color.white)</example>
        private static TextMeshProUGUI CreateText(Transform parent, TMP_FontAsset font, float size, Color color)
        {
            var textObject = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            textObject.transform.SetParent(parent, false);
            var text = textObject.GetComponent<TextMeshProUGUI>();
            if (font != null) text.font = font;
            text.fontSize = size;
            text.color = color;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.raycastTarget = false;
            return text;
        }
    }
}
