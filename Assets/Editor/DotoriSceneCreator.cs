using Cinemachine;
using Fusion;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 소리 노출 · 윤곽선/컬러 시야 전환 · 앉아서 이동 테스트 전용 임시 씬(Assets/Scenes/DotoriScene.unity) 생성기.
/// 기존 씬이나 EditorBuildSettings는 수정하지 않습니다.
/// </summary>
public static class DotoriSceneCreator
{
    private const string ScenePath = "Assets/Scenes/DotoriScene.unity";
    private const string PlayerPrefabPath = "Assets/Prefab/Player.prefab";
    private const string MaterialFolder = "Assets/Material/DotoriSandbox";

    [MenuItem("Tools/DaeGyeongJaem/Create DotoriScene")]
    public static void CreateDotoriSceneMenu()
    {
        CreateDotoriSceneInternal();
    }

    public static void CreateDotoriSceneBatch()
    {
        CreateDotoriSceneInternal();
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    private static void CreateDotoriSceneInternal()
    {
        EnsureFolder(MaterialFolder);

        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // 1. Camera (MainCamera + CinemachineBrain)
        var camGo = new GameObject("Main Camera");
        camGo.tag = "MainCamera";
        camGo.transform.position = new Vector3(0f, 4f, -8f);
        camGo.transform.rotation = Quaternion.Euler(18f, 0f, 0f);
        Camera cam = camGo.AddComponent<Camera>();
        cam.nearClipPlane = 0.25f;
        cam.farClipPlane = 200f;
        camGo.AddComponent<AudioListener>();
        camGo.AddComponent<CinemachineBrain>();

        // 2. Directional Light
        var lightGo = new GameObject("Directional Light");
        lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        Light light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.15f;
        light.color = new Color(1f, 0.97f, 0.92f);
        light.shadows = LightShadows.Soft;

        // 3. Sandbox Bootstrap (Host / Client / Auto / Single)
        var bootstrapGo = new GameObject("DotoriSandboxBootstrap");
        DotoriVisionSandboxBootstrap bootstrap = bootstrapGo.AddComponent<DotoriVisionSandboxBootstrap>();
        NetworkObject playerPrefab = AssetDatabase.LoadAssetAtPath<NetworkObject>(PlayerPrefabPath);
        if (playerPrefab != null)
        {
            var so = new SerializedObject(bootstrap);
            so.FindProperty("playerPrefab").objectReferenceValue = playerPrefab;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        else
        {
            Debug.LogWarning($"[DotoriSceneCreator] Player.prefab을 찾지 못했습니다: {PlayerPrefabPath}");
        }

        // 4. Arena Materials (컬러 시야 전환/3D 구 노출이 명확히 보이도록 채도 높은 색상 사용)
        Material floorMat = CreateOrLoadMaterial("SandboxFloor", new Color(0.24f, 0.27f, 0.31f));
        Material boundaryMat = CreateOrLoadMaterial("SandboxBoundary", new Color(0.32f, 0.38f, 0.48f));
        Material coverWallMat = CreateOrLoadMaterial("SandboxCoverWall", new Color(0.85f, 0.32f, 0.24f));
        Material climbWallMat = CreateOrLoadMaterial("SandboxClimbWall", new Color(0.22f, 0.62f, 0.85f));
        Material platformMat = CreateOrLoadMaterial("SandboxPlatform", new Color(0.86f, 0.68f, 0.22f));
        Material tunnelMat = CreateOrLoadMaterial("SandboxTunnel", new Color(0.45f, 0.78f, 0.34f));

        int wallLayer = LayerMask.NameToLayer("Wall");
        if (wallLayer < 0) wallLayer = 0;

        var envRoot = new GameObject("Environment");

        // 5. Floor & Outer Walls
        GameObject floor = CreateBox("Floor", envRoot.transform, new Vector3(0f, -0.5f, 15f), new Vector3(80f, 1f, 90f), floorMat);
        floor.tag = "Ground";

        CreateBox("Wall_North", envRoot.transform, new Vector3(0f, 4f, 60f), new Vector3(80f, 8f, 1f), boundaryMat, wallLayer);
        CreateBox("Wall_South", envRoot.transform, new Vector3(0f, 4f, -30f), new Vector3(80f, 8f, 1f), boundaryMat, wallLayer);
        CreateBox("Wall_East", envRoot.transform, new Vector3(40f, 4f, 15f), new Vector3(1f, 8f, 90f), boundaryMat, wallLayer);
        CreateBox("Wall_West", envRoot.transform, new Vector3(-40f, 4f, 15f), new Vector3(1f, 8f, 90f), boundaryMat, wallLayer);

        // 6. Distance Markers along +Z (5m, 10m, 15m, 20m, 25m, 30m)
        var markerRoot = new GameObject("DistanceMarkers");
        markerRoot.transform.SetParent(envRoot.transform);
        float[] distances = { 5f, 10f, 15f, 20f, 25f, 30f };
        Color[] colors =
        {
            new Color(0.20f, 0.85f, 0.35f), // 5m (0~10m: 5s / Walk 10m)
            new Color(0.15f, 0.82f, 0.85f), // 10m boundary
            new Color(0.95f, 0.85f, 0.20f), // 15m (10~20m: 3s / Run 20m)
            new Color(0.98f, 0.55f, 0.15f), // 20m boundary
            new Color(0.90f, 0.28f, 0.80f), // 25m (20~30m: 1s / Fall 30m)
            new Color(0.92f, 0.18f, 0.22f)  // 30m boundary
        };

        for (int i = 0; i < distances.Length; i++)
        {
            float z = distances[i];
            Material markerMat = CreateOrLoadMaterial($"DistanceMarker_{z:0}m", colors[i]);

            // Floor strip
            GameObject strip = CreateBox($"Line_{z:0}m", markerRoot.transform, new Vector3(0f, 0.01f, z), new Vector3(24f, 0.04f, 0.25f), markerMat);
            Object.DestroyImmediate(strip.GetComponent<Collider>());

            // Side pillars
            CreateBox($"Pillar_{z:0}m_L", markerRoot.transform, new Vector3(-7f, 1.75f, z), new Vector3(0.8f, 3.5f, 0.8f), markerMat, wallLayer);
            CreateBox($"Pillar_{z:0}m_R", markerRoot.transform, new Vector3(7f, 1.75f, z), new Vector3(0.8f, 3.5f, 0.8f), markerMat, wallLayer);
        }

        // 7. Occlusion Walls (벽 가림 / 3D 구 비투과 확인용)
        var occlusionRoot = new GameObject("OcclusionWalls");
        occlusionRoot.transform.SetParent(envRoot.transform);
        CreateBox("CoverWall_NearLeft", occlusionRoot.transform, new Vector3(-3.5f, 1.5f, 7f), new Vector3(3.5f, 3f, 0.6f), coverWallMat, wallLayer);
        CreateBox("CoverWall_MidRight", occlusionRoot.transform, new Vector3(3.8f, 1.75f, 13f), new Vector3(4.5f, 3.5f, 0.6f), coverWallMat, wallLayer);
        CreateBox("CoverWall_FarCenter", occlusionRoot.transform, new Vector3(0f, 2f, 22f), new Vector3(5f, 4f, 0.8f), coverWallMat, wallLayer);

        // 8. Climbing & Fall Test Tower (x = -14m)
        var climbRoot = new GameObject("ClimbAndFallZone");
        climbRoot.transform.SetParent(envRoot.transform);
        CreateBox("ClimbWall_Main", climbRoot.transform, new Vector3(-14f, 5f, 10f), new Vector3(1.2f, 10f, 8f), climbWallMat, wallLayer);

        GameObject step1 = CreateBox("FallPlatform_2m", climbRoot.transform, new Vector3(-11f, 1f, 6f), new Vector3(3.5f, 2f, 3.5f), platformMat, wallLayer);
        step1.tag = "Ground";
        GameObject step2 = CreateBox("FallPlatform_4m", climbRoot.transform, new Vector3(-11f, 2f, 10f), new Vector3(3.5f, 4f, 3.5f), platformMat, wallLayer);
        step2.tag = "Ground";
        GameObject step3 = CreateBox("FallPlatform_7m", climbRoot.transform, new Vector3(-11f, 3.5f, 14f), new Vector3(3.5f, 7f, 3.5f), platformMat, wallLayer);
        step3.tag = "Ground";

        // 9. Crouch Tunnel (x = +12m, 천장 높이 1.35m -> 서서 못 지나가고 앉아서 통과)
        var crouchRoot = new GameObject("CrouchTunnelZone");
        crouchRoot.transform.SetParent(envRoot.transform);
        CreateBox("Tunnel_WallL", crouchRoot.transform, new Vector3(10f, 1.5f, 10f), new Vector3(0.5f, 3f, 8f), tunnelMat, wallLayer);
        CreateBox("Tunnel_WallR", crouchRoot.transform, new Vector3(14f, 1.5f, 10f), new Vector3(0.5f, 3f, 8f), tunnelMat, wallLayer);
        CreateBox("Tunnel_LowCeiling", crouchRoot.transform, new Vector3(12f, 1.65f, 10f), new Vector3(4.5f, 0.6f, 8f), tunnelMat, wallLayer);

        // 10. Spawn markers (visual reference only)
        CreateMarkerDisc("SeekerSpawnMarker", envRoot.transform, new Vector3(0f, 0.015f, 0f), new Color(0.95f, 0.2f, 0.2f));
        CreateMarkerDisc("RunnerSpawnMarker", envRoot.transform, new Vector3(0f, 0.015f, 8f), new Color(0.2f, 0.65f, 0.98f));

        EditorSceneManager.SaveScene(scene, ScenePath);
        Debug.Log($"[DotoriSceneCreator] 테스트 씬 생성 완료: {ScenePath}");
    }

    private static GameObject CreateBox(
        string name,
        Transform parent,
        Vector3 position,
        Vector3 scale,
        Material material,
        int layer = 0)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.position = position;
        go.transform.localScale = scale;
        go.layer = layer;
        if (material != null)
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
        return go;
    }

    private static void CreateMarkerDisc(string name, Transform parent, Vector3 position, Color color)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.position = position;
        go.transform.localScale = new Vector3(1.4f, 0.02f, 1.4f);
        Object.DestroyImmediate(go.GetComponent<Collider>());
        Material mat = CreateOrLoadMaterial(name, color);
        if (mat != null)
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
    }

    private static Material CreateOrLoadMaterial(string name, Color color)
    {
        string matPath = $"{MaterialFolder}/{name}.mat";
        Material existing = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (existing != null)
        {
            ApplyUrpColor(existing, color);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            shader = Shader.Find("Standard");

        var mat = new Material(shader);
        ApplyUrpColor(mat, color);
        AssetDatabase.CreateAsset(mat, matPath);
        return mat;
    }

    private static void ApplyUrpColor(Material mat, Color color)
    {
        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color"))
            mat.SetColor("_Color", color);
    }

    private static void EnsureFolder(string assetPath)
    {
        if (AssetDatabase.IsValidFolder(assetPath))
            return;

        string parent = Path.GetDirectoryName(assetPath)?.Replace("\\", "/");
        string folderName = Path.GetFileName(assetPath);
        if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
            EnsureFolder(parent);

        AssetDatabase.CreateFolder(parent, folderName);
    }
}
