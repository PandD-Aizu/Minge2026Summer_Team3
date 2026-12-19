using System;
using _Project.Scripts.Data;
using UnityEditor;
using UnityEngine;

/// <summary>海鳥と網の FBX をゲーム用の原点に合わせて登録する</summary>
public static class CoastalFishingModelSetup
{
    private const string Folder = "Assets/_Project/Models/CoastalFishing/";
    private const string EconomyPath = "Assets/_Project/AddressableAssets/Economy/EconomyAssets.asset";

    /// <summary>モデルの向きを補正したプレハブを作り、交換データに登録する</summary>
    [MenuItem("Tools/Coastal Fishing/Register Models")]
    public static void Register()
    {
        var bird = Build("Coastal_Gull.fbx", "GullGame.prefab", true);
        var net = Build("Landing_Net.fbx", "NetGame.prefab", false);
        var economy = AssetDatabase.LoadAssetAtPath<EconomyAssets>(EconomyPath);
        if (bird == null || net == null || economy == null) return;
        var serialized = new SerializedObject(economy);
        serialized.FindProperty("_seabirdPrefab").objectReferenceValue = bird;
        serialized.FindProperty("_fishScoopModel").objectReferenceValue = net;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssets();
    }

    /// <summary>名前付きの部位を基準にモデルの前方を +Z に合わせる</summary>
    /// <param name="source">FBX のファイル名</param>
    /// <param name="destination">生成するプレハブのファイル名</param>
    /// <param name="bird">海鳥の場合は FishAnchor を追加する</param>
    /// <returns>生成したプレハブ</returns>
    private static GameObject Build(string source, string destination, bool bird)
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + source);
        if (asset == null) return null;
        var root = new GameObject(bird ? "GullGame" : "NetGame");
        try
        {
            var model = UnityEngine.Object.Instantiate(asset, root.transform, false);
            Vector3 direction = Vector3.zero;
            Vector3 anchorPosition = Vector3.zero;
            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                string part = renderer.name;
                if (bird && renderer.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh != null)
                {
                    var materials = renderer.sharedMaterials;
                    for (int i = 0; i < materials.Length && i < filter.sharedMesh.subMeshCount; i++)
                    {
                        if (materials[i] == null || materials[i].name.IndexOf("beak", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        anchorPosition = filter.transform.TransformPoint(filter.sharedMesh.GetSubMesh(i).bounds.center);
                        direction = anchorPosition - root.transform.position;
                        direction.y = 0f;
                    }
                }
                if (!bird && part.IndexOf("rim", StringComparison.OrdinalIgnoreCase) >= 0)
                    direction = renderer.bounds.center - root.transform.position;
            }
            if (direction.sqrMagnitude > 0.000001f)
            {
                var correction = Quaternion.FromToRotation(direction.normalized, Vector3.forward);
                model.transform.localRotation = correction * model.transform.localRotation;
                anchorPosition = correction * anchorPosition;
            }
            else
            {
                Debug.LogWarning("部位を検出できないため FBX の向きを維持する: " + source);
                anchorPosition = new Vector3(0f, -0.03f, 0.35f);
            }
            if (bird)
            {
                var anchor = new GameObject("FishAnchor").transform;
                anchor.SetParent(root.transform, false);
                anchor.localPosition = anchorPosition;
            }
            return PrefabUtility.SaveAsPrefabAsset(root, Folder + destination);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }
}
