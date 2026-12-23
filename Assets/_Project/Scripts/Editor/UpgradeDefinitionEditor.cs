using UnityEditor;
using Upgrades;

/// <summary>回避の強化にだけ距離と待機時間の設定を表示する</summary>
[CustomEditor(typeof(UpgradeDefinition))]
public sealed class UpgradeDefinitionEditor : UnityEditor.Editor
{
    /// <summary>強化の共通設定と回避専用設定を編集する</summary>
    public override void OnInspectorGUI()
    {
        serializedObject.Update();

        DrawPropertiesExcluding(serializedObject, "_dodgeStep");

        if (serializedObject.FindProperty("_effect").intValue == (int)UpgradeEffect.DodgeStep)
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_dodgeStep"), true);

        serializedObject.ApplyModifiedProperties();
    }
}
