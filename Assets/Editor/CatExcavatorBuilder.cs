using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;

// 把 CAT 323D 模型（Tools/export_cat323d.py 由 Blender 轉出的 FBX）做成可操作的挖土機 prefab
//   階層：Model ─ Undercarriage
//               └ Upper（迴旋）─ Boom（大臂）─ Stick（小臂）─ Bucket（挖斗）
//   關節方向依 Blender 原檔的旋轉限制換算：大臂可抬 60°／降 45°、小臂由收到底可伸出 120°、挖斗由收到底可張開 150°
public static class CatExcavatorBuilder
{
    public const string FbxPath = "Assets/Mesh/CAT323D/CAT323D.fbx";
    public const string PrefabPath = "Assets/Prefab/Excavator_CAT323D.prefab";
    public const string OldPrefabPath = "Assets/Prefab/Excavator.prefab";
    // 放大倍數：讓 1 公尺 = 2.5 Unity 單位，與原本場地、速度設定相同
    public const float ModelScale = 2.5f;

    static readonly StringBuilder log = new StringBuilder();
    public static string LastLog => log.ToString();

    [MenuItem("一臂之力/挖土機模型/建立 CAT323D 挖土機 prefab")]
    public static void BuildMenu()
    {
        Build();
        Debug.Log(LastLog);
    }

    public static GameObject Build()
    {
        log.Clear();
        var imp = (ModelImporter)AssetImporter.GetAtPath(FbxPath);
        imp.isReadable = true;
        imp.importAnimation = false;
        imp.animationType = ModelImporterAnimationType.None;
        imp.importCameras = false;
        imp.importLights = false;
        imp.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
        RemapMaterials(imp);
        imp.SaveAndReimport();
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);

        var root = new GameObject("Excavator_CAT323D");
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(model);
        PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        inst.name = "Model";
        inst.transform.SetParent(root.transform, false);
        inst.transform.localScale = Vector3.one * ModelScale;

        Transform upper = Find(inst.transform, "Upper"), boom = Find(inst.transform, "Boom"), stick = Find(inst.transform, "Stick"),
                  bucket = Find(inst.transform, "Bucket"), under = Find(inst.transform, "Undercarriage"), cabEye = Find(inst.transform, "CabEye");

        // 轉向：讓手臂朝 +Z（前方）
        Vector3 dir = bucket.position - upper.position; dir.y = 0f;
        inst.transform.rotation = Quaternion.FromToRotation(dir.normalized, Vector3.forward) * inst.transform.rotation;
        // 履帶底部貼地、履帶中心在原點
        Bounds ub = RendererBounds(under.gameObject);
        inst.transform.position -= new Vector3(ub.center.x, ub.min.y, ub.center.z);
        ub = RendererBounds(under.gameObject);
        log.AppendLine($"undercarriage bounds center={ub.center} size={ub.size}; total={RendererBounds(inst).size}");

        // ===== 碰撞體 =====
        float trackW = ub.size.x * 0.21f;
        TrackBox(root.transform, "LeftTrack", new Vector3(ub.min.x + trackW * 0.5f, ub.size.y * 0.5f, ub.center.z), new Vector3(trackW, ub.size.y, ub.size.z));
        TrackBox(root.transform, "RightTrack", new Vector3(ub.max.x - trackW * 0.5f, ub.size.y * 0.5f, ub.center.z), new Vector3(trackW, ub.size.y, ub.size.z));
        AddMeshCollider(upper, "Upper_Mesh");
        AddMeshCollider(boom, "Boom_Mesh");
        AddMeshCollider(stick, "Stick_Mesh");
        AddBucketBox(bucket);

        // ===== 關節 =====
        var rb = root.AddComponent<Rigidbody>();
        rb.mass = 120f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        Vector3 lateral = root.transform.right;
        var swingJ = MakeJoint(upper, rb, root.transform.up, 0f, 0f, false);
        var boomRb = upper.GetComponent<Rigidbody>();

        // 大臂：正轉是抬起還是下降
        bool boomPlusRaises = Probe(boom, lateral, () => stick.position.y) > 0f;
        float bMin = boomPlusRaises ? -45f : -60f, bMax = boomPlusRaises ? 60f : 45f;
        var boomJ = MakeJoint(boom, boomRb, lateral, bMin, bMax, true);
        // 小臂：正轉是否收回（挖斗銷靠近大臂根部），靜止姿勢已收到底
        bool stickPlusFolds = Probe(stick, lateral, () => Vector3.Distance(bucket.position, boom.position)) < 0f;
        var stickJ = MakeJoint(stick, boom.GetComponent<Rigidbody>(), lateral, stickPlusFolds ? -85f : -40f, stickPlusFolds ? 40f : 85f, true); // 靜止姿勢大小臂夾角約 75 度：可收到約 35 度、伸到約 160 度
        // 挖斗：正轉是否收斗（齒尖靠近小臂根部），靜止姿勢已收到底
        Vector3 teethLocal = FarthestPoint(bucket);
        bool bucketPlusCurls = Probe(bucket, lateral, () => Vector3.Distance(bucket.TransformPoint(teethLocal), stick.position)) < 0f;
        var bucketJ = MakeJoint(bucket, stick.GetComponent<Rigidbody>(), lateral, bucketPlusCurls ? -73f : -100f, bucketPlusCurls ? 100f : 73f, true); // 靜止姿勢已半收斗：再收 100 度、張開 73 度（總共約 173 度）
        log.AppendLine($"boom +raises={boomPlusRaises} stick +folds={stickPlusFolds} bucket +curls={bucketPlusCurls}");

        // ===== 油壓缸：AimConstraint =====
        SetupHydraulics(inst.transform);

        // ===== 攝影機（沿用原本 prefab 的 VR Rig 與小地圖） =====
        CopyCameras(root.transform, upper, cabEye);

        // ===== 控制 =====
        var audio = root.AddComponent<AudioSource>();
        audio.playOnAwake = false;
        audio.loop = true;
        audio.spatialBlend = 0f;
        var ctrl = root.AddComponent<ExcavatorController>();
        ctrl.audioSource = audio;
        ctrl.swing.joint = swingJ; ctrl.boom.joint = boomJ; ctrl.stick.joint = stickJ; ctrl.bucket.joint = bucketJ;
        // 搖桿方向維持與舊機型相同的操作感：數值 > 2000 時 大臂下降、小臂伸出、挖斗張開、向右迴旋
        ctrl.boom.direction = boomPlusRaises ? -1f : 1f;
        ctrl.stick.direction = stickPlusFolds ? -1f : 1f;
        ctrl.bucket.direction = bucketPlusCurls ? -1f : 1f;
        ctrl.swing.direction = 1f;
        ctrl.keyboardBoomUpSign = boomPlusRaises ? 1f : -1f;
        ctrl.keyboardStickInSign = stickPlusFolds ? 1f : -1f;
        ctrl.keyboardBucketCurlSign = bucketPlusCurls ? 1f : -1f;
        ctrl.keyboardSwingRightSign = 1f;
        ctrl.maxTravelSpeed = 4f;
        ctrl.modelUnitsPerMeter = ModelScale;   // CAT323D 是真實比例（公尺），放大 2.5 倍
        ctrl.bucketCapacityM3 = 0.75f;
        CopyFromOld(ctrl);
        root.AddComponent<Resetposition>();

        var prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);
        log.AppendLine("saved " + PrefabPath);
        return prefab;
    }

    // FBX 內的簡化材質換成 URP 材質（玻璃半透明）
    static void RemapMaterials(ModelImporter imp)
    {
        const string folder = "Assets/Mesh/CAT323D/Materials";
        System.IO.Directory.CreateDirectory(folder);
        void Map(string name, Color c, float metal, float smooth, bool transparent = false)
        {
            string path = $"{folder}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Metallic", metal);
            m.SetFloat("_Smoothness", smooth);
            if (transparent)
            {
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.SetOverrideTag("RenderType", "Transparent");
                m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetInt("_ZWrite", 0);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }
            EditorUtility.SetDirty(m);
            imp.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), name), m);
        }
        Map("CAT_Paint", new Color(0.78f, 0.07f, 0.05f), 0.15f, 0.55f);
        Map("CAT_Black", new Color(0.07f, 0.07f, 0.075f), 0f, 0.3f);
        Map("CAT_Metal", new Color(0.55f, 0.55f, 0.57f), 0.8f, 0.5f);
        Map("CAT_Chrome", new Color(0.85f, 0.85f, 0.88f), 1f, 0.85f);
        Map("CAT_Glass", new Color(0.12f, 0.17f, 0.2f, 0.3f), 0f, 0.9f, true);
        Map("CAT_Track", new Color(0.12f, 0.12f, 0.12f), 0.3f, 0.3f);
        AssetDatabase.SaveAssets();
    }

    static Transform Find(Transform t, string name)
    {
        foreach (var c in t.GetComponentsInChildren<Transform>(true)) if (c.name == name) return c;
        throw new System.Exception("模型中找不到 " + name);
    }

    static Bounds RendererBounds(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>();
        Bounds b = rs[0].bounds;
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    static void TrackBox(Transform root, string name, Vector3 center, Vector3 size)
    {
        var side = new GameObject(name).transform;
        side.SetParent(root, false);
        var t = new GameObject("Track").transform;
        t.SetParent(side, false);
        t.localPosition = center;
        var box = t.gameObject.AddComponent<BoxCollider>();
        box.size = size;
    }

    static void AddMeshCollider(Transform joint, string meshName)
    {
        var mt = Find(joint, meshName);
        var mc = mt.gameObject.AddComponent<MeshCollider>();
        mc.sharedMesh = mt.GetComponent<MeshFilter>().sharedMesh;
    }

    // 挖斗：用挖斗模型的外框做一個方塊碰撞體（土石料系統以此計算挖斗容量與挖掘範圍）
    static void AddBucketBox(Transform bucket)
    {
        var mt = Find(bucket, "Bucket_Mesh");
        var mesh = mt.GetComponent<MeshFilter>().sharedMesh;
        Vector3 mn = Vector3.positiveInfinity, mx = Vector3.negativeInfinity;
        foreach (var v in mesh.vertices)
        {
            Vector3 p = bucket.InverseTransformPoint(mt.TransformPoint(v));
            mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p);
        }
        var go = new GameObject("BucketCollider");
        go.transform.SetParent(bucket, false);
        var box = go.AddComponent<BoxCollider>();
        box.center = (mn + mx) * 0.5f;
        box.size = mx - mn;
        log.AppendLine($"bucket box local center={box.center} size={box.size} world≈{Vector3.Scale(box.size, bucket.lossyScale)}");
    }

    static Vector3 FarthestPoint(Transform bucket)
    {
        var mt = Find(bucket, "Bucket_Mesh");
        var mesh = mt.GetComponent<MeshFilter>().sharedMesh;
        float best = -1f; Vector3 res = Vector3.zero;
        foreach (var v in mesh.vertices)
        {
            Vector3 p = bucket.InverseTransformPoint(mt.TransformPoint(v));
            if (p.sqrMagnitude > best) { best = p.sqrMagnitude; res = p; }
        }
        return res;
    }

    // 試轉 +5 度，回傳量測值的變化
    static float Probe(Transform joint, Vector3 worldAxis, System.Func<float> metric)
    {
        Quaternion r0 = joint.localRotation;
        float m0 = metric();
        Vector3 axisLocal = joint.InverseTransformDirection(worldAxis);
        joint.localRotation = r0 * Quaternion.AngleAxis(5f, axisLocal);
        float m1 = metric();
        joint.localRotation = r0;
        return m1 - m0;
    }

    static jointcontrol MakeJoint(Transform t, Rigidbody connected, Vector3 worldAxis, float min, float max, bool useLimits)
    {
        var body = t.gameObject.AddComponent<Rigidbody>();
        body.isKinematic = true;
        body.useGravity = false;
        body.mass = 10f;
        var h = t.gameObject.AddComponent<HingeJoint>();
        h.connectedBody = connected;
        h.anchor = Vector3.zero;
        h.axis = t.InverseTransformDirection(worldAxis).normalized;
        h.useLimits = useLimits;
        var lim = h.limits; lim.min = min; lim.max = max; h.limits = lim;
        var jc = t.gameObject.AddComponent<jointcontrol>();
        var so = new SerializedObject(jc);
        so.FindProperty("minRotate").floatValue = useLimits ? min : -360f;
        so.FindProperty("maxRotate").floatValue = useLimits ? max : 360f;
        so.ApplyModifiedPropertiesWithoutUndo();
        return jc;
    }

    // 名稱 AIM_物件__目標：讓油壓缸筒對準目標；目標若是活塞桿（PART_Cylinder）則反向對準油壓缸筒
    static void SetupHydraulics(Transform model)
    {
        var all = model.GetComponentsInChildren<Transform>(true);
        Transform FindPart(string n)
        {
            foreach (var t in all) if (t.name == "PART_" + n || t.name.StartsWith("AIM_" + n + "__")) return t;
            return null;
        }
        int count = 0;
        var aimedBack = new HashSet<Transform>();
        foreach (var t in all)
        {
            if (!t.name.StartsWith("AIM_")) continue;
            string targetName = t.name.Substring(t.name.IndexOf("__") + 2);
            var target = FindPart(targetName);
            if (target == null) { log.AppendLine("  !! aim target not found " + t.name); continue; }
            AddAim(t, target); count++;
            if (target.name.StartsWith("PART_Cylinder") && aimedBack.Add(target)) { AddAim(target, t); count++; }
        }
        log.AppendLine($"aim constraints: {count}");
    }

    static void AddAim(Transform obj, Transform target)
    {
        Vector3 aimLocal = obj.InverseTransformDirection(target.position - obj.position).normalized;
        if (aimLocal.sqrMagnitude < 1e-6f) return;
        Vector3 helper = Mathf.Abs(Vector3.Dot(aimLocal, Vector3.up)) > 0.9f ? Vector3.right : Vector3.up;
        Vector3 upLocal = Vector3.Cross(aimLocal, Vector3.Cross(helper, aimLocal)).normalized;
        var c = obj.gameObject.AddComponent<AimConstraint>();
        c.AddSource(new ConstraintSource { sourceTransform = target, weight = 1f });
        c.aimVector = aimLocal;
        c.upVector = upLocal;
        c.worldUpType = AimConstraint.WorldUpType.ObjectRotationUp;
        c.worldUpObject = obj.parent;
        c.worldUpVector = obj.parent.InverseTransformDirection(obj.TransformDirection(upLocal));
        c.rotationAtRest = obj.localEulerAngles;
        c.rotationOffset = Vector3.zero;
        c.weight = 1f;
        c.constraintActive = true;
        c.locked = true;
    }

    static void CopyCameras(Transform root, Transform upper, Transform cabEye)
    {
        var old = PrefabUtility.LoadPrefabContents(OldPrefabPath);
        try
        {
            Transform rig = null, sec = null;
            foreach (var t in old.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "Rig" && t.GetComponent<VRCamera>() != null) rig = t;
                if (t.name == "SecCamara") sec = t;
            }
            if (rig != null)
            {
                var r = Object.Instantiate(rig.gameObject).transform;
                r.name = "Rig";
                r.SetParent(upper, true);
                r.position = cabEye.position + root.forward * (0.25f * ModelScale); // 座椅稍前，視線不被駕駛室後方擋住
                r.rotation = Quaternion.LookRotation(root.forward, Vector3.up);
                r.localScale = Vector3.one * (1f / upper.lossyScale.x);
                log.AppendLine($"rig at {r.position}");
            }
            if (sec != null)
            {
                // 小地圖：照舊機型相對位置，依車寬比例放大
                var s = Object.Instantiate(sec.gameObject).transform;
                s.name = "SecCamara";
                s.SetParent(root, false);
                s.localPosition = sec.localPosition * 1.2f;
                s.localRotation = sec.localRotation;
                log.AppendLine($"seccam local {sec.localPosition} rot {sec.localEulerAngles}");
            }
        }
        finally { PrefabUtility.UnloadPrefabContents(old); }
    }

    // 沿用舊機型的引擎聲音與輸入設定
    static void CopyFromOld(ExcavatorController ctrl)
    {
        var old = AssetDatabase.LoadAssetAtPath<GameObject>(OldPrefabPath);
        var oc = old != null ? old.GetComponent<ExcavatorController>() : null;
        if (oc == null) return;
        ctrl.idleSound = oc.idleSound;
        ctrl.armDeadLow = oc.armDeadLow; ctrl.armDeadHigh = oc.armDeadHigh;
        ctrl.armFullLow = oc.armFullLow; ctrl.armFullHigh = oc.armFullHigh;
        ctrl.trackForwardStart = oc.trackForwardStart; ctrl.trackBackwardStart = oc.trackBackwardStart;
        ctrl.trackForwardFull = oc.trackForwardFull; ctrl.trackBackwardFull = oc.trackBackwardFull;
        ctrl.swing.maxSpeed = oc.swing.maxSpeed; ctrl.boom.maxSpeed = oc.boom.maxSpeed;
        ctrl.stick.maxSpeed = oc.stick.maxSpeed; ctrl.bucket.maxSpeed = oc.bucket.maxSpeed;
    }

    // ===== 把場景裡的挖土機換成指定 prefab =====

    [MenuItem("一臂之力/挖土機模型/各站換成 CAT323D")]
    public static void UseCat() => ReplaceInAllScenes(PrefabPath);

    [MenuItem("一臂之力/挖土機模型/各站換回舊模型")]
    public static void UseOld() => ReplaceInAllScenes(OldPrefabPath);

    public static void ReplaceInAllScenes(string prefabPath)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        // 第二站
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/SampleScene2.unity");
        var ex = ReplaceExcavator(scene, prefab);
        var course = Object.FindObjectOfType<Station2Course>();
        var exam = Object.FindObjectOfType<Station2Exam>();
        if (course != null)
        {
            ex.transform.rotation = Quaternion.identity;
            YiBiTools.MeasureVehicle(ex, out float l, out float w);
            course.vehicleLength = Mathf.Round(l * 10f) / 10f;
            course.vehicleWidth = Mathf.Round(w * 10f) / 10f;
            course.Build();
            YiBiTools.PlaceExcavatorInStall(ex, course);
            log.AppendLine($"station2 L={course.vehicleLength} W={course.vehicleWidth}");
        }
        if (exam != null) exam.excavator = ex.GetComponent<ExcavatorController>();
        YiBiTools.ApplySceneLighting();
        EditorSceneManager.SaveScene(scene);

        // 第三、四站（場地依新機型重新量測產生）
        foreach (var path in new[] { "Assets/Scenes/SampleScene3.unity", "Assets/Scenes/SampleScene4.unity" })
        {
            scene = EditorSceneManager.OpenScene(path);
            ReplaceExcavator(scene, prefab);
            EditorSceneManager.SaveScene(scene);
        }
        YiBiTools.SetupStation3Scene();
        YiBiTools.SetupStation4Scene();
    }

    static GameObject ReplaceExcavator(UnityEngine.SceneManagement.Scene scene, GameObject prefab)
    {
        Vector3 pos = Vector3.zero; Quaternion rot = Quaternion.identity;
        foreach (var r in scene.GetRootGameObjects())
        {
            if (r.GetComponent<ExcavatorController>() == null) continue;
            pos = r.transform.position; rot = r.transform.rotation;
            Object.DestroyImmediate(r);
        }
        var ex = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        ex.transform.SetPositionAndRotation(pos, rot);
        return ex;
    }
}
