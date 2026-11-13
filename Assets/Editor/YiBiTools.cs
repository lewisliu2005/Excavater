using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// 「一臂之力」專案的編輯器工具（上方選單：一臂之力）
public static class YiBiTools
{
    public const string MaterialFolder = "Assets/Station2/Materials";
    public const string SymbolFolder = "Assets/Station2/Symbols";
    public const string ConeModelPath = "Assets/Mesh/cone.skp";

    public static readonly string[] BuildScenes =
    {
        "Assets/Scenes/Menu.unity",
        "Assets/Scenes/SampleScene2.unity",
        "Assets/Scenes/SampleScene3.unity",
        "Assets/Scenes/SampleScene4.unity",
    };

    [MenuItem("一臂之力/重建第二站場地（依 Station2Course 參數）")]
    public static void RebuildStation2Course()
    {
        var course = Object.FindObjectOfType<Station2Course>();
        if (course == null)
        {
            EditorUtility.DisplayDialog("一臂之力", "目前開啟的場景沒有 Station2Course，請先開啟 SampleScene2。", "確定");
            return;
        }
        AssignCourseAssets(course);
        course.Build();
        EditorUtility.SetDirty(course);
        EditorSceneManager.MarkSceneDirty(course.gameObject.scene);
    }

    [MenuItem("一臂之力/設定建置場景（Menu、第二～四站）")]
    public static void SetBuildScenes()
    {
        var list = new List<EditorBuildSettingsScene>();
        foreach (var s in BuildScenes) list.Add(new EditorBuildSettingsScene(s, true));
        EditorBuildSettings.scenes = list.ToArray();
    }

    // 建立場地需要的材質、交通錐模型
    public static void AssignCourseAssets(Station2Course c)
    {
        c.groundMaterial = EnsureMaterial("Ground", new Color(0.42f, 0.42f, 0.40f));
        c.lineMaterial = EnsureMaterial("Line", new Color(0.96f, 0.96f, 0.96f));
        c.markerMaterial = EnsureMaterial("Marker", new Color(0.95f, 0.8f, 0.15f));
        c.stallMaterial = EnsureMaterial("Stall", new Color(0.33f, 0.40f, 0.47f));
        c.turnAreaMaterial = EnsureMaterial("TurnArea", new Color(0.27f, 0.40f, 0.58f));
        c.airDigMaterial = EnsureMaterial("AirDig", new Color(0.78f, 0.47f, 0.2f));
        c.pauseMaterial = EnsureMaterial("Pause", new Color(0.32f, 0.52f, 0.34f));
        c.highlightMaterial = EnsureMaterial("Highlight", new Color(0.45f, 1f, 0.45f), new Color(0.2f, 0.6f, 0.2f));
        if (c.conePrefab == null) c.conePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ConeModelPath);
    }

    static Material EnsureMaterial(string name, Color color, Color? emission = null)
    {
        Directory.CreateDirectory(MaterialFolder);
        string path = $"{MaterialFolder}/Station2_{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.SetColor("_BaseColor", color);
        mat.color = color;
        mat.SetFloat("_Smoothness", 0.1f);
        if (emission.HasValue)
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emission.Value);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        EditorUtility.SetDirty(mat);
        return mat;
    }

    // 儀表符號圖片（設定成 Sprite 後載入）
    public static Sprite[] LoadSymbolSprites()
    {
        var sprites = new Sprite[20];
        for (int i = 0; i < 20; i++)
        {
            string path = $"{SymbolFolder}/symbol_{i + 1:00}.png";
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) continue;
            if (importer.textureType != TextureImporterType.Sprite || importer.mipmapEnabled)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.mipmapEnabled = false;
                importer.SaveAndReimport();
            }
            sprites[i] = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }
        return sprites;
    }

    // 量測挖土機尺寸：L＝全車長（前後），W＝履帶外側寬度
    public static void MeasureVehicle(GameObject root, out float length, out float width)
    {
        Transform t = root.transform;
        float zMin = float.PositiveInfinity, zMax = float.NegativeInfinity;
        foreach (var r in root.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled || r is ParticleSystemRenderer) continue;
            Bounds b = r.bounds;
            for (int k = 0; k < 8; k++)
            {
                Vector3 p = t.InverseTransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1)));
                zMin = Mathf.Min(zMin, p.z); zMax = Mathf.Max(zMax, p.z);
            }
        }
        float xMin = float.PositiveInfinity, xMax = float.NegativeInfinity;
        foreach (var col in root.GetComponentsInChildren<Collider>())
        {
            if (col.transform.parent == null || !col.transform.parent.name.Contains("Track")) continue;
            Bounds b = col.bounds;
            for (int k = 0; k < 8; k++)
            {
                Vector3 p = t.InverseTransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1)));
                xMin = Mathf.Min(xMin, p.x); xMax = Mathf.Max(xMax, p.x);
            }
        }
        length = zMax - zMin;
        width = xMax - xMin;
    }

    // 編輯時先把挖土機擺進停車格（執行時測驗程式會再精確擺放一次）
    public static void PlaceExcavatorInStall(GameObject excavator, Station2Course course)
    {
        PlaceExcavatorAt(excavator, course.StallCenterWorld, course.ForwardYaw);
    }

    public static void PlaceExcavatorAt(GameObject excavator, Vector3 target, float yaw)
    {
        excavator.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        Bounds tracks = new Bounds();
        bool any = false;
        foreach (var col in excavator.GetComponentsInChildren<Collider>())
        {
            if (col.transform.parent == null || !col.transform.parent.name.Contains("Track")) continue;
            if (!any) { tracks = col.bounds; any = true; } else tracks.Encapsulate(col.bounds);
        }
        if (!any) return;
        excavator.transform.position += new Vector3(target.x - tracks.center.x, target.y - tracks.min.y + 0.05f, target.z - tracks.center.z);
    }

    // ===== 第三、四站 =====

    [MenuItem("一臂之力/建立第三站場景（裝車作業）")]
    public static void SetupStation3Scene() => SetupStationScene<Station3Course, Station3Exam>("Assets/Scenes/SampleScene3.unity", "Station3Course", "Station3Exam", -40f);

    [MenuItem("一臂之力/建立第四站場景（挖溝回填整平）")]
    public static void SetupStation4Scene() => SetupStationScene<Station4Course, Station4Exam>("Assets/Scenes/SampleScene4.unity", "Station4Course", "Station4Exam", 30f);

    // 把關卡場景整理成：場地（程式產生）＋挖土機＋測驗流程；舊的場地模型保留但關閉
    static void SetupStationScene<TCourse, TExam>(string scenePath, string courseName, string examName, float lightYaw)
        where TCourse : StationCourse where TExam : ExamBase
    {
        var scene = EditorSceneManager.OpenScene(scenePath);
        GameObject excavator = null;
        // 先刪掉舊的場地、測驗流程（依型別與名稱，避免重複）
        var remove = new List<GameObject>();
        foreach (var root in scene.GetRootGameObjects())
            if (root.name == "GameHud" || root.name == courseName || root.name == examName ||
                root.GetComponentInChildren<TCourse>(true) != null || root.GetComponentInChildren<TExam>(true) != null)
                remove.Add(root);
        foreach (var r in remove) Object.DestroyImmediate(r);
        foreach (var root in scene.GetRootGameObjects())
        {
            if (root.GetComponent<ExcavatorController>() != null) { excavator = root; continue; }
            string n = root.name;
            if (n.StartsWith("場地圖") || n == "Plane" || n == "scene" || n == "SpherePoolManager" || n == "WallManager" || n == "solid")
                root.SetActive(false);
        }
        if (excavator == null)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/Excavator.prefab");
            excavator = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        }

        var courseGo = new GameObject(courseName);
        var course = courseGo.AddComponent<TCourse>();
        excavator.transform.rotation = Quaternion.identity;
        MeasureVehicle(excavator, out float l, out float w);
        course.vehicleLength = Mathf.Round(l * 10f) / 10f;
        course.vehicleWidth = Mathf.Round(w * 10f) / 10f;
        course.unitsPerMeter = 2.5f;
        AssignStationAssets(course);
        course.Build();
        PlaceExcavatorAt(excavator, course.StallCenterWorld, course.ForwardYaw);

        var examGo = new GameObject(examName);
        var exam = examGo.AddComponent<TExam>();
        exam.excavator = excavator.GetComponent<ExcavatorController>();
        var f = typeof(TExam).GetField("course");
        if (f != null) f.SetValue(exam, course);

        var light = GameObject.Find("Directional Light");
        if (light != null) light.transform.rotation = Quaternion.Euler(50f, lightYaw, 0f);
        ApplySceneLighting();
        EnsureDustMaterial();
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    [MenuItem("一臂之力/建立塵土特效材質")]
    public static void EnsureDustMaterial()
    {
        const string folder = "Assets/Resources/YiBi";
        Directory.CreateDirectory(folder);
        string texPath = folder + "/SoilDust.png";
        if (!File.Exists(texPath))
        {
            File.WriteAllBytes(texPath, SoilDust.SoftCircle().EncodeToPNG());
            AssetDatabase.ImportAsset(texPath);
            var ti = (TextureImporter)AssetImporter.GetAtPath(texPath);
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = false;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.SaveAndReimport();
        }
        string matPath = folder + "/SoilDust.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (m == null)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
            AssetDatabase.CreateAsset(m, matPath);
        }
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetInt("_ZWrite", 0);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = 3000;
        m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texPath));
        EditorUtility.SetDirty(m);
        AssetDatabase.SaveAssets();
    }

    // 環境光：背光面不要全黑
    public static void ApplySceneLighting()
    {
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.62f, 0.66f, 0.72f);
        RenderSettings.ambientEquatorColor = new Color(0.48f, 0.47f, 0.45f);
        RenderSettings.ambientGroundColor = new Color(0.3f, 0.28f, 0.25f);
    }

    public static void AssignStationAssets(StationCourse c)
    {
        c.groundMaterial = EnsureMaterial("Ground", new Color(0.42f, 0.42f, 0.40f));
        c.lineMaterial = EnsureMaterial("Line", new Color(0.96f, 0.96f, 0.96f));
        c.markerMaterial = EnsureMaterial("Marker", new Color(0.95f, 0.8f, 0.15f));
        c.soilMaterial = EnsureMaterial("Soil", new Color(0.47f, 0.33f, 0.2f));
        c.forbiddenMaterial = EnsureMaterial("Forbidden", new Color(0.85f, 0.2f, 0.2f));
        c.truckMaterial = EnsureMaterial("Truck", new Color(0.95f, 0.6f, 0.12f));
        c.truckCabMaterial = EnsureMaterial("TruckCab", new Color(0.2f, 0.35f, 0.7f));
        c.darkMaterial = EnsureMaterial("Dark", new Color(0.15f, 0.15f, 0.16f));
        if (c.conePrefab == null) c.conePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ConeModelPath);
    }
}
