using System.IO;
using AutoNets.Visual;
using _Project.Scripts.Data;
using _Project.Scripts.Data.Item;
using UnityEditor;
using UnityEngine;

/// <summary>自動網の材質、網目テクスチャ、商品アイコンを作り、網Prefabへ見た目を組み込む</summary>
/// <remarks>何度実行しても同じ結果になる 材質と網目画像は毎回この定義へ揃え、商品アイコンは既存を上書きしない</remarks>
public static class AutoNetVisualBuilder
{
    private const string Directory = "Assets/_Project/Prefab/AutoNet";
    private const string MaterialDirectory = Directory + "/Materials";
    private const string IconDirectory = "Assets/_Project/AddressableAssets/Economy/AutoNetIcons";
    private const string PrefabPath = Directory + "/AutoNet.prefab";
    private const string CatalogPath = "Assets/_Project/SO/Item/ItemCatalog.asset";
    private const string EconomyPath = "Assets/_Project/AddressableAssets/Economy/EconomyAssets.asset";

    /// <summary>材質・アイコン・Prefabの見た目をまとめて更新する</summary>
    /// <example>Unity -batchmode -executeMethod AutoNetVisualBuilder.Run</example>
    [MenuItem("Tools/Fishing/Build Auto Net Visuals")]
    public static void Run()
    {
        EnsureFolder(Directory);
        EnsureFolder(MaterialDirectory);
        EnsureFolder(IconDirectory);

        // 既存の釣りの浮きや松明と同じURP Litで揃える　夜の明かりは松明に任せ、自己発光はさせない
        var wood = LitMaterial("M_AutoNetWood", new Color(0.42f, 0.29f, 0.18f), 0.15f);
        var rope = LitMaterial("M_AutoNetRope", new Color(0.86f, 0.78f, 0.58f), 0.1f);
        var buoy = LitMaterial("M_AutoNetBuoy", new Color(0.9f, 0.18f, 0.1f), 0.45f);
        var cap = LitMaterial("M_AutoNetBuoyCap", new Color(0.96f, 0.95f, 0.9f), 0.4f);
        var net = NetMaterial();
        var shadow = ShadowMaterial();
        var splash = SplashMaterial();

        AssignIcons();
        AssemblePrefab(wood, rope, net, buoy, cap, shadow, splash);
        AssetDatabase.SaveAssets();
        Debug.Log("AUTO NET VISUALS READY");
    }

    /// <summary>網Prefabに見た目の組み立てを追加し、子オブジェクトを焼き込む</summary>
    /// <param name="wood">杭</param><param name="rope">ロープ</param><param name="net">網</param><param name="buoy">浮き</param>
    /// <param name="cap">浮きの帯</param><param name="shadow">魚影</param><param name="splash">しぶき</param>
    /// <example>Runから呼ぶ</example>
    private static void AssemblePrefab(Material wood, Material rope, Material net, Material buoy, Material cap,
        Material shadow, Material splash)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) == null)
        {
            Debug.LogWarning("AutoNet.prefabが無いため見た目の組み込みを省略した 先にTools/Economy/Create Auto Net Assetsを実行する");
            return;
        }
        var root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            // ロジック側が置いた仮の形状を外し、組み立てた見た目に置き換える
            var placeholder = root.transform.Find("Placeholder");
            if (placeholder != null) Object.DestroyImmediate(placeholder.gameObject);

            var rig = root.GetComponent<AutoNetRig>() ?? root.AddComponent<AutoNetRig>();
            var economy = AssetDatabase.LoadAssetAtPath<EconomyAssets>(EconomyPath);
            rig.Configure(wood, rope, net, buoy, cap, shadow, splash, economy != null ? economy.Font : null);

            // 以前の組み立てで保存された形状の値を、見やすさ調整後の値へ揃える
            var shape = new SerializedObject(rig);
            shape.FindProperty("_postHeight").floatValue = 1.7f;
            shape.FindProperty("_netAbove").floatValue = 1.25f;
            shape.ApplyModifiedPropertiesWithoutUndo();
            rig.Rebuild();

            // 網の中のメッシュはPrefabのサブアセットとして保存する
            var filterOnNet = root.transform.Find("Rig/Net").GetComponent<MeshFilter>();
            var mesh = filterOnNet.sharedMesh;
            string meshPath = Directory + "/AutoNetMesh.asset";
            var savedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (savedMesh == null) AssetDatabase.CreateAsset(mesh, meshPath);
            else EditorUtility.CopySerialized(mesh, savedMesh);
            filterOnNet.sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    /// <summary>自動網・木材・石ころのアイコンを作って商品データへ設定する</summary>
    /// <example>Runから呼ぶ</example>
    private static void AssignIcons()
    {
        var catalog = AssetDatabase.LoadAssetAtPath<ItemCatalog>(CatalogPath);
        if (catalog == null) return;
        SetIcon(catalog.FindById(5000), "_toolImage", Icon("AutoNet", DrawNetIcon));
        SetIcon(catalog.FindById(4100), "_materialImage", Icon("Wood", DrawWoodIcon));
        SetIcon(catalog.FindById(4101), "_materialImage", Icon("Stone", DrawStoneIcon));
    }

    /// <summary>未設定のときだけアイコンを設定する</summary>
    /// <param name="item">対象の商品</param><param name="property">画像のシリアライズ名</param><param name="sprite">設定する画像</param>
    /// <example>SetIcon(net, "_toolImage", sprite)</example>
    private static void SetIcon(ItemDefinition item, string property, Sprite sprite)
    {
        if (item == null || sprite == null) return;
        var data = new SerializedObject(item);
        var image = data.FindProperty(property);
        if (image == null || image.objectReferenceValue != null) return;
        image.objectReferenceValue = sprite;
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>64px四方のアイコンを描いてSpriteとして読み込む</summary>
    /// <param name="name">ファイル名</param><param name="draw">x, yから色を返す描画関数</param>
    /// <returns>読み込んだSprite</returns>
    /// <example>Icon("Wood", DrawWoodIcon)</example>
    private static Sprite Icon(string name, System.Func<int, int, Color> draw)
    {
        string path = IconDirectory + "/" + name + ".png";
        if (!File.Exists(path))
        {
            var texture = new Texture2D(64, 64, TextureFormat.RGBA32, false);
            try
            {
                for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                    texture.SetPixel(x, y, draw(x, y));
                File.WriteAllBytes(path, texture.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
            AssetDatabase.ImportAsset(path);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.alphaIsTransparency = true;
            importer.filterMode = FilterMode.Point;
            importer.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    /// <summary>2本の杭の間に網目と赤い浮きを描く</summary>
    /// <param name="x">横</param><param name="y">縦</param><returns>画素の色</returns>
    /// <example>Icon("AutoNet", DrawNetIcon)</example>
    private static Color DrawNetIcon(int x, int y)
    {
        var post = new Color(0.45f, 0.3f, 0.18f);
        var mesh = new Color(0.9f, 0.85f, 0.7f);
        var water = new Color(0.25f, 0.55f, 0.8f, 0.55f);

        // 杭
        if ((x >= 6 && x <= 10 || x >= 53 && x <= 57) && y >= 8 && y <= 58) return post;

        // 浮き
        for (int i = 0; i < 3; i++)
        {
            int cx = 20 + i * 12, cy = 46;
            int dx = x - cx, dy = y - cy;
            if (dx * dx + dy * dy <= 16) return dy > 1 ? Color.white : new Color(0.9f, 0.18f, 0.1f);
        }

        // 袋状に絞った網目
        float v = (46f - y) / 34f;
        if (v >= 0f && v <= 1f)
        {
            float halfWidth = Mathf.Lerp(22f, 14f, v * v);
            float dxNet = x - 32f;
            if (Mathf.Abs(dxNet) <= halfWidth)
            {
                bool line = Mathf.Abs(Mathf.Repeat(dxNet + y, 7f)) < 1.2f || Mathf.Abs(Mathf.Repeat(dxNet - y, 7f)) < 1.2f;
                if (line) return mesh;
                if (y < 30) return water;
            }
        }

        // 浮きロープ
        if (y == 46 && x > 10 && x < 53) return mesh;
        return Color.clear;
    }

    /// <summary>年輪の見える丸太の断面を描く</summary>
    /// <param name="x">横</param><param name="y">縦</param><returns>画素の色</returns>
    /// <example>Icon("Wood", DrawWoodIcon)</example>
    private static Color DrawWoodIcon(int x, int y)
    {
        // 横倒しの丸太　胴体と手前の断面
        float bodyY = (y - 30f) / 15f;
        if (x >= 14 && x <= 50 && Mathf.Abs(bodyY) <= 1f)
        {
            float shade = 0.85f + 0.15f * (1f - Mathf.Abs(bodyY));
            bool grain = (x + (int)(bodyY * 5f)) % 9 == 0;
            return new Color(0.5f, 0.33f, 0.18f) * (grain ? 0.8f : shade);
        }
        float dx = (x - 50f) / 9f, dy = (y - 30f) / 15f;
        float r = Mathf.Sqrt(dx * dx + dy * dy);
        if (r <= 1f)
        {
            if (r > 0.86f) return new Color(0.4f, 0.25f, 0.13f);
            bool ring = Mathf.Repeat(r * 4f, 1f) < 0.22f;
            return ring ? new Color(0.72f, 0.52f, 0.3f) : new Color(0.88f, 0.7f, 0.45f);
        }
        return Color.clear;
    }

    /// <summary>丸みのある灰色の石を描く</summary>
    /// <param name="x">横</param><param name="y">縦</param><returns>画素の色</returns>
    /// <example>Icon("Stone", DrawStoneIcon)</example>
    private static Color DrawStoneIcon(int x, int y)
    {
        float dx = (x - 32f) / 22f, dy = (y - 26f) / 15f;
        float wobble = 0.08f * Mathf.Sin(Mathf.Atan2(dy, dx) * 5f);
        float r = Mathf.Sqrt(dx * dx + dy * dy);
        if (r > 1f + wobble) return Color.clear;

        // 左上から光が当たったような陰影と小さな斑点
        float light = Mathf.Clamp01(0.75f - dx * 0.25f + dy * 0.35f);
        var color = Color.Lerp(new Color(0.36f, 0.37f, 0.4f), new Color(0.78f, 0.78f, 0.76f), light);
        if ((x * 7 + y * 13) % 23 == 0) color *= 0.8f;
        if (r > 0.92f + wobble) color *= 0.7f;
        color.a = 1f;
        return color;
    }

    /// <summary>不透明のURP Lit材質を作り、既存なら色と発光の設定を定義どおりに更新する</summary>
    /// <param name="name">ファイル名</param><param name="color">基本色</param><param name="smoothness">滑らかさ</param>
    /// <returns>材質アセット</returns>
    /// <example>LitMaterial("M_AutoNetWood", brown, 0.15f)</example>
    private static Material LitMaterial(string name, Color color, float smoothness)
    {
        string path = MaterialDirectory + "/" + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        bool created = material == null;
        if (created) material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", smoothness);
        DisableEmission(material);
        if (created) AssetDatabase.CreateAsset(material, path);
        else EditorUtility.SetDirty(material);
        return material;
    }

    /// <summary>URP Litの自己発光を切る　以前の調整で付けた発光を残さないために使う</summary>
    /// <param name="material">対象の材質</param>
    /// <example>DisableEmission(wood)</example>
    private static void DisableEmission(Material material)
    {
        material.SetColor("_EmissionColor", Color.black);
        material.SetTexture("_EmissionMap", null);
        material.DisableKeyword("_EMISSION");
        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
    }

    /// <summary>網目テクスチャをアルファクリップで抜いた両面の材質を作る</summary>
    /// <returns>網の材質</returns>
    /// <example>Runから呼ぶ</example>
    private static Material NetMaterial()
    {
        string path = MaterialDirectory + "/M_AutoNetMesh.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        bool created = material == null;

        // 菱形の網目と結び目を描いたタイル画像　遠目でも線が潰れないよう太めに描き、毎回描き直す
        string texturePath = MaterialDirectory + "/T_AutoNetMesh.png";
        {
            var texture = new Texture2D(64, 64, TextureFormat.RGBA32, true);
            try
            {
                for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    int a = Mathf.Abs((x + y) % 32 - 16);
                    int b = Mathf.Abs((x - y + 64) % 32 - 16);
                    bool line = a >= 13 || b >= 13;
                    bool knot = a >= 12 && b >= 12;
                    float alpha = knot ? 1f : line ? 0.95f : 0f;
                    texture.SetPixel(x, y, new Color(0.97f, 0.93f, 0.8f, alpha));
                }
                File.WriteAllBytes(texturePath, texture.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
            AssetDatabase.ImportAsset(texturePath);
            var importer = (TextureImporter)AssetImporter.GetAtPath(texturePath);
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.mipmapEnabled = true;
            importer.SaveAndReimport();
        }

        if (created) material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath));
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_AlphaClip", 1f);
        material.SetFloat("_Cutoff", 0.5f);
        material.EnableKeyword("_ALPHATEST_ON");
        material.SetFloat("_Cull", 0f);
        material.SetFloat("_Smoothness", 0.05f);
        material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
        DisableEmission(material);
        if (created) AssetDatabase.CreateAsset(material, path);
        else EditorUtility.SetDirty(material);
        return material;
    }

    /// <summary>網の中の魚影に使う半透明の暗い材質を作る</summary>
    /// <returns>魚影の材質</returns>
    /// <example>Runから呼ぶ</example>
    private static Material ShadowMaterial()
    {
        string path = MaterialDirectory + "/M_AutoNetFishShadow.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null) return material;

        // 楕円形の柔らかい影
        string texturePath = MaterialDirectory + "/T_AutoNetFishShadow.png";
        if (!File.Exists(texturePath))
        {
            var texture = new Texture2D(64, 32, TextureFormat.RGBA32, false);
            try
            {
                for (int y = 0; y < 32; y++)
                for (int x = 0; x < 64; x++)
                {
                    float dx = (x - 26f) / 26f, dy = (y - 16f) / 12f;
                    float body = 1f - Mathf.Clamp01(dx * dx + dy * dy);
                    float tail = x > 48 && Mathf.Abs(y - 16) < (x - 46) * 0.8f ? 0.7f : 0f;
                    texture.SetPixel(x, y, new Color(0.03f, 0.08f, 0.12f, Mathf.Max(Mathf.SmoothStep(0f, 1f, body * 1.6f), tail) * 0.7f));
                }
                File.WriteAllBytes(texturePath, texture.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
            AssetDatabase.ImportAsset(texturePath);
            var importer = (TextureImporter)AssetImporter.GetAtPath(texturePath);
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.SaveAndReimport();
        }
        material = TransparentUnlit(AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath), Color.white);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    /// <summary>水しぶきの粒子に使う加算寄りの半透明材質を作る</summary>
    /// <returns>しぶきの材質</returns>
    /// <example>Runから呼ぶ</example>
    private static Material SplashMaterial()
    {
        string path = MaterialDirectory + "/M_AutoNetSplash.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null) return material;
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        material = new Material(shader);
        var particle = AssetDatabase.GetBuiltinExtraResource<Texture2D>("Default-Particle.psd");
        if (particle != null) material.SetTexture("_BaseMap", particle);
        material.SetFloat("_Surface", 1f);
        material.SetFloat("_Blend", 0f);
        material.SetOverrideTag("RenderType", "Transparent");
        material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_ZWrite", 0f);
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    /// <summary>テクスチャ付きの半透明Unlit材質を作る</summary>
    /// <param name="texture">基本テクスチャ</param><param name="color">乗算色</param>
    /// <returns>保存前の材質</returns>
    /// <example>TransparentUnlit(shadowTexture, Color.white)</example>
    private static Material TransparentUnlit(Texture2D texture, Color color)
    {
        var material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        material.SetTexture("_BaseMap", texture);
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Surface", 1f);
        material.SetFloat("_Blend", 0f);
        material.SetFloat("_Cull", 0f);
        material.SetOverrideTag("RenderType", "Transparent");
        material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_ZWrite", 0f);
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        return material;
    }

    /// <summary>親を含めてフォルダを作る</summary>
    /// <param name="path">Assetsから始まるフォルダパス</param>
    /// <example>EnsureFolder("Assets/_Project/Prefab/AutoNet")</example>
    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
