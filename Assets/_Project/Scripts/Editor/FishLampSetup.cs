using _Project.Scripts.Data;
using _Project.Scripts.Data.Gear;
using _Project.Scripts.Data.Item;
using UnityEditor;
using UnityEngine;
using Upgrades;

/// <summary>集魚灯の強化定義と道具画面用の表示定義を登録する</summary>
public static class FishLampSetup
{
    private const string GearPath = "Assets/_Project/SO/Item/Gear/SO_Gear_4002_FishLamp.asset";
    private const string IconPath = "Assets/_Project/SO/Item/Gear/FishLampIcon.png";
    private const string TorchImagePath = "Assets/_Project/Graphics/Items/Materials/taimatsu_tmp_AI.png";
    private const string UpgradePath = "Assets/_Project/AddressableAssets/Economy/Upgrades/FishLamp.asset";
    private const string PrefabPath = "Assets/_Project/Prefab/FishLamp.prefab";

    /// <summary>既存のIDを検査して不足する集魚灯アセットを作成する</summary>
    [MenuItem("Tools/Economy/Setup Fish Lamp")]
    public static void Run()
    {
        var economy = AssetDatabase.LoadAssetAtPath<EconomyAssets>(
            "Assets/_Project/AddressableAssets/Economy/EconomyAssets.asset");
        var catalog = AssetDatabase.LoadAssetAtPath<ItemCatalog>("Assets/_Project/SO/Item/ItemCatalog.asset");
        var gear = AssetDatabase.LoadAssetAtPath<GearDefinition>(GearPath);
        var upgrade = AssetDatabase.LoadAssetAtPath<UpgradeDefinition>(UpgradePath);
        if (catalog == null || economy == null) throw new System.InvalidOperationException("経済データがない");
        foreach (var item in catalog.Items)
            if (item != null && item.ItemId == 4002 && item != gear)
                throw new System.InvalidOperationException("道具ID 4002 は使用済み");
        foreach (var entry in economy.Upgrades)
            if (entry != null && entry.Id == 6 && entry != upgrade)
                throw new System.InvalidOperationException("強化ID 6 は使用済み");

        var icon = AssetDatabase.LoadAssetAtPath<Sprite>(TorchImagePath);
        if (icon == null) throw new System.InvalidOperationException("松明の画像がない");
        if (gear == null)
        {
            gear = ScriptableObject.CreateInstance<GearDefinition>();
            var data = new SerializedObject(gear);
            data.FindProperty("itemId").intValue = 4002;
            data.FindProperty("itemName").stringValue = "集魚灯";
            data.FindProperty("description").stringValue = "釣り場の岸に設置すると、光に魚が集まる";
            data.FindProperty("_gearImage").objectReferenceValue = icon;
            data.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(gear, GearPath);
        }
        if (upgrade == null)
        {
            upgrade = ScriptableObject.CreateInstance<UpgradeDefinition>();
            var data = new SerializedObject(upgrade);
            data.FindProperty("_id").intValue = 6;
            data.FindProperty("_displayName").stringValue = "集魚灯";
            data.FindProperty("_description").stringValue = "岸に設置するとゲーム内1時間ごとに魚が集まる\n最大3匹をまとめて回収できる";
            data.FindProperty("_effect").enumValueIndex = (int)UpgradeEffect.FishLamp;
            data.FindProperty("_icon").objectReferenceValue = icon;
            data.FindProperty("_maxLevel").intValue = 1;
            var stages = data.FindProperty("_stages");
            stages.arraySize = 1;
            stages.GetArrayElementAtIndex(0).FindPropertyRelative("_price").intValue = 100;
            stages.GetArrayElementAtIndex(0).FindPropertyRelative("_effectAmount").floatValue = 0;
            data.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(upgrade, UpgradePath);
        }
        Append(catalog, "_items", gear);
        Append(economy, "_upgrades", upgrade);
        var prefab = CreateLampPrefab();
        var economyData = new SerializedObject(economy);
        economyData.FindProperty("_fishLampPrefab").objectReferenceValue = prefab;
        economyData.ApplyModifiedPropertiesWithoutUndo();
        UpdateVisuals();
        AssetDatabase.SaveAssets();
    }

    /// <summary>集魚灯の絵と橙色の光を既存の定義とPrefabへ反映する</summary>
    [MenuItem("Tools/Economy/Update Fish Lamp Visuals")]
    public static void UpdateVisuals()
    {
        var icon = AssetDatabase.LoadAssetAtPath<Sprite>(TorchImagePath);
        var gear = AssetDatabase.LoadAssetAtPath<GearDefinition>(GearPath);
        var upgrade = AssetDatabase.LoadAssetAtPath<UpgradeDefinition>(UpgradePath);
        if (icon == null || gear == null || upgrade == null)
            throw new System.InvalidOperationException("集魚灯の画像か定義がない");

        var gearData = new SerializedObject(gear);
        gearData.FindProperty("_gearImage").objectReferenceValue = icon;
        gearData.ApplyModifiedPropertiesWithoutUndo();
        var upgradeData = new SerializedObject(upgrade);
        upgradeData.FindProperty("_icon").objectReferenceValue = icon;
        upgradeData.ApplyModifiedPropertiesWithoutUndo();

        CreateLampPrefab();
        var root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            while (root.transform.childCount > 0)
                Object.DestroyImmediate(root.transform.GetChild(0).gameObject);

            var picture = new GameObject("松明の絵", typeof(SpriteRenderer));
            picture.transform.SetParent(root.transform, false);
            var renderer = picture.GetComponent<SpriteRenderer>();
            renderer.sprite = icon;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            float scale = 1.6f / icon.bounds.size.y;
            picture.transform.localScale = Vector3.one * scale;
            picture.transform.localPosition = Vector3.up * 0.8f;

            var light = new GameObject("水面の光", typeof(Light)).GetComponent<Light>();
            light.transform.SetParent(root.transform, false);
            light.transform.localPosition = Vector3.up * 1.15f;
            light.type = LightType.Point;
            light.color = new Color(1f, 0.48f, 0.12f);
            light.range = 8f;
            light.intensity = 4f;
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }

        AssetDatabase.SaveAssets();
    }

    /// <summary>岸に置く灯りのプレハブを作成し、既存ならそのまま使う</summary>
    private static GameObject CreateLampPrefab()
    {
        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (existing != null) return existing;
        var metal = CreateMaterial("FishLampMetal", new Color(0.13f, 0.22f, 0.23f));
        var glow = CreateMaterial("FishLampGlow", new Color(0.15f, 1f, 0.83f));
        var root = new GameObject("集魚灯");
        try
        {
            AddPart(root, PrimitiveType.Cylinder, "支柱", 0.55f, new Vector3(0.09f, 0.55f, 0.09f), metal);
            AddPart(root, PrimitiveType.Sphere, "灯り", 1.15f, Vector3.one * 0.4f, glow);
            var light = new GameObject("水面の光", typeof(Light)).GetComponent<Light>();
            light.transform.SetParent(root.transform, false);
            light.transform.localPosition = Vector3.up;
            light.type = LightType.Point;
            light.color = new Color(0.15f, 1f, 0.83f);
            light.range = 8f;
            light.intensity = 4f;
            return PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally { Object.DestroyImmediate(root); }
    }

    /// <summary>灯り用の共有マテリアルを作成する</summary>
    private static Material CreateMaterial(string name, Color color)
    {
        string path = "Assets/_Project/Prefab/" + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null) return material;
        material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        material.SetColor("_BaseColor", color);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    /// <summary>当たり判定を持たない灯りの部品を配置する</summary>
    private static void AddPart(GameObject root, PrimitiveType type, string name, float height, Vector3 scale, Material material)
    {
        var part = GameObject.CreatePrimitive(type);
        part.name = name;
        part.transform.SetParent(root.transform, false);
        part.transform.localPosition = Vector3.up * height;
        part.transform.localScale = scale;
        Object.DestroyImmediate(part.GetComponent<Collider>());
        part.GetComponent<Renderer>().sharedMaterial = material;
    }

    /// <summary>配列に存在しない参照を一度だけ追加する</summary>
    private static void Append(Object owner, string field, Object value)
    {
        var data = new SerializedObject(owner);
        var array = data.FindProperty(field);
        for (int i = 0; i < array.arraySize; i++)
            if (array.GetArrayElementAtIndex(i).objectReferenceValue == value) return;
        int index = array.arraySize++;
        array.GetArrayElementAtIndex(index).objectReferenceValue = value;
        data.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(owner);
    }

    /// <summary>道具一覧用の青緑の灯りを描いてSpriteとして読み込む</summary>
    private static void CreateIcon()
    {
        var texture = new Texture2D(64, 64, TextureFormat.RGBA32, false);
        var clear = new Color(0, 0, 0, 0);
        var metal = new Color(0.16f, 0.25f, 0.27f);
        var glow = new Color(0.12f, 0.95f, 0.76f);
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
        {
            float dx = x - 32;
            bool orb = dx * dx + (y - 43) * (y - 43) < 115;
            bool frame = (Mathf.Abs(dx) < 3 && y >= 9 && y <= 35)
                || (Mathf.Abs(dx) < 12 && y >= 7 && y <= 11)
                || (Mathf.Abs(dx) < 13 && y >= 54 && y <= 57);
            texture.SetPixel(x, y, orb ? glow : frame ? metal : clear);
        }
        texture.Apply();
        System.IO.File.WriteAllBytes(IconPath, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(IconPath);
        var importer = (TextureImporter)AssetImporter.GetAtPath(IconPath);
        importer.textureType = TextureImporterType.Sprite;
        importer.filterMode = FilterMode.Point;
        importer.SaveAndReimport();
    }
}
