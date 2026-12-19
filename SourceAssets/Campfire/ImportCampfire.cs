using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>作成した薪モデルをURP用に取り込み、既存の焚火の仮Cubeだけを差し替える</summary>
public static class ImportCampfire
{
    private const string DirectoryPath = "Assets/_Project/Graphics/3DModel/Campfire";
    private const string ModelPath = DirectoryPath + "/CampfireWood.fbx";
    private const string VisualPrefabPath = DirectoryPath + "/CampfireWood.prefab";

    /// <summary>モデル・テクスチャ・材質を設定し、確認済みの見た目を既存Prefabへ保存する</summary>
    /// <returns>サイズ・三角形数・接近判定を照合した結果</returns>
    /// <example>unity command run_script --file SourceAssets/Campfire/ImportCampfire.cs --entry ImportCampfire.Build</example>
    public static string Build()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Edit Modeで取り込む");
        AssetDatabase.Refresh();

        // 樹皮と木口を1枚にまとめ、既存のドット調の木材と同じく輪郭を保つ
        var textureImporter = (TextureImporter)AssetImporter.GetAtPath(DirectoryPath + "/Textures/CampfireWood.png");
        textureImporter.sRGBTexture = true;
        textureImporter.alphaSource = TextureImporterAlphaSource.None;
        textureImporter.filterMode = FilterMode.Point;
        textureImporter.wrapMode = TextureWrapMode.Clamp;
        textureImporter.mipmapEnabled = true;
        textureImporter.textureCompression = TextureImporterCompression.Uncompressed;
        textureImporter.maxTextureSize = 256;
        textureImporter.SaveAndReimport();
        if (!AssetDatabase.IsValidFolder(DirectoryPath + "/Materials"))
            AssetDatabase.CreateFolder(DirectoryPath, "Materials");
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) throw new InvalidOperationException("URP Litが見つからない");
        string materialPath = DirectoryPath + "/Materials/Campfire_Wood.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, materialPath);
        }
        material.shader = shader;
        material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(DirectoryPath + "/Textures/CampfireWood.png"));
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_Smoothness", 0.03f);
        material.SetFloat("_Metallic", 0f);
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);

        var importer = (ModelImporter)AssetImporter.GetAtPath(ModelPath);
        importer.importAnimation = false;
        importer.importLights = false;
        importer.importCameras = false;
        importer.importBlendShapes = false;
        importer.globalScale = 1;
        importer.importNormals = ModelImporterNormals.Import;
        importer.importTangents = ModelImporterTangents.CalculateMikk;
        importer.generateSecondaryUV = true;
        importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Campfire_Wood"), material);
        importer.SaveAndReimport();

        // モデルを一度プレビューSceneへ取り込み、軸と接地を確認してからPrefabにする
        var preview = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
        Bounds bounds;
        int triangles;
        try
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, preview);
            instance.name = "CampfireWood";
            var renderers = instance.GetComponentsInChildren<MeshRenderer>();
            if (renderers.Length != 1 || renderers.Any(r => r.sharedMaterial != material))
                throw new InvalidOperationException("薪は1メッシュ・1つのURP材質で取り込む");
            bounds = renderers[0].bounds;
            triangles = instance.GetComponentsInChildren<MeshFilter>()
                .Sum(f => Enumerable.Range(0, f.sharedMesh.subMeshCount).Sum(i => (int)f.sharedMesh.GetIndexCount(i) / 3));
            if (Mathf.Abs(bounds.min.y) > .01f || bounds.size.y < .45f || bounds.size.y > .7f
                || bounds.size.x < 1f || bounds.size.x > 1.4f || triangles > 1500)
                throw new InvalidOperationException("薪の接地・実寸・三角形数を再確認する: " + bounds);
            PrefabUtility.SaveAsPrefabAsset(instance, VisualPrefabPath);
        }
        finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(preview); }

        // インタラクトの接近判定とJマークを保持し、見た目だけを交換する
        const string campfirePath = "Assets/_Project/Prefab/Campfire.prefab";
        var root = PrefabUtility.LoadPrefabContents(campfirePath);
        try
        {
            var connector = root.GetComponentInChildren<_Project.Scripts.InteractableObject.InteractableConnector>();
            if (connector == null || root.transform.Find("DisplayAnchor") == null)
                throw new InvalidOperationException("既存の操作判定か表示位置が見つからない");
            var sphere = connector.GetComponent<SphereCollider>();
            float radius = sphere.radius;
            var visual = root.transform.Find("FirewoodVisual");
            if (visual == null)
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(
                    AssetDatabase.LoadAssetAtPath<GameObject>(VisualPrefabPath), root.transform);
                instance.name = "FirewoodVisual";
                instance.transform.localPosition = Vector3.zero;
                instance.transform.localRotation = Quaternion.identity;
                instance.transform.localScale = Vector3.one;
                visual = instance.transform;
            }
            // CampStageの地表タイル上面はRootより0.5m高い　接近判定を動かさず見た目だけ接地する
            visual.localPosition = new Vector3(0, .5f, 0);
            var placeholder = root.transform.Find("CampfireCube");
            if (placeholder != null) Object.DestroyImmediate(placeholder.gameObject);
            if (sphere.radius != radius || root.GetComponentsInChildren<MeshRenderer>().Length != 1)
                throw new InvalidOperationException("操作範囲または描画物の数が変化した");
            PrefabUtility.SaveAsPrefabAsset(root, campfirePath);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        AssetDatabase.SaveAssetIfDirty(material);
        string report = "Campfire import PASS\nTriangles: " + triangles + "\nBounds: " + bounds
            + "\nURP materials: 1\nGround origin: PASS\nExisting connector and J view: preserved\n";
        File.WriteAllText("Artifacts/Campfire/UnityImportValidation.txt", report);
        return report;
    }

    /// <summary>取り込んだ薪を正面寄りと上方の2方向から撮影する</summary>
    /// <returns>作成したプレビュー画像の場所</returns>
    /// <example>ImportCampfire.Buildの後にPreviewを実行する</example>
    public static string Preview()
    {
        var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
        RenderTexture target = null;
        Texture2D image = null;
        Camera camera = null;
        var oldTarget = RenderTexture.active;
        try
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(VisualPrefabPath);
            PrefabUtility.InstantiatePrefab(prefab, scene);
            var cameraObject = new GameObject("Campfire preview camera");
            SceneManager.MoveGameObjectToScene(cameraObject, scene);
            camera = cameraObject.AddComponent<Camera>();
            camera.cameraType = CameraType.Preview;
            camera.scene = scene;
            camera.orthographic = true;
            camera.orthographicSize = .85f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.19f, .22f, .24f);
            camera.nearClipPlane = .05f;
            camera.farClipPlane = 50;
            camera.allowHDR = false;
            target = new RenderTexture(900, 900, 24);
            target.Create();
            camera.targetTexture = target;
            image = new Texture2D(900, 900, TextureFormat.RGB24, false);
            foreach (var settings in new[] { new Vector4(40, -35, 0, 1.8f), new Vector4(20, 140, 0, .7f) })
            {
                var go = new GameObject("Preview light");
                SceneManager.MoveGameObjectToScene(go, scene);
                var light = go.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = settings.w;
                light.transform.eulerAngles = new Vector3(settings.x, settings.y, settings.z);
            }
            var positions = new[] { new Vector3(1.7f, 1.5f, -2.1f), new Vector3(-1.5f, 2.7f, 1.5f) };
            for (int i = 0; i < positions.Length; i++)
            {
                camera.transform.position = positions[i];
                camera.transform.LookAt(new Vector3(0, .27f, 0));
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, 900, 900), 0, 0);
                image.Apply();
                File.WriteAllBytes("Artifacts/Campfire/Campfire_Unity_" + i + ".png", image.EncodeToPNG());
            }
            return "Rendered Artifacts/Campfire/Campfire_Unity_0.png and Campfire_Unity_1.png";
        }
        finally
        {
            RenderTexture.active = oldTarget;
            if (camera != null) camera.targetTexture = null;
            if (target != null) { target.Release(); Object.DestroyImmediate(target); }
            if (image != null) Object.DestroyImmediate(image);
            UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
        }
    }
}
