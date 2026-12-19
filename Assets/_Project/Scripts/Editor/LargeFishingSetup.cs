using System;
using System.Linq;
using _Project.Scripts.Data;
using _Project.Scripts.Data.Fish;
using _Project.Scripts.Data.Item;
using _Project.Scripts.Fishing;
using Fishing;
using MiniGame;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Upgrades;

/// <summary>最終ノルマの専用魚、強化、スポットを登録する</summary>
public static class LargeFishingSetup
{
    private const string FishPath = "Assets/_Project/SO/Item/Fish/Normal/SO_Fish_1026_大型アカエイ.asset";
    private const string UpgradePath = "Assets/_Project/AddressableAssets/Economy/Upgrades/LargeFishingGear.asset";
    private const string ScenePath = "Assets/_Project/Scenes/FishingStage.unity";

    /// <summary>未登録の専用データを作り、釣り場へ接続する</summary>
    /// <example>Tools → Economy → Setup Large Fishingから実行する</example>
    [MenuItem("Tools/Economy/Setup Large Fishing")]
    public static void Run()
    {
        if (UnityEngine.SceneManagement.SceneManager.GetSceneByPath(ScenePath).isLoaded)
            throw new InvalidOperationException("釣り場を閉じてから設定する");

        var economy = AssetDatabase.LoadAssetAtPath<EconomyAssets>(
            "Assets/_Project/AddressableAssets/Economy/EconomyAssets.asset");
        var catalog = new SerializedObject(economy).FindProperty("_items").objectReferenceValue as ItemCatalog;
        var fish = AssetDatabase.LoadAssetAtPath<FishDefinition>(FishPath);
        if (fish == null)
        {
            if (catalog.FindById(1026) != null) throw new InvalidOperationException("魚ID 1026 は使用済み");
            fish = UnityEngine.Object.Instantiate(catalog.FindById(1005) as FishDefinition);
            var data = new SerializedObject(fish);
            data.FindProperty("itemId").intValue = 1026;
            data.FindProperty("itemName").stringValue = "大型アカエイ";
            data.FindProperty("description").stringValue = "岸からは全身が収まらないほど大きなアカエイ";
            data.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(fish, FishPath);
        }
        AppendReference(catalog, "_items", fish);

        var upgrade = AssetDatabase.LoadAssetAtPath<UpgradeDefinition>(UpgradePath);
        if (upgrade == null)
        {
            var existing = new SerializedObject(economy).FindProperty("_upgrades");
            for (int i = 0; i < existing.arraySize; i++)
                if (((UpgradeDefinition)existing.GetArrayElementAtIndex(i).objectReferenceValue).Id == 10)
                    throw new InvalidOperationException("強化ID 10 は使用済み");
            upgrade = ScriptableObject.CreateInstance<UpgradeDefinition>();
            var data = new SerializedObject(upgrade);
            data.FindProperty("_id").intValue = 10;
            data.FindProperty("_displayName").stringValue = "大物用釣り具";
            data.FindProperty("_description").stringValue = "最終ノルマの大型アカエイを釣れる";
            data.FindProperty("_effect").intValue = (int)UpgradeEffect.LargeFishingGear;
            data.FindProperty("_maxLevel").intValue = 1;
            var stages = data.FindProperty("_stages");
            stages.arraySize = 1;
            stages.GetArrayElementAtIndex(0).FindPropertyRelative("_price").intValue = 100;
            stages.GetArrayElementAtIndex(0).FindPropertyRelative("_effectAmount").floatValue = 0;
            data.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(upgrade, UpgradePath);
        }
        AppendReference(economy, "_upgrades", upgrade);

        var quota = AssetDatabase.LoadAssetAtPath<QuotaData>("Assets/_Project/SO/Quota/SO_Week4_Quota.asset");
        var quotaData = new SerializedObject(quota);
        quotaData.FindProperty("_fishDefinition").objectReferenceValue = fish;
        quotaData.FindProperty("_quotaExplain").stringValue = "大型アカエイを1匹釣る";
        quotaData.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssets();

        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        try
        {
            var spots = UnityEngine.Object.FindObjectsByType<FishingSpot>(FindObjectsSortMode.None)
                .Where(s => s.gameObject.scene == scene).ToArray();
            var spot = spots.FirstOrDefault(s => s.name == "LargeRayFishingSpot");
            if (spot == null)
            {
                var source = spots.First(s => s.name == "FishingSpot_03");
                spot = UnityEngine.Object.Instantiate(source, source.transform.parent);
                spot.name = "LargeRayFishingSpot";
                spot.transform.position = new Vector3(7f, -1f, -10.96f);
            }
            var provider = new SerializedObject(spot.GetComponent<FishingTargetProvider>());
            provider.FindProperty("_fishCandidates").arraySize = 0;
            provider.FindProperty("_specialFish").objectReferenceValue = fish;
            provider.FindProperty("_specialFirstGame").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<MiniGameSettings>("Assets/_Project/SO/MiniGame/Gauge/SO_Gauge_Fish_1005.asset");
            provider.FindProperty("_specialSecondGame").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<MiniGameSettings>("Assets/_Project/SO/MiniGame/SO_TidalRoute.asset");
            provider.ApplyModifiedPropertiesWithoutUndo();
            var spotData = new SerializedObject(spot);
            spotData.FindProperty("_firstCatchSpot").boolValue = false;
            spotData.FindProperty("_waitForFirstCatch").boolValue = false;
            spotData.FindProperty("_respawn").boolValue = true;
            spotData.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }
        finally { EditorSceneManager.CloseScene(scene, true); }
    }

    /// <summary>FMODの汽笛を登録するまで使う仮音源を結果画面へ接続する</summary>
    [MenuItem("Tools/Economy/Setup Ending Whistle")]
    public static void SetupWhistle()
    {
        const string prefabPath = "Assets/_Project/Prefab/Canvas/QuotaResultCanvas.prefab";
        var clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_Project/Audio/EndingWhistle.wav");
        if (clip == null) throw new InvalidOperationException("汽笛音源を読み込めない");
        var root = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            var view = root.GetComponentInChildren<Quota.QuotaResultView>(true);
            var data = new SerializedObject(view);
            data.FindProperty("_endingWhistleFallback").objectReferenceValue = clip;
            data.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    /// <summary>参照配列に未登録のアセットを追加する</summary>
    /// <param name="owner">配列を持つアセット</param>
    /// <param name="field">シリアライズされた配列名</param>
    /// <param name="reference">追加する参照</param>
    private static void AppendReference(UnityEngine.Object owner, string field, UnityEngine.Object reference)
    {
        var data = new SerializedObject(owner);
        var array = data.FindProperty(field);
        for (int i = 0; i < array.arraySize; i++)
            if (array.GetArrayElementAtIndex(i).objectReferenceValue == reference) return;
        int index = array.arraySize++;
        array.GetArrayElementAtIndex(index).objectReferenceValue = reference;
        data.ApplyModifiedPropertiesWithoutUndo();
    }
}
