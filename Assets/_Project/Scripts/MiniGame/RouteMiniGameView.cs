using _Project.Scripts.Core;
using _Project.Scripts.Data.Fish;
using UnityEngine;
using UnityEngine.UI;

namespace MiniGame
{
    /// <summary>時間帯に合わせた海図の上に障害物、釣り糸、移動先の矢印と光の演出を重ねる</summary>
    public sealed class RouteMiniGameView : MonoBehaviour
    {
        private RouteMiniGameSettings _chart;
        private RectTransform _paper, _hook, _fish, _ripple;
        private Image _focus, _moon, _hookGlow, _fishGlow, _moonGlow, _rippleImage;
        private Image[] _arrows, _lines, _eyes;
        private RectTransform[] _kelp;
        private Vector2[] _kelpHome;
        private Text _hint, _count, _timer;
        private RectTransform _timeFill;
        private Image _timeFillImage;
        private Texture2D _glowTexture, _rippleTexture;
        private Sprite _glowSprite, _rippleSprite;
        private int _shownSeconds = -1;
        private Vector2 _from, _to, _fishCenter, _focusCenter;
        private Color _lightTint = NightLight;
        private float _travel, _clock, _error, _swim = 1, _splash = 1, _danger, _caught;
        private Vector2 _swimFrom;

        // 4倍表示のドットに合わせるため、大きさと移動量は4の倍数にそろえる
        private const int Dot = 4;
        private const string Hint = "金枠の矢印と同じ方向キーを押そう";
        private static readonly Color Moonlight = new Color32(230, 240, 255, 255);
        private static readonly Color Gold = new Color32(243, 210, 122, 255);
        private static readonly Color GoldShade = new Color32(42, 29, 8, 255);
        private static readonly Color Parchment = new Color32(244, 230, 194, 255);
        private static readonly Color Ink = new Color32(12, 39, 67, 255);
        private static readonly Color Warning = new Color32(255, 155, 124, 255);
        private static readonly Color Vermilion = new Color(1, 0.45f, 0.35f);
        private static readonly Color FocusBright = new Color32(255, 242, 196, 255);
        private static readonly Color NightLight = new(0.78f, 0.86f, 1);

        /// <summary>海図を画面の中央に合わせ、対象魚までの経路を一度描く</summary>
        /// <param name="chart">今回の海図と素材</param>
        /// <param name="fish">釣り上げる魚</param>
        /// <param name="round">今回だけの経路と制限時間</param>
        /// <param name="time">釣りを始めた時点の時間帯　盤面の海と時計の光の色を決める</param>
        /// <example>開始時にOpen(chart, fish, round, progress.CurrentTimeOfDay)を呼ぶ</example>
        public void Open(RouteMiniGameSettings chart, FishDefinition fish, RouteRound round, TimeOfDay time = TimeOfDay.Night)
        {
            _chart = chart;
            var canvas = GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 60;
            canvas.pixelPerfect = true;
            var scaler = GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1160, 840);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            CreateEffectSprites();

            // 水面のタイルを各マスに合わせ、時計と操作欄は盤面の外に置く
            var panel = Picture(transform, "海図", null, new Vector2(0, -56), new Vector2(1040, 660));
            panel.color = Ink;
            _paper = panel.rectTransform;
            var tile = chart.ChartAt(time);
            for (int cell = 0; cell < RouteMiniGameSettings.Columns * RouteMiniGameSettings.Rows; cell++)
            {
                var water = Picture(_paper, "水面", tile, Center(cell), new Vector2(191, 111));
                if (time == TimeOfDay.Evening) water.color = new Color(1f, 0.72f, 0.76f);
            }
            Picture(_paper, "海図の縁", chart.Focus, Vector2.zero, _paper.sizeDelta).type = Image.Type.Sliced;

            // 上位存在の目は障害物より奥に置き、残り時間が少ないときだけにじませる
            _eyes = new[]
            {
                Picture(_paper, "水底の目", _glowSprite, new Vector2(-92, -128), new Vector2(128, 88)),
                Picture(_paper, "水底の目", _glowSprite, new Vector2(92, -128), new Vector2(128, 88)),
                Picture(_paper, "目の影", _glowSprite, new Vector2(0, -128), new Vector2(480, 200)),
            };
            foreach (var eye in _eyes) eye.color = Color.clear;

            foreach (int cell in round.Boots) Picture(_paper, "長靴", chart.Boot, Center(cell), new Vector2(92, 92));
            _kelp = new RectTransform[round.Seaweed.Count];
            _kelpHome = new Vector2[round.Seaweed.Count];
            for (int i = 0; i < round.Seaweed.Count; i++)
            {
                _kelpHome[i] = Center(round.Seaweed[i]);
                _kelp[i] = Picture(_paper, "わかめ", chart.Kelp, _kelpHome[i], new Vector2(100, 100)).rectTransform;
            }

            // 糸と矢印は先に用意し、各入力では表示だけを切り替える
            int last = round.Goal;
            int capacity = round.Cells.Count;
            _arrows = new Image[capacity];
            _lines = new Image[capacity];
            for (int i = 1; i < capacity; i++)
            {
                Vector2 start = Center(round.Cells[i - 1]), end = Center(round.Cells[i]);
                _lines[i] = Picture(_paper, "釣り糸", null, (start + end) / 2, new Vector2(Vector2.Distance(start, end), Dot));
                _lines[i].color = Moonlight;
                _lines[i].rectTransform.localRotation = Quaternion.Euler(0, 0, Vector2.SignedAngle(Vector2.right, end - start));
                _lines[i].enabled = false;
            }

            _focusCenter = Center(round.Cells[1]);
            _focus = Picture(_paper, "次のマス", chart.Focus, _focusCenter, new Vector2(192, 112));
            _focus.type = Image.Type.Sliced;
            _focus.pixelsPerUnitMultiplier = 0.5f;
            _fishCenter = Center(round.Cells[last]) + Vector2.left * 20;
            _fishGlow = Picture(_paper, "魚の光", _glowSprite, _fishCenter, new Vector2(112, 112));
            _fishGlow.color = new Color(0.63f, 0.8f, 1, 0.22f);
            _fish = Picture(_paper, "魚", fish.ItemImage, _fishCenter, new Vector2(120, 103)).rectTransform;
            _fish.GetComponent<Image>().preserveAspect = true;
            for (int i = 1; i < capacity; i++)
            {
                Vector2 offset = i == last ? Vector2.right * 56 : Vector2.zero;
                _arrows[i] = Picture(_paper, "進入方向", chart.Arrow, Center(round.Cells[i]) + offset, Vector2.one * 64);
                _arrows[i].enabled = i <= last;
                var direction = RouteRound.Direction(round.Cells[i - 1], round.Cells[i]);
                // チームの矢印原画は右を向いている
                float angle = Vector2.SignedAngle(Vector2.right, direction);
                _arrows[i].rectTransform.localRotation = Quaternion.Euler(0, 0, angle);
            }

            // ウキの着水の波紋と灯りは針と一緒に動かす
            _to = _from = Center(round.Cells[0]);
            _rippleImage = Picture(_paper, "波紋", _rippleSprite, _to, new Vector2(60, 28));
            _rippleImage.color = Color.clear;
            _ripple = _rippleImage.rectTransform;
            _hookGlow = Picture(_paper, "ウキの灯り", _glowSprite, _to, new Vector2(120, 120));
            _hookGlow.color = new Color(1, 0.65f, 0.33f, 0.5f);
            _hook = Picture(_paper, "釣り針", chart.Hook, _to, Vector2.one * 88).rectTransform;
            _hook.GetComponent<Image>().preserveAspect = true;

            // 操作の説明と手数は下欄の濃紺の背景に置く
            _hint = Label("操作", new Vector2(-142, -288), new Vector2(680, 64), 28);
            _hint.text = Hint;
            _hint.color = Parchment;
            _count = Label("手数", new Vector2(388, -288), new Vector2(160, 64), 30);
            _count.alignment = TextAnchor.MiddleRight;
            _count.color = Gold;
            _count.text = $"0 / {last}";

            // 残り時間は右から欠ける月と金の棒を併用する　朝は日、夕方は夕日の色に染める
            _lightTint = time switch
            {
                TimeOfDay.Day or TimeOfDay.Dawn => new Color(1, 0.93f, 0.6f),
                TimeOfDay.Evening => new Color(1, 0.62f, 0.4f),
                _ => NightLight,
            };
            // 日が出ている時間帯は太陽、夜は月の時計にする　夕方の太陽だけ夕日の色に寄せる
            var clock = chart.ClockAt(time);
            bool sunUp = time != TimeOfDay.Night && clock == chart.Sun;
            _moonGlow = Picture(_paper, sunUp ? "日光" : "月光", _glowSprite, new Vector2(180, 272), Vector2.one * 340);
            _moonGlow.color = new Color(_lightTint.r, _lightTint.g, _lightTint.b, 0.42f);
            var moonShadow = Picture(_paper, sunUp ? "太陽の影" : "月の影", clock, new Vector2(180, 272), Vector2.one * 60);
            moonShadow.color = sunUp ? new Color32(96, 60, 30, 200) : new Color32(44, 54, 84, 255);
            _moon = Picture(_paper, sunUp ? "太陽の時計" : "月時計", clock, new Vector2(180, 272), Vector2.one * 60);
            if (time == TimeOfDay.Evening || (time != TimeOfDay.Night && !sunUp)) _moon.color = Color.Lerp(Color.white, _lightTint, sunUp ? 0.4f : 0.7f);
            _moon.type = Image.Type.Filled;
            _moon.fillMethod = Image.FillMethod.Horizontal;
            _moon.fillOrigin = (int)Image.OriginHorizontal.Left;
            _timer = Label("残り時間", new Vector2(345, 276), new Vector2(240, 52), 32);
            _timer.alignment = TextAnchor.MiddleRight;
            AddShadow(_timer);
            var track = Picture(_paper, "時間枠", null, new Vector2(345, 244), new Vector2(240, 8));
            track.color = GoldShade;
            _timeFillImage = Picture(track.transform, "残り時間の棒", null, Vector2.zero, new Vector2(240, Dot));
            _timeFill = _timeFillImage.rectTransform;
            _timeFill.anchorMin = _timeFill.anchorMax = _timeFill.pivot = new Vector2(0, 0.5f);
            _timeFill.anchoredPosition = Vector2.zero;
            ShowTime(round);
        }

        /// <summary>移動先の矢印を消し、針と次の枠を更新する</summary>
        /// <param name="round">入力後の状態</param>
        /// <param name="oldGoal">入力前のゴール</param>
        /// <example>正解直後にAdvance(round, oldGoal)を呼ぶ</example>
        public void Advance(RouteRound round, int oldGoal)
        {
            int step = round.Step;
            int last = round.Goal;
            bool escaped = last != oldGoal;
            if (escaped)
            {
                _swimFrom = _fish.anchoredPosition;
                _swim = 0;
                _fishCenter = Center(round.Cells[last]) + Vector2.left * 20;
                _arrows[oldGoal].rectTransform.anchoredPosition = Center(round.Cells[oldGoal]);
                _arrows[last].rectTransform.anchoredPosition = Center(round.Cells[last]) + Vector2.right * 56;
                _arrows[last].enabled = true;
            }

            _error = 0;
            _splash = 0;
            _from = _hook.anchoredPosition;
            _to = Center(round.Cells[step]);
            _travel = 0;
            _lines[step].enabled = true;
            _arrows[step].enabled = false;
            _focus.enabled = step < last;
            if (_focus.enabled) _focusCenter = Center(round.Cells[step + 1]);
            if (step == last) _caught = 1;
            _hint.text = step == last ? "釣り上げた！" : escaped ? "魚が逃げた！　新しい矢印を追おう" : Hint;
            _count.text = $"{step} / {last}";
        }

        /// <summary>秒の切り上げ表示、月の欠け、水底の目の濃さを更新する</summary>
        /// <param name="round">現在の残り時間と上限</param>
        /// <example>タイマー更新後にShowTime(round)を呼ぶ</example>
        public void ShowTime(RouteRound round)
        {
            int seconds = Mathf.CeilToInt(round.Remaining);
            if (_shownSeconds != seconds)
            {
                _shownSeconds = seconds;
                _timer.text = $"残り {seconds} 秒";
                _timer.color = seconds <= 3 ? Warning : Parchment;
                _timeFillImage.color = seconds <= 3 ? Warning : Gold;
            }

            float ratio = round.Limit > 0 ? round.Remaining / round.Limit : 0;
            _moon.fillAmount = ratio;
            _timeFill.sizeDelta = new Vector2(Mathf.Round(240 * ratio / Dot) * Dot, Dot);

            // 残り3割から上位存在が近づき、捕獲後は消える
            _danger = round.Caught ? 0 : Mathf.Clamp01((0.35f - ratio) / 0.35f);
        }

        /// <summary>時間切れを表示して次の入力枠を閉じる</summary>
        /// <example>残り時間がゼロになったらShowTimeout()を呼ぶ</example>
        public void ShowTimeout()
        {
            _error = 0;
            _focus.enabled = false;
            _danger = 1;
            _hint.text = "時間切れ　魚は海の奥へ…";
        }

        /// <summary>次のマスを朱色に光らせて揺らし、同じ位置で再入力を促す</summary>
        /// <example>方向が違う場合にShowMistake()を呼ぶ</example>
        public void ShowMistake()
        {
            _error = 0.5f;
            _hint.text = "金枠の矢印を見て、もう一度";
        }

        /// <summary>針の移動、魚の上下動、光と波紋の演出をゲーム時間に合わせる</summary>
        /// <example>表示中にUnityが毎フレーム呼ぶ</example>
        private void Update()
        {
            if (_paper == null) return;
            float dt = Time.deltaTime;
            _clock += dt;

            // 針と魚の移動
            _travel = Mathf.Min(1, _travel + dt * 7);
            _hook.anchoredPosition = Vector2.Lerp(_from, _to, Mathf.SmoothStep(0, 1, _travel));
            _swim = Mathf.Min(1, _swim + dt * 3);
            Vector2 bob = Vector2.up * (Dot * Mathf.Round(Mathf.Sin(2.8f * _clock)));
            _fish.anchoredPosition = Vector2.Lerp(_swimFrom, _fishCenter, Mathf.SmoothStep(0, 1, _swim)) + bob;
            _fishGlow.rectTransform.anchoredPosition = _fish.anchoredPosition;
            _hookGlow.rectTransform.anchoredPosition = _hook.anchoredPosition;

            // 着水の波紋は広がりながら薄れる
            _splash = Mathf.Min(1, _splash + dt / 0.45f);
            _ripple.anchoredPosition = _to;
            _ripple.localScale = Vector3.one * Mathf.Lerp(0.6f, 2f, _splash);
            _rippleImage.color = new Color(Moonlight.r, Moonlight.g, Moonlight.b, 1 - _splash);

            // ミスでは朱色にして1ドットずつ左右へ揺らし、通常は2色で明滅する
            if (_error > 0)
            {
                _error = Mathf.Max(0, _error - dt);
                if (_error == 0) _hint.text = Hint;
            }
            float shake = _error > 0 ? (Mathf.Sin(_clock * 60) > 0 ? Dot : -Dot) : 0;
            _focus.rectTransform.anchoredPosition = _focusCenter + Vector2.right * shake;
            _focus.color = _error > 0 ? Vermilion : (int)(_clock * 2.5f) % 2 == 0 ? Color.white : FocusBright;

            // わかめは1ドット幅で揺らし、灯りはゆっくり呼吸させる
            for (int i = 0; i < _kelp.Length; i++)
                _kelp[i].anchoredPosition = _kelpHome[i] + Vector2.right * (Dot * Mathf.Round(Mathf.Sin(_clock * 1.4f + i) * 0.8f));
            float breath = 0.85f + 0.15f * Mathf.Sin(_clock * 2.2f);
            _hookGlow.color = new Color(1, 0.65f, 0.33f, 0.5f * breath);

            // 釣り上げたら月光と魚の縁を強める
            _caught = Mathf.Max(0, _caught - dt * 0.8f);
            float catchLight = _caught > 0 ? 1 - Mathf.Abs(_caught * 2 - 1) : 0;
            _moonGlow.color = new Color(_lightTint.r, _lightTint.g, _lightTint.b, 0.42f + 0.35f * catchLight);
            _fishGlow.color = new Color(0.63f, 0.8f, 1, 0.22f + 0.5f * catchLight);

            // 水底の目は危険が増すほど濃く、速く明滅する
            float eye = _danger * (0.65f + 0.35f * Mathf.Sin(_clock * (3 + _danger * 6)));
            _eyes[0].color = _eyes[1].color = new Color(1, 0.36f, 0.26f, Mathf.Min(1, 1.4f * eye));
            _eyes[2].color = new Color(0.55f, 0.02f, 0.12f, 0.35f * eye);
        }

        /// <summary>実行時に作った光と波紋の素材を解放する</summary>
        /// <example>画面の破棄時にUnityが呼ぶ</example>
        private void OnDestroy()
        {
            if (_glowSprite) Destroy(_glowSprite);
            if (_rippleSprite) Destroy(_rippleSprite);
            if (_glowTexture) Destroy(_glowTexture);
            if (_rippleTexture) Destroy(_rippleTexture);
        }

        /// <summary>なめらかな光と、ドット絵の波紋の素材を作る</summary>
        /// <example>Openの最初に一度だけ呼ぶ</example>
        private void CreateEffectSprites()
        {
            // 光は後処理を使わず、中心ほど濃い円で表す
            const int glowSize = 64;
            _glowTexture = new Texture2D(glowSize, glowSize, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "月光の光" };
            var glow = new Color32[glowSize * glowSize];
            for (int y = 0; y < glowSize; y++)
            for (int x = 0; x < glowSize; x++)
            {
                float d = Mathf.Clamp01(Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), Vector2.one * glowSize / 2f) / (glowSize / 2f));
                glow[y * glowSize + x] = new Color(1, 1, 1, (1 - d) * (1 - d));
            }
            _glowTexture.SetPixels32(glow);
            _glowTexture.Apply(false, true);
            _glowSprite = Sprite.Create(_glowTexture, new Rect(0, 0, glowSize, glowSize), Vector2.one * 0.5f);

            // 波紋は海図と同じドットの粗さで楕円の輪を描く
            const int rippleWidth = 15, rippleHeight = 7;
            _rippleTexture = new Texture2D(rippleWidth, rippleHeight, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "波紋" };
            var ripple = new Color32[rippleWidth * rippleHeight];
            for (int y = 0; y < rippleHeight; y++)
            for (int x = 0; x < rippleWidth; x++)
            {
                float ex = (x - 7) / 7f, ey = (y - 3) / 3f;
                float e = ex * ex + ey * ey;
                ripple[y * rippleWidth + x] = e > 0.55f && e <= 1.05f ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 0);
            }
            _rippleTexture.SetPixels32(ripple);
            _rippleTexture.Apply(false, true);
            _rippleSprite = Sprite.Create(_rippleTexture, new Rect(0, 0, rippleWidth, rippleHeight), Vector2.one * 0.5f);
        }

        /// <summary>海図のマス番号を紙面上の中心座標へ変換する</summary>
        /// <param name="cell">左上から横に数えた番号</param>
        /// <returns>紙面中央を原点とする座標</returns>
        /// <example>Center(4)は右上のマス</example>
        private static Vector2 Center(int cell) => new Vector2(-384 + 192 * (cell % RouteMiniGameSettings.Columns),
            157 - 112 * (cell / RouteMiniGameSettings.Columns));

        /// <summary>指定した親の中央を基準に画像を配置する</summary>
        /// <param name="parent">親要素</param>
        /// <param name="label">階層上の名前</param>
        /// <param name="sprite">表示素材、単色面ならnull</param>
        /// <param name="position">中心位置</param>
        /// <param name="size">幅と高さ</param>
        /// <returns>作成した画像</returns>
        /// <example>Picture(_paper, "魚", sprite, position, size)</example>
        private static Image Picture(Transform parent, string label, Sprite sprite, Vector2 position, Vector2 size)
        {
            var image = new GameObject(label, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.rectTransform.SetParent(parent, false);
            image.rectTransform.anchoredPosition = position;
            image.rectTransform.sizeDelta = size;
            image.sprite = sprite;
            image.raycastTarget = false;
            return image;
        }

        /// <summary>海図の上に日本語のラベルを置く</summary>
        /// <param name="label">階層上の名前</param>
        /// <param name="position">中心位置</param>
        /// <param name="size">表示範囲</param>
        /// <param name="fontSize">文字サイズ</param>
        /// <returns>更新可能なラベル</returns>
        /// <example>Label("手数", position, size, 30)</example>
        private Text Label(string label, Vector2 position, Vector2 size, int fontSize)
        {
            var text = new GameObject(label, typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            text.rectTransform.SetParent(_paper, false);
            text.rectTransform.anchoredPosition = position;
            text.rectTransform.sizeDelta = size;
            text.font = _chart.Typeface;
            text.fontSize = fontSize;
            text.color = Parchment;
            text.alignment = TextAnchor.MiddleLeft;
            text.raycastTarget = false;
            return text;
        }

        /// <summary>夜空の上の文字に1ドットの影を付ける</summary>
        /// <param name="text">影を付ける文字</param>
        /// <example>AddShadow(title)</example>
        private static void AddShadow(Text text)
        {
            var shadow = text.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0, 0, 0.05f, 0.8f);
            shadow.effectDistance = new Vector2(0, -Dot);
        }
    }
}
