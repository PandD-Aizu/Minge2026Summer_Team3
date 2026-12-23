using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace MiniGame
{
    /// <summary>上から見た釣り場の水面、アタリの帯、ウキと寄ってくる波紋を同じ座標系で描く</summary>
    public sealed class RippleMiniGameView : MaskableGraphic
    {
        private const int Segments = 96;

        // ドット絵は4倍表示　水面の半径1は38.5ドットに当たる
        private const int Dot = 4;
        private const float DotsPerRadius = 38.5f;
        private const float Size = DotsPerRadius * 2.12f * Dot;
        private const int WaterDots = 82, FrameDots = 96;

        private static readonly Vector2[] Directions = BuildDirections();
        private static readonly Color32 Ink = new(42, 29, 8, 255);
        private static readonly Color32 Moonlight = new(230, 240, 255, 255);
        private static readonly Color32 Shadow = new(6, 16, 30, 255);
        private static readonly Color32 Clear = new(0, 0, 0, 0);
        private static readonly Color32 Gold = new(243, 210, 122, 255);
        private static readonly Color32 Shine = new(255, 242, 196, 255);
        private static readonly Color32 Passed = new(120, 140, 170, 255);

        private RippleRound _round;
        private Text _count;
        private float _splash = -1, _clock, _cue;
        private bool _moving;
        private RectTransform _fish, _float;
        private readonly List<Texture2D> _textures = new();
        private readonly List<Sprite> _sprites = new();
        public float Radius { get; private set; } = 1;

        /// <summary>画面中央に釣り場の水面と操作説明を配置する</summary>
        /// <param name="root">このプレイで所有するCanvas</param>
        /// <param name="settings">文字の設定</param>
        /// <param name="round">今回の円の個数と釣具に応じた帯の幅</param>
        /// <returns>予兆と半径を更新する描画先</returns>
        /// <example>Open(root, settings, round).Cue(0)</example>
        public static RippleMiniGameView Open(GameObject root, RippleMiniGameSettings settings, RippleRound round)
        {
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 60;
            canvas.pixelPerfect = true;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(960, 540);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            // 波紋の描画先が素材の所有者になり、破棄時にまとめて解放する
            var view = new GameObject("波紋", typeof(RectTransform), typeof(CanvasRenderer), typeof(RippleMiniGameView)).GetComponent<RippleMiniGameView>();
            view._round = round;
            view.raycastTarget = false;
            view.rectTransform.sizeDelta = Vector2.one * Size;

            // 水面 → 泳ぐ魚影 → 帯と金の縁 → 波紋 → ウキの順に重ねる
            // 原画の水面は直径約208px、外枠込みで256pxなので判定半径に合わせて表示する
            view.Picture(root.transform, "水面", settings.Water ? settings.Water : view.WaterSprite(),
                Vector2.zero, settings.Water ? FrameDots : WaterDots);
            view._fish = view.Picture(root.transform, "魚影", settings.FishShadow ? settings.FishShadow : view.FishSprite(),
                Vector2.zero, settings.FishShadow ? 22 : 0).rectTransform;
            // 左向きの原画を回遊方向へ向ける
            if (settings.FishShadow) view._fish.localScale = new Vector3(-1, 1, 1);
            view._fish.GetComponent<Image>().color = new Color(1, 1, 1, 0.8f);
            view.Picture(root.transform, "アタリの帯", view.FrameSprite(), Vector2.zero, FrameDots);
            view.rectTransform.SetParent(root.transform, false);
            var bobberSprite = settings.BobberSprite;
            view._float = view.Picture(root.transform, "ウキ", bobberSprite ? bobberSprite : view.FloatSprite(),
                Vector2.zero, bobberSprite ? 12 : 0).rectTransform;

            // 操作説明は円の下の羊皮紙に置き、決定キーを札で示す
            view.Picture(root.transform, "説明の札", view.PlateSprite(), new Vector2(0, -228), 0);
            Label(root.transform, settings.Typeface, "波紋が金の帯に重なったら", new Vector2(-36, -228), new Vector2(380, 48), 22).alignment = TextAnchor.MiddleCenter;
            Label(root.transform, settings.Typeface, "J", new Vector2(182, -228), new Vector2(40, 40), 24).alignment = TextAnchor.MiddleCenter;
            view._count = Label(root.transform, settings.Typeface, "", new Vector2(0, 222), new Vector2(280, 42), 22);
            view._count.alignment = TextAnchor.MiddleCenter;
            view.ShowCount();
            return view;
        }

        /// <summary>今から押す円の番号と総数を表示する</summary>
        /// <example>次の円の開始時にShowCount()を呼ぶ</example>
        public void ShowCount() => _count.text = $"波紋 {_round.Completed + 1} / {_round.Count}";

        /// <summary>波紋が動き出す前の予兆を描く　ウキが3回沈み、縁の波紋が拍ごとに明るくなる</summary>
        /// <param name="progress">予兆の進み具合　0で開始、1で波紋が動き出す</param>
        /// <example>予兆の間、毎フレームCue(経過秒 / RippleRound.CueSeconds)を呼ぶ</example>
        public void Cue(float progress)
        {
            _cue = Mathf.Clamp01(progress);
            SetVerticesDirty();
        }

        /// <summary>波紋を指定半径に移す</summary>
        /// <param name="radius">正規化した半径</param>
        /// <example>Draw(.71f)</example>
        public void Draw(float radius)
        {
            Radius = radius;
            _moving = true;
            SetVerticesDirty();
        }

        /// <summary>成功したときだけウキからしぶきを広げる</summary>
        /// <param name="result">確定した成績</param>
        /// <param name="progress">演出の進み具合</param>
        /// <example>Feedback(MiniGameResult.Good, .5f)</example>
        public void Feedback(MiniGameResult result, float progress)
        {
            if (result == MiniGameResult.Miss) return;
            _splash = progress;
            SetVerticesDirty();
        }

        /// <summary>魚影の回遊とウキの上下を時間に合わせる</summary>
        /// <example>表示中にUnityが毎フレーム呼ぶ</example>
        private void Update()
        {
            if (_fish == null) return;
            _clock += Time.deltaTime;

            // 魚影は帯の内側をゆっくり回り、進行方向へ頭を向ける
            float angle = _clock * 0.7f;
            float orbit = 0.42f * DotsPerRadius * Dot;
            _fish.anchoredPosition = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * orbit;
            _fish.localRotation = Quaternion.Euler(0, 0, angle * Mathf.Rad2Deg + 90);

            // 予兆の各拍の直後はウキを2ドット沈め、それ以外は1ドットだけ上下させる
            bool dip = !_moving && Beat(out float local) && local < 0.35f;
            _float.anchoredPosition = Vector2.up * (dip ? -2 * Dot : Mathf.Sin(_clock * 4) > 0 ? Dot : 0);
        }

        /// <inheritdoc />
        protected override void OnDestroy()
        {
            foreach (var sprite in _sprites) if (sprite) Destroy(sprite);
            foreach (var texture in _textures) if (texture) Destroy(texture);
            base.OnDestroy();
        }

        /// <inheritdoc />
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (_round == null) return;

            // 予兆の間は拍ごとにウキから小さな波紋を出し、縁の波紋を少しずつ浮かび上がらせる
            float strength = 1;
            if (!_moving)
            {
                if (Beat(out float local))
                    Ring(vh, .1f + .16f * local, .115f + .16f * local, new Color32(255, 255, 255, (byte)(220 * (1 - local))));
                strength = Mathf.Lerp(.25f, .9f, _cue) + (Beat(out local) ? .25f * (1 - local) : 0);
            }

            // 帯に入っている間は帯と波紋を金に光らせ、押す瞬間を示す
            var zone = _moving ? _round.Judge(Radius) : MiniGameResult.Miss;
            if (zone != MiniGameResult.Miss)
            {
                Ring(vh, _round.Inner, _round.Outer, new Color32(255, 230, 150, 60));
                if (zone == MiniGameResult.Great) Ring(vh, _round.GreatInner, _round.GreatOuter, new Color32(255, 255, 240, 90));
            }
            // 輪そのものは帯と混ざらない白のまま、帯の中では周りの光を金にして太くする　通り過ぎた輪は暗くする
            Color32 core = _moving && Radius < _round.Inner ? Passed : zone == MiniGameResult.Great ? new Color32(255, 255, 255, 255) : Moonlight;
            Color32 halo = zone == MiniGameResult.Great ? new Color32(Shine.r, Shine.g, Shine.b, 120) : zone == MiniGameResult.Good ? new Color32(Gold.r, Gold.g, Gold.b, 90) : new Color32(150, 200, 255, 40);
            float glow = zone == MiniGameResult.Miss ? .06f : .1f;

            // 寄ってくる波紋は光の輪として滑らかに描き、判定半径と見た目をそろえる
            Ring(vh, Radius - glow, Radius + glow, Fade(halo, strength));
            Ring(vh, Radius + .05f, Radius + .065f, Fade(new Color32(230, 240, 255, 70), strength));
            Ring(vh, Radius - .022f, Radius + .022f, Fade(new Color32(6, 16, 30, 210), strength));
            Ring(vh, Radius - .012f, Radius + .012f, Fade(core, strength));

            // 成功時はウキからしぶきの輪を2重に広げる
            if (_splash >= 0)
            {
                byte alpha = (byte)(255 * (1 - _splash));
                Ring(vh, .11f + .36f * _splash, .135f + .36f * _splash, new Color32(255, 255, 255, alpha));
                Ring(vh, .06f + .22f * _splash, .075f + .22f * _splash, new Color32(243, 210, 122, alpha));
            }
        }

        /// <summary>予兆のいまの拍と、その拍の中での進み具合を求める</summary>
        /// <param name="local">拍の始まりを0、次の拍の直前を1とした進み具合</param>
        /// <returns>予兆の3拍のどれかの最中ならtrue　波紋が動き出した後はfalse</returns>
        /// <example>if (Beat(out float local) && local < .35f) でウキを沈める</example>
        private bool Beat(out float local)
        {
            float beats = _cue * RippleRound.CueBeats;
            local = beats - Mathf.Floor(beats);
            return !_moving && _cue < 1;
        }

        /// <summary>色の不透明度だけを弱める</summary>
        /// <param name="color">元の色</param>
        /// <param name="strength">不透明度に掛ける割合　1を超えた分は1に抑える</param>
        /// <returns>不透明度を掛けた色</returns>
        /// <example>Fade(Moonlight, .5f)は半透明の月光色</example>
        private static Color32 Fade(Color32 color, float strength) =>
            new(color.r, color.g, color.b, (byte)(color.a * Mathf.Clamp01(strength)));

        /// <summary>上から見た水面を描く　波の筋と中央の明るみを付ける</summary>
        /// <returns>82x82ドットの水面</returns>
        /// <example>Openで一度だけ作る</example>
        private Sprite WaterSprite()
        {
            Color32[] sea = { new(9, 34, 52, 255), new(13, 48, 70, 255), new(19, 66, 92, 255), new(36, 98, 126, 255) };
            return Bake(WaterDots, WaterDots, (x, y) =>
            {
                float u = DistanceFromCenter(x, y, WaterDots);
                if (u > 1.005f) return Clear;
                float wave = Mathf.Sin(x * .35f + Mathf.Sin(y * .3f) * 1.6f) + Mathf.Sin(y * .55f) * .6f;
                int tone = 1 + (wave > .7f ? 1 : 0) + (wave > 1.3f ? 1 : 0) - (wave < -.9f ? 1 : 0) - (u > .9f ? 1 : 0);
                return sea[Mathf.Clamp(tone, 0, 3)];
            }, FilterMode.Point);
        }

        /// <summary>アタリの帯、金の縁と飾りを描く</summary>
        /// <returns>96x96ドットの帯と縁</returns>
        /// <example>Openで一度だけ作る</example>
        private Sprite FrameSprite()
        {
            float step = 1 / DotsPerRadius;
            Color32 gold = new(201, 161, 74, 255), goldDark = new(168, 130, 47, 255), light = new(243, 210, 122, 255), shine = new(255, 242, 196, 255), seam = new(107, 78, 31, 255);
            var texture = Bake(FrameDots, FrameDots, (x, y) =>
            {
                float u = DistanceFromCenter(x, y, FrameDots);
                bool checker = (x + y) % 2 == 0;

                // 帯の外周を墨で縁取り、大当たりの範囲は境目を付けて明るい金にする
                if (u >= _round.Inner && u <= _round.Outer)
                {
                    if ((u >= _round.GreatInner - step && u < _round.GreatInner) || (u > _round.GreatOuter && u <= _round.GreatOuter + step)) return seam;
                    bool great = u >= _round.GreatInner && u <= _round.GreatOuter;
                    return great ? (checker ? shine : light) : (checker ? gold : goldDark);
                }
                if ((u >= _round.Inner - step && u < _round.Inner) || (u > _round.Outer && u <= _round.Outer + step)) return Ink;

                // 水面の縁は左上を明るくした金の環
                if (u > 1.005f && u <= 1.005f + step * 4)
                {
                    float ring = (u - 1.005f) / step;
                    if (ring < 1 || ring >= 3) return Ink;
                    return x + (FrameDots - y) < FrameDots ? light : goldDark;
                }
                return Clear;
            }, FilterMode.Point);

            // 東西南北と斜めに菱形の飾りを置く
            var pixels = texture.texture.GetPixels32();
            for (int i = 0; i < 8; i++)
            {
                float angle = i * Mathf.PI / 4;
                float r = (1.005f + step * 2) * DotsPerRadius;
                int cx = Mathf.RoundToInt(FrameDots / 2f + Mathf.Cos(angle) * r - .5f), cy = Mathf.RoundToInt(FrameDots / 2f + Mathf.Sin(angle) * r - .5f);
                int size = i % 2 == 0 ? 3 : 2;
                for (int dy = -size - 1; dy <= size + 1; dy++)
                for (int dx = -size - 1; dx <= size + 1; dx++)
                {
                    int d = Mathf.Abs(dx) + Mathf.Abs(dy);
                    if (d > size + 1) continue;
                    int px = cx + dx, py = cy + dy;
                    if (px < 0 || py < 0 || px >= FrameDots || py >= FrameDots) continue;
                    pixels[py * FrameDots + px] = d == size + 1 ? Ink : d == 0 ? shine : light;
                }
            }
            texture.texture.SetPixels32(pixels);
            texture.texture.Apply(false, false);
            return texture;
        }

        /// <summary>上から見た赤白のウキを描く</summary>
        /// <returns>11x11ドットのウキ</returns>
        /// <example>Openで一度だけ作る</example>
        private Sprite FloatSprite() => FromMap(new[]
        {
            "...kkkkk...",
            "..kRRRRRk..",
            ".kRrrRRRRk.",
            "kRrRRRRRRRk",
            "kRRRwwwRRRk",
            "kRRwwkwwRRk",
            "kRRRwwwRRRk",
            "kRRRRRRRRDk",
            ".kRRRRRRDk.",
            "..kRDDDDk..",
            "...kkkkk...",
        }, new Dictionary<char, Color32>
        {
            ['k'] = new(18, 10, 4, 255), ['R'] = new(228, 85, 59, 255), ['r'] = new(255, 155, 124, 255),
            ['D'] = new(168, 50, 42, 255), ['w'] = new(255, 246, 232, 255),
        }, FilterMode.Point);

        /// <summary>水底を回る魚の影を描く　ぼかすため線形補間で表示する</summary>
        /// <returns>7x16ドットの頭が上向きの魚影</returns>
        /// <example>Openで一度だけ作る</example>
        private Sprite FishSprite() => FromMap(new[]
        {
            "...sss.",
            "..sssss",
            ".sssssss",
            ".sssssss",
            "ssssssss",
            "ssssssss",
            ".sssssss",
            ".sssssss",
            "..sssss.",
            "..sssss.",
            "...sss..",
            "...sss..",
            "....s...",
            "...sss..",
            "..sssss.",
            ".ss...ss",
        }, new Dictionary<char, Color32> { ['s'] = Shadow }, FilterMode.Bilinear);

        /// <summary>操作説明の羊皮紙と決定キーの札を描く</summary>
        /// <returns>120x15ドットの札</returns>
        /// <example>Openで一度だけ作る</example>
        private Sprite PlateSprite()
        {
            const int w = 120, h = 15;
            Color32 paper = new(240, 222, 178, 255), paperShade = new(216, 191, 136, 255), key = new(255, 246, 232, 255), keyShade = new(184, 194, 216, 255), gold = new(226, 189, 98, 255);
            return Bake(w, h, (x, y) =>
            {
                // 端は菱形の金具、中は羊皮紙と下端の影
                int end = Mathf.Min(x, w - 1 - x);
                int fromMiddle = Mathf.Abs(y - h / 2);
                if (end < 4) return end + fromMiddle == 3 ? Ink : end + fromMiddle < 3 ? gold : Clear;
                if (y == 0 || y == h - 1 || x == 4 || x == w - 5) return Ink;

                // 右端に決定キーの札を置く
                if (x >= w - 21 && x <= w - 9 && y >= 2 && y <= h - 3)
                {
                    if (x == w - 21 || x == w - 9 || y == h - 3) return Ink;
                    return y <= 3 ? keyShade : key;
                }
                return y <= 2 ? paperShade : paper;
            }, FilterMode.Point);
        }

        /// <summary>文字列の地図からドット絵を作る</summary>
        /// <param name="rows">上の行から並べた絵　.は透明</param>
        /// <param name="palette">文字ごとの色</param>
        /// <param name="filter">拡大時の補間</param>
        /// <returns>作成したスプライト</returns>
        /// <example>FromMap(new[] { "kk" }, palette, FilterMode.Point)</example>
        private Sprite FromMap(string[] rows, Dictionary<char, Color32> palette, FilterMode filter)
        {
            int w = 0;
            foreach (var row in rows) w = Mathf.Max(w, row.Length);
            return Bake(w, rows.Length, (x, y) =>
            {
                var row = rows[rows.Length - 1 - y];
                return x < row.Length && palette.TryGetValue(row[x], out var c) ? c : Clear;
            }, filter);
        }

        /// <summary>ドットごとの色を計算してスプライトを作り、破棄対象に登録する</summary>
        /// <param name="w">横のドット数</param>
        /// <param name="h">縦のドット数</param>
        /// <param name="paint">左下を原点としたドットの色</param>
        /// <param name="filter">拡大時の補間</param>
        /// <returns>作成したスプライト</returns>
        /// <example>Bake(8, 8, (x, y) => Color.white, FilterMode.Point)</example>
        private Sprite Bake(int w, int h, System.Func<int, int, Color32> paint, FilterMode filter)
        {
            var texture = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = filter, wrapMode = TextureWrapMode.Clamp, name = "波紋合わせの素材" };
            var pixels = new Color32[w * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                pixels[y * w + x] = paint(x, y);
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            var sprite = Sprite.Create(texture, new Rect(0, 0, w, h), Vector2.one * 0.5f, 100, 0, SpriteMeshType.FullRect);
            _textures.Add(texture);
            _sprites.Add(sprite);
            return sprite;
        }

        /// <summary>スプライトを4倍の大きさで配置する</summary>
        /// <param name="parent">親要素</param>
        /// <param name="label">階層上の名前</param>
        /// <param name="sprite">表示する素材</param>
        /// <param name="position">中心位置</param>
        /// <param name="dots">正方形の一辺のドット数、0なら素材の寸法</param>
        /// <returns>作成した画像</returns>
        /// <example>Picture(root, "水面", sprite, Vector2.zero, 82)</example>
        private Image Picture(Transform parent, string label, Sprite sprite, Vector2 position, int dots)
        {
            var image = new GameObject(label, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.rectTransform.SetParent(parent, false);
            image.rectTransform.anchoredPosition = position;
            image.rectTransform.sizeDelta = dots > 0 ? Vector2.one * dots * Dot : sprite.rect.size * Dot;
            image.sprite = sprite;
            image.raycastTarget = false;
            return image;
        }

        /// <summary>羊皮紙の上に濃い茶色の文字を置く</summary>
        /// <param name="parent">親要素</param>
        /// <param name="font">設定の書体</param>
        /// <param name="text">表示する文字</param>
        /// <param name="position">中心位置</param>
        /// <param name="size">表示範囲</param>
        /// <param name="fontSize">文字サイズ</param>
        /// <returns>作成した文字</returns>
        /// <example>Label(root, font, "J", position, size, 24)</example>
        private static Text Label(Transform parent, Font font, string text, Vector2 position, Vector2 size, int fontSize)
        {
            var label = new GameObject("操作説明", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            label.rectTransform.SetParent(parent, false);
            label.rectTransform.anchoredPosition = position;
            label.rectTransform.sizeDelta = size;
            label.font = font;
            label.fontSize = fontSize;
            label.color = new Color32(74, 38, 20, 255);
            label.text = text;
            label.raycastTarget = false;
            return label;
        }

        /// <summary>ドットの中心から円の中心までの距離を正規化半径で返す</summary>
        /// <param name="x">横のドット位置</param>
        /// <param name="y">縦のドット位置</param>
        /// <param name="dots">素材の一辺のドット数</param>
        /// <returns>水面の半径を1とした距離</returns>
        /// <example>DistanceFromCenter(41, 41, 82)は0付近</example>
        private static float DistanceFromCenter(int x, int y, int dots) =>
            Vector2.Distance(new Vector2(x + .5f, y + .5f), Vector2.one * dots / 2f) / DotsPerRadius;

        /// <summary>各頂点の方向を全プレイで共有する</summary>
        /// <returns>円周上の単位ベクトル</returns>
        /// <example>Directionsの初期化時に一度だけ呼ぶ</example>
        private static Vector2[] BuildDirections()
        {
            var directions = new Vector2[Segments];
            for (int i = 0; i < Segments; i++)
            {
                float angle = i * 2 * Mathf.PI / Segments;
                directions[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            }
            return directions;
        }

        /// <summary>円形の帯を現在のメッシュに追加する</summary>
        /// <param name="vh">描画用の頂点バッファ</param>
        /// <param name="inner">内側半径</param>
        /// <param name="outer">外側半径</param>
        /// <param name="tint">帯の色</param>
        /// <example>Ring(vh, 0, .1f, Color.white)で円盤を描く</example>
        private void Ring(VertexHelper vh, float inner, float outer, Color32 tint)
        {
            int start = vh.currentVertCount;
            float scale = DotsPerRadius * Dot;
            for (int i = 0; i < Segments; i++)
            {
                var dir = Directions[i] * scale;
                vh.AddVert(dir * Mathf.Max(0, inner), tint, Vector2.zero);
                vh.AddVert(dir * outer, tint, Vector2.zero);
                int a = start + i * 2, b = start + ((i + 1) % Segments) * 2;
                vh.AddTriangle(a, b, a + 1);
                vh.AddTriangle(a + 1, b, b + 1);
            }
        }
    }
}
