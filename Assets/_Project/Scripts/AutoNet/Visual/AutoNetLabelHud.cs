using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace AutoNets.Visual
{
    /// <summary>網の頭上に出す捕獲数と回収案内を、画面空間の札として描く</summary>
    /// <remarks>
    /// 夜や雨でも読めるよう、ワールド空間の文字ではなく濃い下地付きの画面UIにする
    /// シーンごとにCanvasを1つだけ作り、網ごとの札をその下に並べる
    /// </remarks>
    public sealed class AutoNetLabelHud : MonoBehaviour
    {
        private const float CountFontSize = 42f;
        private const float PromptFontSize = 38f;
        private static readonly Dictionary<Scene, AutoNetLabelHud> Instances = new();
        private static readonly Color PanelColor = new(0.04f, 0.07f, 0.12f, 0.92f);
        private static readonly Color BorderColor = new(0.95f, 0.85f, 0.6f, 0.9f);
        private static readonly Color CountColor = new(1f, 0.95f, 0.8f);
        private static readonly Color PromptColor = Color.white;
        private static readonly Color EmptyColor = new(0.72f, 0.78f, 0.86f);
        private static readonly Color KeyColor = new(0.98f, 0.96f, 0.9f);
        private static readonly Color KeyTextColor = new(0.08f, 0.12f, 0.2f);

        private RectTransform _canvasRect;
        private TMP_FontAsset _font;

        /// <summary>指定シーンの札置き場を取得し、無ければ作る</summary>
        /// <param name="scene">表示するシーン</param><param name="font">日本語フォント、nullならTMPの既定</param>
        /// <returns>そのシーンの札置き場</returns>
        /// <example>AutoNetLabelHud.Get(gameObject.scene, font).CreateTag()</example>
        public static AutoNetLabelHud Get(Scene scene, TMP_FontAsset font)
        {
            if (Instances.TryGetValue(scene, out var existing) && existing != null) return existing;
            var root = new GameObject("AutoNetLabelHud", typeof(Canvas), typeof(CanvasScaler));
            SceneManager.MoveGameObjectToScene(root, scene);
            var hud = root.AddComponent<AutoNetLabelHud>();
            hud.Build(font);
            Instances[scene] = hud;
            return hud;
        }

        /// <summary>網1つ分の札を作る</summary>
        /// <returns>位置と表示内容を更新できる札</returns>
        /// <example>_tag = AutoNetLabelHud.Get(scene, font).CreateTag()</example>
        public Tag CreateTag()
        {
            // 札の外枠　内容に合わせて大きさが変わる濃紺の下地
            var panelObject = new GameObject("NetTag", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            panelObject.transform.SetParent(transform, false);
            var panel = (RectTransform)panelObject.transform;
            panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
            panel.pivot = new Vector2(0.5f, 0f);
            var background = panelObject.GetComponent<Image>();
            background.color = PanelColor;
            background.raycastTarget = false;

            // 暗い海や桟橋に下地が溶けないよう、明るい縁を付ける
            var border = panelObject.AddComponent<Outline>();
            border.effectColor = BorderColor;
            border.effectDistance = new Vector2(3f, -3f);
            border.useGraphicAlpha = false;
            var column = panelObject.GetComponent<VerticalLayoutGroup>();
            column.padding = new RectOffset(30, 30, 14, 16);
            column.spacing = 8f;
            column.childAlignment = TextAnchor.MiddleCenter;
            column.childControlWidth = column.childControlHeight = true;
            column.childForceExpandWidth = column.childForceExpandHeight = false;
            var fitter = panelObject.GetComponent<ContentSizeFitter>();
            fitter.horizontalFit = fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // 1行目　網の中の魚の数
            var count = CreateText(panel, CountFontSize, CountColor, FontStyles.Bold);

            // 2行目　キーの絵と回収の案内
            var promptRow = new GameObject("Prompt", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            promptRow.transform.SetParent(panel, false);
            var row = promptRow.GetComponent<HorizontalLayoutGroup>();
            row.spacing = 14f;
            row.childAlignment = TextAnchor.MiddleCenter;
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = row.childForceExpandHeight = false;
            var key = CreateKeyChip(promptRow.transform);
            var prompt = CreateText(promptRow.transform, PromptFontSize, PromptColor, FontStyles.Normal);

            panelObject.SetActive(false);
            return new Tag(this, panel, count, promptRow, key, prompt);
        }

        /// <summary>ワールド座標を札置き場のローカル座標へ変換する</summary>
        /// <param name="camera">描画カメラ</param><param name="world">網の頭上のワールド座標</param>
        /// <param name="local">変換後の位置</param>
        /// <returns>カメラの前方にあり画面に出せるならtrue</returns>
        /// <example>if (hud.TryProject(Camera.main, top, out var p)) panel.anchoredPosition = p</example>
        private bool TryProject(Camera camera, Vector3 world, out Vector2 local)
        {
            local = default;
            if (camera == null) return false;
            var screen = camera.WorldToScreenPoint(world);
            if (screen.z <= 0f) return false;
            return RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, screen, null, out local);
        }

        /// <summary>シーン破棄時に登録を外す</summary>
        /// <example>Unityが破棄時に呼ぶ</example>
        private void OnDestroy()
        {
            if (Instances.TryGetValue(gameObject.scene, out var current) && current == this) Instances.Remove(gameObject.scene);
        }

        /// <summary>画面全体を覆う、操作を受けないCanvasを設定する</summary>
        /// <param name="font">札の文字に使うフォント</param>
        /// <example>Getから一度だけ呼ぶ</example>
        private void Build(TMP_FontAsset font)
        {
            _font = font;
            var canvas = GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            // 回収通知(80)より下、通常のゲーム画面より上に出す
            canvas.sortingOrder = 70;
            var scaler = GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            _canvasRect = (RectTransform)transform;
        }

        /// <summary>白地に濃い文字でJキーを描いた小さな札を作る</summary>
        /// <param name="parent">親</param>
        /// <returns>キー札のオブジェクト</returns>
        /// <example>CreateKeyChip(promptRow)</example>
        private GameObject CreateKeyChip(Transform parent)
        {
            var chip = new GameObject("Key", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            chip.transform.SetParent(parent, false);
            var image = chip.GetComponent<Image>();
            image.color = KeyColor;
            image.raycastTarget = false;
            var element = chip.GetComponent<LayoutElement>();
            element.preferredWidth = element.preferredHeight = 52f;
            var label = CreateText(chip.transform, 36f, KeyTextColor, FontStyles.Bold);
            label.text = "J";
            label.alignment = TextAlignmentOptions.Center;
            var rect = label.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return chip;
        }

        /// <summary>折り返さない1行のUIテキストを作る</summary>
        /// <param name="parent">親</param><param name="size">文字サイズ</param><param name="color">文字色</param><param name="style">太字など</param>
        /// <returns>生成したテキスト</returns>
        /// <example>CreateText(panel, 30f, Color.white, FontStyles.Bold)</example>
        private TextMeshProUGUI CreateText(Transform parent, float size, Color color, FontStyles style)
        {
            var textObject = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            textObject.transform.SetParent(parent, false);
            var text = textObject.GetComponent<TextMeshProUGUI>();
            if (_font != null) text.font = _font;
            text.fontSize = size;
            text.fontStyle = style;
            text.color = color;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.raycastTarget = false;
            return text;
        }

        /// <summary>網1つ分の札　表示内容と画面上の位置を持つ</summary>
        public sealed class Tag
        {
            private readonly AutoNetLabelHud _owner;
            private readonly RectTransform _panel;
            private readonly TextMeshProUGUI _count;
            private readonly GameObject _promptRow;
            private readonly GameObject _key;
            private readonly TextMeshProUGUI _prompt;
            private int _storedCount;
            private bool _promptVisible;

            /// <summary>CreateTagで作った部品をまとめる</summary>
            /// <param name="owner">札置き場</param><param name="panel">下地</param><param name="count">魚の数の行</param>
            /// <param name="promptRow">案内の行</param><param name="key">キー札</param><param name="prompt">案内の文字</param>
            /// <example>AutoNetLabelHud.CreateTagからだけ呼ぶ</example>
            internal Tag(AutoNetLabelHud owner, RectTransform panel, TextMeshProUGUI count, GameObject promptRow, GameObject key, TextMeshProUGUI prompt)
            {
                _owner = owner;
                _panel = panel;
                _count = count;
                _promptRow = promptRow;
                _key = key;
                _prompt = prompt;
            }

            /// <summary>網の中の魚の数を反映する　0匹なら数の行を隠す</summary>
            /// <param name="count">網の中の魚の総数</param>
            /// <example>tag.SetCount(3)</example>
            public void SetCount(int count)
            {
                _storedCount = Mathf.Max(0, count);
                Refresh();
            }

            /// <summary>回収できる距離にいるかどうかを反映する</summary>
            /// <param name="visible">trueで回収の案内を出す</param>
            /// <example>tag.SetPromptVisible(true)</example>
            public void SetPromptVisible(bool visible)
            {
                _promptVisible = visible;
                Refresh();
            }

            /// <summary>網の頭上の位置へ札を移し、捕獲時は一瞬大きくする</summary>
            /// <param name="camera">描画カメラ</param><param name="world">網の頭上のワールド座標</param><param name="pulse">0〜1の強調量</param>
            /// <example>AutoNetRig.LateUpdateから毎フレーム呼ぶ</example>
            public void Place(Camera camera, Vector3 world, float pulse)
            {
                if (_panel == null || !_panel.gameObject.activeSelf) return;
                bool onScreen = _owner.TryProject(camera, world, out var local);
                _panel.localScale = onScreen ? Vector3.one * (1f + pulse * 0.25f) : Vector3.zero;
                if (onScreen) _panel.anchoredPosition = local;
            }

            /// <summary>札を破棄する</summary>
            /// <example>AutoNetRig.OnDestroyから呼ぶ</example>
            public void Dispose()
            {
                if (_panel != null) Object.Destroy(_panel.gameObject);
            }

            /// <summary>魚の数と案内の有無から、各行と札全体の表示を決める</summary>
            /// <example>SetCountとSetPromptVisibleから呼ぶ</example>
            private void Refresh()
            {
                if (_panel == null) return;
                bool hasFish = _storedCount > 0;

                // 数の行は魚がいるときだけ、案内の行は近くにいるときだけ出す
                _count.gameObject.SetActive(hasFish);
                _count.text = $"魚 ×{_storedCount}";
                _promptRow.SetActive(_promptVisible);
                _key.SetActive(hasFish);
                _prompt.text = hasFish ? "回収する" : "まだ何もかかっていない";
                _prompt.color = hasFish ? PromptColor : EmptyColor;
                _panel.gameObject.SetActive(hasFish || _promptVisible);
            }
        }
    }
}
