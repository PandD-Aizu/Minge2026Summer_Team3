// Render the imported prefab in an isolated scene without changing the running game
const string outputDirectory = "Artifacts/CampHouse/";
var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
RenderTexture target = null;
Texture2D image = null;
var previousTarget = RenderTexture.active;
try
{
    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
        "Assets/_Project/Graphics/3DModel/CampHouse/CampHouse.prefab");
    var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
    var cameraObject = new GameObject("House preview camera");
    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(cameraObject, scene);
    var camera = cameraObject.AddComponent<Camera>();
    camera.cameraType = CameraType.Preview;
    camera.scene = scene;
    camera.orthographic = true;
    camera.orthographicSize = 5.6f;
    camera.clearFlags = CameraClearFlags.SolidColor;
    camera.backgroundColor = new Color(.21f, .25f, .28f);
    camera.nearClipPlane = .1f;
    camera.farClipPlane = 100;
    camera.allowHDR = false;
    camera.allowMSAA = false;
    target = new RenderTexture(1000, 1000, 24);
    target.Create();
    camera.targetTexture = target;
    image = new Texture2D(1000, 1000, TextureFormat.RGB24, false);

    // Both lights belong to this preview scene, never the gameplay scene
    foreach (var pair in new[] { new Vector4(35, -30, 0, 1.3f), new Vector4(20, 145, 0, .65f) })
    {
        var lightObject = new GameObject("Preview light");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(lightObject, scene);
        var light = lightObject.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = pair.w;
        light.transform.eulerAngles = new Vector3(pair.x, pair.y, pair.z);
    }

    // Front, back and open-door views verify UVs, backfaces and the hinge visually
    var door = instance.GetComponentsInChildren<Transform>().Single(t => t.name == "Door");
    var viewPositions = new[] { new Vector3(-11, 9, 16), new Vector3(11, 9, -16), new Vector3(-9, 8, 16) };
    var filenames = new[] { "CampHouse_Unity_Front.png", "CampHouse_Unity_Back.png", "CampHouse_Unity_DoorOpen.png" };
    for (var i = 0; i < viewPositions.Length; i++)
    {
        door.localRotation = Quaternion.Euler(0, i == 2 ? 80 : 0, 0);
        camera.transform.position = viewPositions[i];
        camera.transform.LookAt(new Vector3(0, 3.65f, 0));
        camera.Render();
        RenderTexture.active = target;
        image.ReadPixels(new Rect(0, 0, 1000, 1000), 0, 0);
        image.Apply();
        System.IO.File.WriteAllBytes(outputDirectory + filenames[i], image.EncodeToPNG());
    }
    return "Rendered imported Unity prefab: front, back, open door";
}
finally
{
    RenderTexture.active = previousTarget;
    if (target != null)
    {
        target.Release();
        UnityEngine.Object.DestroyImmediate(target);
    }
    if (image != null)
        UnityEngine.Object.DestroyImmediate(image);
    UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
}
