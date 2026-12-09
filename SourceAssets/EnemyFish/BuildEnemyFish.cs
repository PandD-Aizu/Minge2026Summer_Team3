using System;
using _Project.Scripts.Data.Fish;
using _Project.Scripts.Data.Item;
using Fishing;
using MiniGame;
using UnityEditor;
using UnityEngine;

/// <summary>EnemyFishの仮画像・魚定義・釣り設定を既存の登録先へ接続する</summary>
public static class BuildEnemyFish
{
    public const string FishPath = "Assets/_Project/SO/Item/Fish/Strange/SO_Fish_1013_EnemyFish.asset";
    public const string ImagePath = "Assets/_Project/Graphics/G_Fish/G_FishStrange/EnemyFish.png";

    /// <summary>未使用IDで魚を作り、カタログ・夜釣り候補・4週目のノルマへ登録する</summary>
    /// <returns>作成した魚と候補を追加した釣り場の数</returns>
    /// <example>Edit Modeでrun_scriptからBuildEnemyFish.Runを実行する</example>
    public static string Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Edit Modeで実行する");
        var existingFish = AssetDatabase.LoadAssetAtPath<FishDefinition>(FishPath);
        foreach (string guid in AssetDatabase.FindAssets("t:ItemDefinition"))
        {
            var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(AssetDatabase.GUIDToAssetPath(guid));
            if (item != null && item.ItemId == 1013 && item != existingFish)
                throw new InvalidOperationException("ItemId 1013が別のアイテムに使われている");
        }

        // 透明PNGを単一Spriteとして読み込み、UIでもドットをぼかさない
        AssetDatabase.ImportAsset(ImagePath, ImportAssetOptions.ForceSynchronousImport);
        var importer = (TextureImporter)AssetImporter.GetAtPath(ImagePath);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = 256;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        importer.filterMode = FilterMode.Point;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.maxTextureSize = 256;
        importer.SaveAndReimport();
        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(ImagePath);
        if (sprite == null) throw new InvalidOperationException("EnemyFishのSpriteを読み込めない");

        // 既存の異形魚の遊べる設定を複製し、ゲージ調整は専用アセットへ分ける
        const string gaugePath = "Assets/_Project/SO/MiniGame/Gauge/SO_Gauge_Fish_1013.asset";
        if (AssetDatabase.LoadAssetAtPath<GaugeMiniGameSettings>(gaugePath) == null
            && !AssetDatabase.CopyAsset("Assets/_Project/SO/MiniGame/Gauge/SO_Gauge_Fish_1010.asset", gaugePath))
            throw new InvalidOperationException("EnemyFishのゲージ設定を作れない");
        if (existingFish == null && !AssetDatabase.CopyAsset("Assets/_Project/SO/Item/Fish/Strange/SO_Fish_1010.asset", FishPath))
            throw new InvalidOperationException("EnemyFishのSOを作れない");
        var fish = AssetDatabase.LoadAssetAtPath<FishDefinition>(FishPath);
        var data = new SerializedObject(fish);
        data.FindProperty("itemId").intValue = 1013;
        data.FindProperty("itemName").stringValue = "EnemyFish";
        data.FindProperty("description").stringValue = "夜の海に潜む、赤い目と鋭い牙を持つ異形魚";
        data.FindProperty("_fishImage").objectReferenceValue = sprite;
        data.FindProperty("_isAbnormal").boolValue = true;
        var options = data.FindProperty("_miniGameOptions");
        var gauge = AssetDatabase.LoadAssetAtPath<GaugeMiniGameSettings>(gaugePath);
        for (int i = 0; i < options.arraySize; i++)
        {
            var option = options.GetArrayElementAtIndex(i);
            if (option.FindPropertyRelative("Type").intValue != (int)_Project.Scripts.Data.Enum.MiniGameType.Gauge) continue;
            var settings = option.FindPropertyRelative("Settings");
            settings.arraySize = 1;
            settings.GetArrayElementAtIndex(0).objectReferenceValue = gauge;
        }
        data.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssetIfDirty(fish);

        // 所持品・売却UIの名前と画像は共通カタログから解決する
        var catalog = AssetDatabase.LoadAssetAtPath<ItemCatalog>("Assets/_Project/SO/Item/ItemCatalog.asset");
        var catalogData = new SerializedObject(catalog);
        Append(catalogData.FindProperty("_items"), fish);
        catalogData.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssetIfDirty(catalog);
        var quota = AssetDatabase.LoadAssetAtPath<QuotaData>("Assets/_Project/SO/Quota/SO_Week4_Quota.asset");
        var quotaData = new SerializedObject(quota);
        quotaData.FindProperty("_fishDefinition").objectReferenceValue = fish;
        quotaData.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssetIfDirty(quota);

        // 既存Prefabの候補へ追加する　昼の異形魚除外は既存Providerが担当する
        const string spotsPath = "Assets/_Project/Prefab/Fishing/FishingSpots.prefab";
        var root = PrefabUtility.LoadPrefabContents(spotsPath);
        int count;
        try
        {
            var providers = root.GetComponentsInChildren<FishingTargetProvider>(true);
            count = providers.Length;
            if (count == 0) throw new InvalidOperationException("釣り場の魚候補がない");
            foreach (var provider in providers)
            {
                var providerData = new SerializedObject(provider);
                Append(providerData.FindProperty("_fishCandidates"), fish);
                providerData.ApplyModifiedPropertiesWithoutUndo();
            }
            PrefabUtility.SaveAsPrefabAsset(root, spotsPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        return $"PASS: EnemyFish ItemId={fish.ItemId}, Sprite設定済み, カタログ登録済み, 夜釣り候補{count}か所, 4週目の対象設定済み";
    }

    /// <summary>既存の配列要素を保ち、未登録の参照だけを末尾へ追加する</summary>
    /// <param name="array">SerializedObjectの参照配列</param>
    /// <param name="asset">追加する魚のSO</param>
    /// <example>Append(catalogData.FindProperty("_items"), fish)</example>
    private static void Append(SerializedProperty array, UnityEngine.Object asset)
    {
        for (int i = 0; i < array.arraySize; i++)
            if (array.GetArrayElementAtIndex(i).objectReferenceValue == asset) return;
        int index = array.arraySize;
        array.arraySize++;
        array.GetArrayElementAtIndex(index).objectReferenceValue = asset;
    }
}
