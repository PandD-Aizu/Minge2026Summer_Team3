// Run with unity command eval_file --file SourceAssets/CampHouse/ImportHouse.cs
// Create only the new house assets; keep the running game and saved scene untouched

const string directory = "Assets/_Project/Graphics/3DModel/CampHouse";
const string modelPath = directory + "/CampHouse.fbx";
AssetDatabase.Refresh();

// Keep the existing pixel-art wood images sharp at close range, with mipmaps at distance
foreach (var name in new[] { "WallWood", "RoofWood" })
{
    var importer = (TextureImporter)AssetImporter.GetAtPath(directory + "/Textures/" + name + ".png");
    importer.textureType = TextureImporterType.Default;
    importer.sRGBTexture = true;
    importer.alphaSource = TextureImporterAlphaSource.None;
    importer.filterMode = FilterMode.Point;
    importer.wrapMode = TextureWrapMode.Repeat;
    importer.mipmapEnabled = true;
    importer.textureCompression = TextureImporterCompression.Uncompressed;
    importer.anisoLevel = 1;
    importer.SaveAndReimport();
}

// Explicit URP materials avoid relying on the FBX importer's legacy shader conversion
if (!AssetDatabase.IsValidFolder(directory + "/Materials"))
    AssetDatabase.CreateFolder(directory, "Materials");
var shader = Shader.Find("Universal Render Pipeline/Lit");
if (shader == null)
    throw new InvalidOperationException("The project's URP Lit shader was not found");
var materials = new System.Collections.Generic.Dictionary<string, Material>();
foreach (var name in new[] { "WallWood", "RoofWood", "Trim", "Iron" })
{
    var materialName = "CampHouse_" + name;
    var path = directory + "/Materials/" + materialName + ".mat";
    var material = AssetDatabase.LoadAssetAtPath<Material>(path);
    if (material == null)
    {
        material = new Material(shader) { name = materialName };
        AssetDatabase.CreateAsset(material, path);
    }
    material.shader = shader;
    material.SetFloat("_Metallic", 0);
    material.SetFloat("_Smoothness", name == "Iron" ? .2f : .08f);
    var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(directory + "/Textures/" + name + ".png");
    material.SetTexture("_BaseMap", texture);
    var color = name == "Trim" ? new Color(.40f, .34f, .285f)
        : name == "Iron" ? new Color(.215f, .19f, .17f) : Color.white;
    material.SetColor("_BaseColor", color);
    EditorUtility.SetDirty(material);
    materials.Add(materialName, material);
}

// Preserve the three-part hierarchy and normals authored in Blender
var modelImporter = (ModelImporter)AssetImporter.GetAtPath(modelPath);
modelImporter.importAnimation = false;
modelImporter.importCameras = false;
modelImporter.importLights = false;
modelImporter.importBlendShapes = false;
modelImporter.preserveHierarchy = true;
modelImporter.globalScale = 1;
modelImporter.importNormals = ModelImporterNormals.Import;
modelImporter.importTangents = ModelImporterTangents.CalculateMikk;
modelImporter.generateSecondaryUV = true;
foreach (var pair in materials)
    modelImporter.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), pair.Key), pair.Value);
modelImporter.SaveAndReimport();
AssetDatabase.SaveAssets();

// Use an isolated preview scene so no object enters the current gameplay scene
var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
var previewScene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
try
{
    var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, previewScene);
    instance.name = "CampHouse";
    var renderers = instance.GetComponentsInChildren<MeshRenderer>();
    if (renderers.Length != 3 || renderers.Any(r => r.sharedMaterials.Any(m => m == null || m.shader != shader)))
        throw new InvalidOperationException("The model must have three parts with assigned URP materials");
    if (instance.transform.position.sqrMagnitude > .0001f || instance.transform.localScale != Vector3.one)
        throw new InvalidOperationException("The house root must have an identity transform");
    var bounds = renderers[0].bounds;
    foreach (var renderer in renderers.Skip(1))
        bounds.Encapsulate(renderer.bounds);
    if (Mathf.Abs(bounds.min.y) > .02f || bounds.size.y < 7 || bounds.size.y > 8)
        throw new InvalidOperationException("The model's ground level or units are incorrect");

    // The door must turn about the vertical hinge line, not its geometric center
    var door = instance.GetComponentsInChildren<Transform>().Single(t => t.name == "Door");
    if (door.position.z < 2 || door.position.x > -.7f
        || Vector3.Distance(door.position, door.localPosition) > .001f)
        throw new InvalidOperationException("The model's front direction or hinge origin is incorrect");
    var hingeBefore = door.position;
    var centerBefore = door.GetComponent<MeshRenderer>().bounds.center;
    if (Mathf.Abs(centerBefore.z - hingeBefore.z) > .3f
        || Vector3.Distance(centerBefore, hingeBefore) > 1.9f)
        throw new InvalidOperationException("The hinge does not lie on the door's right edge");
    door.localRotation = Quaternion.Euler(0, 80, 0);
    var centerAfter = door.GetComponent<MeshRenderer>().bounds.center;
    if (Vector3.Distance(hingeBefore, door.position) > .0001f || Vector3.Distance(centerBefore, centerAfter) < .5f)
        throw new InvalidOperationException("The door did not rotate around its hinge");
    door.localRotation = Quaternion.identity;

    // The prefab is an FBX variant, retaining the model and material references
    var prefab = PrefabUtility.SaveAsPrefabAsset(instance, directory + "/CampHouse.prefab");
    if (prefab == null)
        throw new InvalidOperationException("Could not save the house prefab");
    var report = "Unity import: PASS\nParts: Body, Roof, Door\nBounds: " + bounds
        + "\nDoor hinge: " + door.localPosition + "\nDoor rotation: PASS"
        + "\nURP materials: 4\nTriangles: "
        + instance.GetComponentsInChildren<MeshFilter>().Sum(f => (int)f.sharedMesh.GetIndexCount(0) / 3
            + (f.sharedMesh.subMeshCount > 1 ? (int)f.sharedMesh.GetIndexCount(1) / 3 : 0))
        + "\nSaved CampStage scene: unchanged\n";
    System.IO.File.WriteAllText("Artifacts/CampHouse/UnityImportValidation.txt", report);
    return report;
}
finally
{
    UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(previewScene);
}
