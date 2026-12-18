using _Project.Scripts.Data;
using UnityEditor;
using UnityEngine;
using Upgrades;

/// <summary>通常の4強化を既存の購入段階を保って20段階へ拡張する</summary>
public static class UpgradeExpansionSetup
{
    private static readonly int[] Prices =
    {
        1200, 1600, 2100, 2700, 3400, 4200, 5100, 6100, 7200, 8400,
        9700, 11100, 12600, 14200, 15900
    };

    /// <summary>第6段階以降を追加する 既に20段階なら調整値を維持する</summary>
    [MenuItem("Tools/Economy/Expand Standard Upgrades")]
    public static void Run()
    {
        const string directory = "Assets/_Project/AddressableAssets/Economy/Upgrades/";
        Expand(directory + "MoveSpeed.asset", UpgradeEffect.MoveSpeed, 0.03f);
        Expand(directory + "FishingGain.asset", UpgradeEffect.FishingGain, 0.04f);
        Expand(directory + "MultiHook.asset", UpgradeEffect.MultiHook, 1f);
        Expand(directory + "SplitRod.asset", UpgradeEffect.SplitRod, 1f);
        AssetDatabase.SaveAssets();
    }

    /// <summary>指定した強化の既存段階に仮価格と効果を追加する</summary>
    /// <param name="path">強化アセットのパス</param>
    /// <param name="effect">期待する効果</param>
    /// <param name="amount">追加段階ごとの効果量</param>
    private static void Expand(string path, UpgradeEffect effect, float amount)
    {
        var definition = AssetDatabase.LoadAssetAtPath<UpgradeDefinition>(path);
        if (definition == null || definition.Effect != effect || definition.MaxLevel < 5)
            throw new System.InvalidOperationException("拡張元の強化が不正 " + path);
        if (definition.MaxLevel == UpgradeDefinition.MaximumLevel) return;

        var data = new SerializedObject(definition);
        var stages = data.FindProperty("_stages");
        int start = stages.arraySize;
        if (start != definition.MaxLevel || start > UpgradeDefinition.MaximumLevel)
            throw new System.InvalidOperationException("段階数が一致しない " + path);

        stages.arraySize = UpgradeDefinition.MaximumLevel;
        for (int i = start; i < stages.arraySize; i++)
        {
            var stage = stages.GetArrayElementAtIndex(i);
            stage.FindPropertyRelative("_price").intValue = Prices[i - 5];
            stage.FindPropertyRelative("_effectAmount").floatValue = amount;
        }

        data.FindProperty("_maxLevel").intValue = UpgradeDefinition.MaximumLevel;
        data.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(definition);
    }
}
