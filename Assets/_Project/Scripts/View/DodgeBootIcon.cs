using UnityEngine;
using UnityEngine.UI;

/// <summary>回避の準備状態を靴の絵で示すHUD用の図形</summary>
public sealed class DodgeBootIcon : MaskableGraphic
{
    private bool _ready = true;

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
        var outline = new Color32(49, 34, 23, 255);
        var leather = _ready ? new Color32(194, 126, 58, 255) : new Color32(108, 112, 111, 255);
        var light = _ready ? new Color32(250, 200, 116, 255) : new Color32(164, 169, 166, 255);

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
    }

    /// <summary>正規化した四角形をUI座標へ変換して追加する</summary>
    private void Quad(VertexHelper mesh, Color32 tint, Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        Rect rect = rectTransform.rect;
        int start = mesh.currentVertCount;
        foreach (var p in new[] { a, b, c, d })
            mesh.AddVert(new Vector3(rect.xMin + p.x * rect.width, rect.yMin + p.y * rect.height, 0f), tint, Vector2.zero);
        mesh.AddTriangle(start, start + 1, start + 2);
        mesh.AddTriangle(start, start + 2, start + 3);
    }
}
