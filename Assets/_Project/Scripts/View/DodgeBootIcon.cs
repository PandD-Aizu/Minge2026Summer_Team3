using UnityEngine;
using UnityEngine.UI;

/// <summary>回避の準備状態を靴の絵で示すHUD用の図形</summary>
public sealed class DodgeBootIcon : MaskableGraphic
{
    [SerializeField] private Color32 _outline = new Color32(49, 34, 23, 255);
    [SerializeField] private Color32 _readyLeather = new Color32(194, 126, 58, 255);
    [SerializeField] private Color32 _cooldownLeather = new Color32(108, 112, 111, 255);
    [SerializeField] private Color32 _readyLight = new Color32(250, 200, 116, 255);
    [SerializeField] private Color32 _cooldownLight = new Color32(164, 169, 166, 255);
    [SerializeField] private Color32 _netShadow = new Color32(55, 42, 28, 235);
    [SerializeField] private Color32 _netRope = new Color32(249, 208, 133, 255);

    private bool _ready = true;
    private float _netCoverage;

    /// <summary>靴を覆う網の割合を設定する 0で非表示、1で全体を覆う</summary>
    /// <param name="value">残り待機時間の割合</param>
    /// <example>回復進捗がprogressなら1f - progressを設定する</example>
    public float NetCoverage
    {
        get => _netCoverage;
        set
        {
            float coverage = Mathf.Round(Mathf.Clamp01(value) * 48f) / 48f;
            if (_netCoverage == coverage) return;
            _netCoverage = coverage;
            SetVerticesDirty();
        }
    }

    /// <summary>使用可能なら明るい色で描画する</summary>
    public bool Ready
    {
        get => _ready;
        set
        {
            if (_ready == value) return;
            _ready = value;
            SetVerticesDirty();
        }
    }

    /// <summary>靴底、革、ひもをUIの範囲に描く</summary>
    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        var outline = _outline;
        var leather = _ready ? _readyLeather : _cooldownLeather;
        var light = _ready ? _readyLight : _cooldownLight;

        // 外周と靴底
        Quad(mesh, outline, new Vector2(.10f,.13f), new Vector2(.92f,.13f), new Vector2(.92f,.25f), new Vector2(.10f,.25f));
        Quad(mesh, outline, new Vector2(.12f,.23f), new Vector2(.49f,.23f), new Vector2(.46f,.88f), new Vector2(.12f,.88f));
        Quad(mesh, outline, new Vector2(.40f,.23f), new Vector2(.92f,.23f), new Vector2(.85f,.43f), new Vector2(.43f,.56f));

        // 革と折り返し
        Quad(mesh, leather, new Vector2(.17f,.27f), new Vector2(.46f,.27f), new Vector2(.41f,.81f), new Vector2(.17f,.81f));
        Quad(mesh, leather, new Vector2(.43f,.27f), new Vector2(.86f,.27f), new Vector2(.80f,.39f), new Vector2(.43f,.51f));
        Quad(mesh, light, new Vector2(.12f,.76f), new Vector2(.46f,.76f), new Vector2(.46f,.85f), new Vector2(.12f,.85f));
        Quad(mesh, light, new Vector2(.15f,.18f), new Vector2(.88f,.18f), new Vector2(.88f,.21f), new Vector2(.15f,.21f));

        // ひも
        for (int i = 0; i < 3; i++)
        {
            float x = .36f + i * .075f;
            float y = .65f - i * .08f;
            Quad(mesh, light, new Vector2(x,y), new Vector2(x+.11f,y-.035f),
                new Vector2(x+.11f,y+.005f), new Vector2(x,y+.04f));
        }

        // 待機中だけ靴の輪郭に網を重ねる
        if (_netCoverage > 0f) DrawNet(mesh);
    }

    /// <summary>靴の形に合わせて網目と上端のひもを描く</summary>
    /// <param name="mesh">UIの描画先</param>
    private void DrawNet(VertexHelper mesh)
    {
        float top = .13f + .75f * _netCoverage;
        var shadow = _netShadow;
        var rope = _netRope;

        // 縦糸を少し湾曲させて袋状の網を表す
        for (int i = 1; i < 8; i++)
        {
            float x = .10f + i * .105f;
            Vector2 previous = new Vector2(x, .13f);
            for (int step = 1; step <= 12; step++)
            {
                float t = step / 12f;
                Vector2 next = new Vector2(x + .045f * Mathf.Sin(t * Mathf.PI), .13f + .75f * t);
                NetLine(mesh, previous, next, top, shadow, rope, .009f);
                previous = next;
            }
        }

        // 横糸と網の上端を描く
        for (int i = 1; i < 5; i++)
        {
            float y = .13f + .15f * i;
            Vector2 previous = new Vector2(.10f, y);
            for (int step = 1; step <= 12; step++)
            {
                float t = step / 12f;
                Vector2 next = new Vector2(.82f * t + .10f, y - .035f * Mathf.Sin(t * Mathf.PI));
                NetLine(mesh, previous, next, top, shadow, rope, .009f);
                previous = next;
            }
        }

        NetLine(mesh, new Vector2(.10f, top), new Vector2(.92f, top), top, shadow, rope, .022f);

        // 靴の履き口に網枠を重ねる
        Vector2 rimPrevious = new Vector2(.44f, .815f);
        for (int i = 1; i <= 24; i++)
        {
            float angle = i * Mathf.PI * 2f / 24f;
            Vector2 rimNext = new Vector2(.29f + .15f * Mathf.Cos(angle), .815f + .055f * Mathf.Sin(angle));
            NetLine(mesh, rimPrevious, rimNext, top, shadow, rope, .014f);
            rimPrevious = rimNext;
        }
    }

    /// <summary>線分を靴の輪郭と網の高さで切り取り、縁と糸を描く</summary>
    /// <param name="mesh">UIの描画先</param>
    /// <param name="a">線分の始点</param>
    /// <param name="b">線分の終点</param>
    /// <param name="top">網の上端</param>
    /// <param name="shadow">糸の縁の色</param>
    /// <param name="rope">糸の色</param>
    /// <param name="width">糸の半幅</param>
    private void NetLine(VertexHelper mesh, Vector2 a, Vector2 b, float top, Color32 shadow, Color32 rope, float width)
    {
        // 網の上端より高い部分を切り取る
        if (a.y > top && b.y > top) return;
        if (a.y > top) a = Vector2.Lerp(a, b, (top - a.y) / (b.y - a.y));
        if (b.y > top) b = Vector2.Lerp(b, a, (top - b.y) / (a.y - b.y));

        // 短い区間ごとに輪郭内か判定する
        int parts = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / .035f));
        for (int i = 0; i < parts; i++)
        {
            Vector2 start = Vector2.Lerp(a, b, i / (float)parts);
            Vector2 end = Vector2.Lerp(a, b, (i + 1f) / parts);
            if (!InsideBoot((start + end) * .5f)) continue;
            Stroke(mesh, start, end, width * 1.65f, shadow);
            Stroke(mesh, start, end, width, rope);
        }
    }

    /// <summary>靴の外周内に点があるか調べる</summary>
    /// <param name="p">正規化したUI座標</param>
    /// <returns>靴の内側ならtrue</returns>
    private static bool InsideBoot(Vector2 p)
    {
        if (p.x < .10f || p.x > .92f || p.y < .13f) return false;
        if (p.y <= .25f) return true;
        if (p.x <= .46f) return p.x >= .12f && p.y <= .88f;
        float upper = Mathf.Lerp(.55f, .43f, Mathf.InverseLerp(.49f, .85f, p.x));
        if (p.x > .85f) upper = Mathf.Lerp(.43f, .25f, Mathf.InverseLerp(.85f, .92f, p.x));
        return p.y <= upper;
    }

    /// <summary>正規化座標の線分を四角形として追加する</summary>
    /// <param name="mesh">UIの描画先</param>
    /// <param name="a">始点</param>
    /// <param name="b">終点</param>
    /// <param name="width">線の半幅</param>
    /// <param name="color">線の色</param>
    private void Stroke(VertexHelper mesh, Vector2 a, Vector2 b, float width, Color32 color)
    {
        Vector2 direction = b - a;
        if (direction.sqrMagnitude < .00000001f) return;
        Vector2 side = new Vector2(-direction.y, direction.x).normalized * width;
        Quad(mesh, color, a - side, b - side, b + side, a + side);
    }

    /// <summary>正規化した四角形をUI座標へ変換して追加する</summary>
    private void Quad(VertexHelper mesh, Color32 tint, Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        Rect rect = rectTransform.rect;
        int start = mesh.currentVertCount;
        AddPoint(mesh, rect, a, tint);
        AddPoint(mesh, rect, b, tint);
        AddPoint(mesh, rect, c, tint);
        AddPoint(mesh, rect, d, tint);
        mesh.AddTriangle(start, start + 1, start + 2);
        mesh.AddTriangle(start, start + 2, start + 3);
    }

    /// <summary>正規化座標の頂点をUIメッシュへ追加する</summary>
    /// <param name="mesh">UIの描画先</param>
    /// <param name="rect">描画範囲</param>
    /// <param name="point">正規化した座標</param>
    /// <param name="tint">頂点色</param>
    private static void AddPoint(VertexHelper mesh, Rect rect, Vector2 point, Color32 tint)
    {
        mesh.AddVert(new Vector3(rect.xMin + point.x * rect.width, rect.yMin + point.y * rect.height, 0f), tint, Vector2.zero);
    }
}
