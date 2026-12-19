using System;
using System.Linq;
using _Project.Scripts.Data;
using _Project.Scripts.Data.Item;
using _Project.Scripts.Data.Material;
using _Project.Scripts.Data.Tool;
using _Project.Scripts.InteractableObject;
using AutoNets;
using LifetimeScopes;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>自動網の商品・設定・仮Prefabと釣り場の設置先を生成する</summary>
public static class AutoNetSetup
{
    private const string Economy = "Assets/_Project/AddressableAssets/Economy/";
    private const string PrefabFolder = "Assets/_Project/Prefab/AutoNet";
    private const string PrefabPath = PrefabFolder + "/AutoNet.prefab";
    private const string FishingScene = "Assets/_Project/Scenes/FishingStage.unity";

    /// <summary>経済アセットを揃えてから設置先を登録する</summary>
    /// <remarks>戻り値はなし</remarks>
    /// <example>Unity -batchmode -executeMethod AutoNetSetup.RunAll</example>
    public static void RunAll()
    {
        CreateAssets();
        PlaceAnchors();
    }

    /// <summary>未作成の商品と網の設定を生成し正規カタログに登録する</summary>
    /// <remarks>戻り値はなし</remarks>
    /// <example>Tools/Economy/Create Auto Net Assetsから実行する</example>
    [MenuItem("Tools/Economy/Create Auto Net Assets")]
    public static void CreateAssets()
    {
        var economy = AssetDatabase.LoadAssetAtPath<EconomyAssets>(Economy + "EconomyAssets.asset");
        RegisterItem<ToolDefinition>(economy.Items, "AutoNet", AutoNetSettings.NetId, "自動網", 300, "桟橋に設置すると2時間ごとに魚を捕獲する");
        RegisterItem<MaterialDefinition>(economy.Items, "Wood", AutoNetSettings.WoodId, "木材", 30, "自動網の強化に使う木材");
        RegisterItem<MaterialDefinition>(economy.Items, "Stone", AutoNetSettings.StoneId, "石ころ", 20, "自動網の強化に使う石ころ");

        // 初期値はSO側に持たせ、登録済みの参照と調整値を保持する
        var settings = AssetDatabase.LoadAssetAtPath<AutoNetSettings>(Economy + "AutoNetSettings.asset");
        if (settings == null)
        {
            settings = ScriptableObject.CreateInstance<AutoNetSettings>();
            AssetDatabase.CreateAsset(settings, Economy + "AutoNetSettings.asset");
        }
        BindIfEmpty(economy, "_autoNetSettings", settings);
        CreatePrefab();
        AssetDatabase.SaveAssets();
    }

    /// <summary>指定IDの商品を一度だけ作りカタログに加える</summary>
    /// <typeparam name="T">商品の定義型</typeparam><param name="catalog">登録先</param>
    /// <param name="file">ファイル名</param><param name="id">保存ID</param><param name="name">表示名</param>
    /// <param name="price">購入価格</param><param name="description">商品説明</param>
    /// <remarks>戻り値はなし</remarks>
    /// <example>素材にはMaterialDefinitionを指定する</example>
    private static void RegisterItem<T>(ItemCatalog catalog, string file, int id, string name, int price, string description)
        where T : ItemDefinition
    {
        var registered = catalog.FindById(id);
        if (registered is T) return;
        if (registered != null) throw new InvalidOperationException($"商品ID {id} が別の型で登録済み");
        string path = Economy + file + ".asset";
        var item = AssetDatabase.LoadAssetAtPath<T>(path);
        if (item == null)
        {
            item = ScriptableObject.CreateInstance<T>();
            var data = new SerializedObject(item);
            data.FindProperty("itemId").intValue = id;
            data.FindProperty("itemName").stringValue = name;
            data.FindProperty("description").stringValue = description;
            data.FindProperty("_purchasePrice").intValue = price;
            data.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(item, path);
        }

        // 同じIDを別の商品として追加しない
        if (item.ItemId != id) throw new InvalidOperationException(path + " の商品IDが一致しない");
        var serialized = new SerializedObject(catalog);
        var items = serialized.FindProperty("_items");
        items.arraySize++;
        items.GetArrayElementAtIndex(items.arraySize - 1).objectReferenceValue = item;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>空欄の参照だけを設定する</summary>
    /// <param name="owner">対象のSOまたはComponent</param><param name="field">参照フィールド</param>
    /// <param name="value">初回の参照先</param><example>アンカーに網Prefabを設定する</example>
    private static void BindIfEmpty(Object owner, string field, Object value)
    {
        var serialized = new SerializedObject(owner);
        var reference = serialized.FindProperty(field);
        if (reference.objectReferenceValue != null) return;
        reference.objectReferenceValue = value;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>接近トリガーと仮のCubeを持つPrefabを初回だけ生成する</summary>
    /// <remarks>戻り値はなし</remarks>
    /// <example>商品生成と同じメニューから呼ぶ</example>
    private static void CreatePrefab()
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) != null) return;
        if (!AssetDatabase.IsValidFolder(PrefabFolder)) AssetDatabase.CreateFolder("Assets/_Project/Prefab", "AutoNet");
        var root = new GameObject("AutoNet");
        try
        {
            root.AddComponent<InteractableConnector>();
            root.AddComponent<AutoNetView>();
            var sphere = root.GetComponent<SphereCollider>();
            sphere.radius = 2.5f;
            sphere.isTrigger = true;
            var body = root.GetComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;

            // 仮モデルのColliderは接近判定に含めない
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "Placeholder";
            cube.transform.SetParent(root.transform, false);
            Object.DestroyImmediate(cube.GetComponent<BoxCollider>());
            if (PrefabUtility.SaveAsPrefabAsset(root, PrefabPath) == null)
                throw new InvalidOperationException("自動網Prefabの保存に失敗");
        }
        finally { Object.DestroyImmediate(root); }
    }

    /// <summary>釣り場に設置位置を作り既存のシーンScopeへ接続する</summary>
    /// <remarks>戻り値はなし</remarks>
    /// <example>Tools/Fishing/Place Auto Net Anchorsから実行する</example>
    [MenuItem("Tools/Fishing/Place Auto Net Anchors")]
    public static void PlaceAnchors()
    {
        CreatePrefab();
        var scene = SceneManager.GetSceneByPath(FishingScene);
        if (!scene.isLoaded) scene = EditorSceneManager.OpenScene(FishingScene, OpenSceneMode.Additive);
        var roots = scene.GetRootGameObjects();
        var scope = roots.SelectMany(r => r.GetComponentsInChildren<FishingSceneLifetimeScope>(true)).Single();
        var group = roots.SelectMany(r => r.GetComponentsInChildren<AutoNetAnchorGroup>(true)).SingleOrDefault();
        if (group == null)
        {
            var root = new GameObject("AutoNetAnchors");
            SceneManager.MoveGameObjectToScene(root, scene);
            group = root.AddComponent<AutoNetAnchorGroup>();
            root.transform.position = new Vector3(-8, 0, -12);

            // 子の順番で設置位置を割り当て、再実行時は調整済みの位置を保つ
            for (int i = 0; i < 4; i++)
            {
                var anchor = new GameObject($"Anchor {i + 1}").transform;
                anchor.SetParent(root.transform, false);
                anchor.localPosition = Vector3.right * (3 * i);
            }
        }

        // 既存Scopeに登録してプレイヤー入力の登録を共有する
        BindIfEmpty(group, "_prefab", AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath).GetComponent<AutoNetView>());
        BindIfEmpty(scope, "_autoNetAnchors", group);
        if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("釣り場の保存に失敗");
        Debug.Log("AUTO NET ANCHORS READY");
    }
}
