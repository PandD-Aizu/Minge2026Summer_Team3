using System;
using _Project.Scripts.Data;
using _Project.Scripts.Fishing;
using LifetimeScopes;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using Upgrades;

/// <summary>影釣りの試作アセットと釣り場の参照を作成する</summary>
public static class ShadowFishingSetup
{
    private const string PrefabPath = "Assets/_Project/Prefab/ShadowFishing.prefab";
    private const string PlayerPath = "Assets/_Project/Prefab/Player.prefab";
    private const string TacklePath = "Assets/_Project/Prefab/Fishing/";
    private const string MaterialPath = "Assets/_Project/Prefab/ShadowFishing.mat";
    private const string UpgradePath = "Assets/_Project/AddressableAssets/Economy/Upgrades/ShadowFishing.asset";
    private const string ScenePath = "Assets/_Project/Scenes/FishingStage.unity";

    /// <summary>既存の調整値を保持して不足するアセットと参照を登録する</summary>
    /// <example>Tools/Economy/Setup Shadow Fishingから実行する</example>
    [MenuItem("Tools/Economy/Setup Shadow Fishing")]
    public static void Run()
    {
        var economy = AssetDatabase.LoadAssetAtPath<EconomyAssets>("Assets/_Project/AddressableAssets/Economy/EconomyAssets.asset");
        if (economy == null) throw new InvalidOperationException("経済アセットが見つからない");
        var upgrade = AssetDatabase.LoadAssetAtPath<UpgradeDefinition>(UpgradePath);
        if (upgrade == null)
        {
            foreach (var existing in economy.Upgrades)
                if (existing.Id == 5) throw new InvalidOperationException("強化ID 5は使用済み");
            upgrade = ScriptableObject.CreateInstance<UpgradeDefinition>();
            var data = new SerializedObject(upgrade);
            data.FindProperty("_id").intValue = 5;
            data.FindProperty("_displayName").stringValue = "影釣り";
            data.FindProperty("_description").stringValue = "釣り場で影が魚を釣る\n強化で待機時間と成功確率が変わる";
            data.FindProperty("_effect").enumValueIndex = (int)UpgradeEffect.ShadowFishing;
            data.FindProperty("_maxLevel").intValue = 6;
            var stages = data.FindProperty("_stages");
            stages.arraySize = 6;
            for (int i = 0; i < stages.arraySize; i++)
            {
                var stage = stages.GetArrayElementAtIndex(i);
                stage.FindPropertyRelative("_price").intValue = 100 + 50 * i;
                stage.FindPropertyRelative("_effectAmount").floatValue = 0f;
            }
            data.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(upgrade, UpgradePath);
        }

        var economyData = new SerializedObject(economy);
        var upgrades = economyData.FindProperty("_upgrades");
        bool registered = false;
        for (int i = 0; i < upgrades.arraySize; i++)
            if (upgrades.GetArrayElementAtIndex(i).objectReferenceValue == upgrade) registered = true;
        if (!registered)
        {
            upgrades.arraySize++;
            upgrades.GetArrayElementAtIndex(upgrades.arraySize - 1).objectReferenceValue = upgrade;
            economyData.ApplyModifiedPropertiesWithoutUndo();
        }

        SetupPresentation();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        var setup = EditorSceneManager.GetSceneManagerSetup();
        try
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            FishingSceneLifetimeScope scope = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                scope = root.GetComponentInChildren<FishingSceneLifetimeScope>(true);
                if (scope != null) break;
            }
            if (scope == null) throw new InvalidOperationException("釣り場のScopeが見つからない");
            var scopeData = new SerializedObject(scope);
            var field = scopeData.FindProperty("_shadowFishingPrefab");
            if (field.objectReferenceValue != prefab.GetComponent<ShadowFishingActor>())
            {
                field.objectReferenceValue = prefab.GetComponent<ShadowFishingActor>();
                scopeData.ApplyModifiedPropertiesWithoutUndo();
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
        }
        finally { EditorSceneManager.RestoreSceneManagerSetup(setup); }
        Debug.Log("影釣りのアセットと釣り場の参照を登録した");
    }

    /// <summary>主人公の釣り道具と歩行画像を使って分身のプレハブを作る</summary>
    /// <example>SetupPresentation()を実行すると釣り場を開かずに分身のプレハブを更新できる</example>
    public static void SetupPresentation()
    {
        var player = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
        var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (material == null)
        {
            var shader = Shader.Find("Game/ShadowFishing");
            if (shader == null) throw new InvalidOperationException("影のシェーダーが見つからない");
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, MaterialPath);
        }

        bool exists = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) != null;
        var root = exists ? PrefabUtility.LoadPrefabContents(PrefabPath) : new GameObject("ShadowFishing");
        try
        {
            if (!exists)
            {
                root.AddComponent<ShadowFishingActor>();
                var agent = root.GetComponent<NavMeshAgent>();
                agent.enabled = false;
                agent.radius = 0.3f;
                agent.height = 1.8f;
                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                quad.name = "Silhouette";
                UnityEngine.Object.DestroyImmediate(quad.GetComponent<Collider>());
                quad.transform.SetParent(root.transform, false);
                quad.transform.localPosition = new Vector3(0f, 1.233f, 0f);
                quad.transform.localScale = new Vector3(1f, 1.5f, 1f);
            }

            var visual = root.transform.Find("Silhouette");
            visual.GetComponent<MeshRenderer>().sharedMaterial = material;
            if (!visual.TryGetComponent<PlayerAnimation>(out var animation))
            {
                animation = visual.gameObject.AddComponent<PlayerAnimation>();
                EditorUtility.CopySerialized(player.GetComponentInChildren<PlayerAnimation>(true), animation);
                var data = new SerializedObject(animation);
                data.FindProperty("_navigation").objectReferenceValue = root.GetComponent<NavMeshAgent>();
                data.ApplyModifiedPropertiesWithoutUndo();

                if (material.GetTexture("_BaseMap") == null)
                {
                    material.SetTexture("_BaseMap", (Texture)data.FindProperty("_frontIdle").objectReferenceValue);
                    EditorUtility.SetDirty(material);
                }
            }

            if (!root.TryGetComponent<FishingCastView>(out var cast)) cast = root.AddComponent<FishingCastView>();
            var castData = new SerializedObject(cast);
            if (castData.FindProperty("_rod").objectReferenceValue == null)
                SetupTackle(root, cast, player.GetComponent<FishingCastView>());
            if (root.TryGetComponent<LineRenderer>(out var oldLine)) UnityEngine.Object.DestroyImmediate(oldLine);

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            if (exists) PrefabUtility.UnloadPrefabContents(root);
            else UnityEngine.Object.DestroyImmediate(root);
        }
        AssetDatabase.SaveAssets();
    }

    /// <summary>分身の投げ動作に主人公と同じ設定と道具を接続する</summary>
    /// <param name="root">道具を置く分身のルート</param>
    /// <param name="cast">分身の投げ動作</param>
    /// <param name="source">設定をコピーする主人公の投げ動作</param>
    private static void SetupTackle(GameObject root, FishingCastView cast, FishingCastView source)
    {
        EditorUtility.CopySerialized(source, cast);
        var data = new SerializedObject(cast);
        var anchorData = data.FindProperty("_handAnchor");
        var sourceAnchor = (Transform)anchorData.objectReferenceValue;
        var anchor = UnityEngine.Object.Instantiate(sourceAnchor.gameObject, root.transform, false);
        anchor.name = sourceAnchor.name;
        anchorData.objectReferenceValue = anchor.transform;

        var lineData = data.FindProperty("_line");
        var sourceLine = (LineRenderer)lineData.objectReferenceValue;
        var line = UnityEngine.Object.Instantiate(sourceLine.gameObject, root.transform, false);
        line.name = sourceLine.name;
        lineData.objectReferenceValue = line.GetComponent<LineRenderer>();

        var rod = (GameObject)PrefabUtility.InstantiatePrefab(
            AssetDatabase.LoadAssetAtPath<GameObject>(TacklePath + "FishingRod.prefab"), root.transform);
        var bobber = (GameObject)PrefabUtility.InstantiatePrefab(
            AssetDatabase.LoadAssetAtPath<GameObject>(TacklePath + "FishingBobber.prefab"), root.transform);
        rod.SetActive(false);
        bobber.SetActive(false);
        data.FindProperty("_rod").objectReferenceValue = rod.transform;
        data.FindProperty("_rodTip").objectReferenceValue = rod.transform.Find("RodTip");
        data.FindProperty("_bobber").objectReferenceValue = bobber.transform;
        data.ApplyModifiedPropertiesWithoutUndo();
    }
}
