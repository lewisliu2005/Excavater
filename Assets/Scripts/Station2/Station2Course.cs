using System.Collections.Generic;
using UnityEngine;

// 第二站「作業前檢查」場地（依勞動部挖掘機術科第二站場地佈置圖）
//   L = 全車長、W = 全車寬，尺寸都依此換算
//   座標：本物件為原點（停車格那條車道的左下角），+Z 為前進方向、+X 為右邊
//
//            ┌──────┐ 暫停區 1.1L
//            │      │ 0.5L
//            │      └─┐
//            │  主    │ 迴旋測試區（右側 1.5W 寬，中段 1L）
//            │  車    │ ＋ 空挖測試區（中間 0.5W 寬的島）
//            │  道    │ 3.6L
//            │      ┌─┘
//            │      │ 0.5L
//            └停車格┘ 1.1L
public class Station2Course : MonoBehaviour
{
    public enum Zone { None, Stall, TurnArea, AirDig, Pause }

    public struct Segment
    {
        public Vector2 a, b;
        public string name;
        public Segment(Vector2 a, Vector2 b, string name) { this.a = a; this.b = b; this.name = name; }
    }

    [Header("機具尺寸（Unity 單位）")]
    [Tooltip("全車長 L（行駛姿態含挖臂）")]
    public float vehicleLength = 15.9f;
    [Tooltip("全車寬 W")]
    public float vehicleWidth = 7.3f;
    [Tooltip("1 公尺等於幾個 Unity 單位（用來換算 120cm、60cm、50cm 等尺寸）")]
    public float unitsPerMeter = 2.5f;

    [Header("外觀")]
    public float lineWidthMeters = 0.15f;
    public float coneHeightMeters = 0.7f;
    public Material groundMaterial;
    public Material lineMaterial;
    public Material markerMaterial;
    public Material stallMaterial;
    public Material turnAreaMaterial;
    public Material airDigMaterial;
    public Material pauseMaterial;
    public Material highlightMaterial;
    public GameObject conePrefab;

    [Header("練習球池（在停車格左側，不列入第二站評分）")]
    public bool practicePool = true;
    public float poolSizeMeters = 4f;
    public float poolFillMeters = 0.9f;
    public float poolWallMeters = 1.1f;
    public Material poolWallMaterial;
    public SoilField PoolField { get; private set; }
    public List<Collider> PoolWalls { get; } = new List<Collider>();
    // 停車格左側、作業範圍外：機具停在停車格內向左迴旋就挖得到
    public Rect PoolRect
    {
        get
        {
            float size = poolSizeMeters * U, gap = Mathf.Max(3.2f * U, 0.5f * W + 1.4f * U); // 上機體尾部迴旋半徑約 2.8m，不能掃到池壁
            return new Rect(StallRect.center.x - gap - size, StallRect.center.y - size * 0.5f, size, size);
        }
    }
    [Tooltip("開始遊戲時依目前參數重新產生場地")]
    public bool rebuildOnStart = true;

    // ===== 尺寸 =====
    float L => vehicleLength;
    float W => vehicleWidth;
    float U => unitsPerMeter;
    public float LaneWidth => W + 1.2f * U;
    public float StallWidth => W + 0.6f * U;
    float Chamfer => 0.5f * U;
    float XIsland1 => LaneWidth + 0.5f * W;
    float XRight => LaneWidth + 2f * W;
    float ZStallTop => 1.1f * L;
    float ZWide0 => 1.6f * L;
    float ZWide1 => 5.2f * L;
    float ZPause0 => 5.7f * L;
    float ZTop => 6.8f * L;
    float ZTurn0 => ZWide0 + 1.3f * L;
    float ZTurn1 => ZWide0 + 2.3f * L;
    public float LineHalfWidth => lineWidthMeters * U * 0.5f;

    public Rect StallRect => new Rect((LaneWidth - StallWidth) * 0.5f, 0f, StallWidth, ZStallTop);
    public Rect PauseRect => new Rect(0f, ZPause0, LaneWidth, ZTop - ZPause0);
    public Rect TurnRect => new Rect(XIsland1, ZTurn0, XRight - XIsland1, ZTurn1 - ZTurn0);
    public Rect WorkRect => new Rect(-0.5f * W, -0.5f * L, XRight + W, ZTop + L);

    public Vector2[] IslandPolygon => new[]
    {
        new Vector2(LaneWidth, ZTurn0),
        new Vector2(LaneWidth + 0.25f * W, ZTurn0),
        new Vector2(LaneWidth + 0.45f * W, ZTurn0 + 0.15f * L),
        new Vector2(LaneWidth + 0.45f * W, ZTurn1 - 0.15f * L),
        new Vector2(LaneWidth + 0.25f * W, ZTurn1),
        new Vector2(LaneWidth, ZTurn1),
    };

    public Vector2[] OuterPolygon => new[]
    {
        new Vector2(0f, 0f),
        new Vector2(0f, ZTop),
        new Vector2(LaneWidth, ZTop),
        new Vector2(LaneWidth, ZWide1 + Chamfer),
        new Vector2(LaneWidth + Chamfer, ZWide1),
        new Vector2(XRight, ZWide1),
        new Vector2(XRight, ZWide0),
        new Vector2(LaneWidth + Chamfer, ZWide0),
        new Vector2(LaneWidth, ZWide0 - Chamfer),
        new Vector2(LaneWidth, 0f),
    };

    // 不可壓的線（車道線、停車格線、空挖測試區島）
    public List<Segment> PenaltyLines
    {
        get
        {
            var list = new List<Segment>();
            AddPolygon(list, OuterPolygon, "車道線");
            AddPolygon(list, IslandPolygon, "空挖測試區邊線");
            Rect s = StallRect;
            list.Add(new Segment(new Vector2(s.xMin, 0f), new Vector2(s.xMin, s.yMax), "停車格線"));
            list.Add(new Segment(new Vector2(s.xMax, 0f), new Vector2(s.xMax, s.yMax), "停車格線"));
            return list;
        }
    }

    static void AddPolygon(List<Segment> list, Vector2[] poly, string name)
    {
        for (int i = 0; i < poly.Length; i++) list.Add(new Segment(poly[i], poly[(i + 1) % poly.Length], name));
    }

    // ===== 座標轉換 =====
    public Vector2 ToLocal(Vector3 world)
    {
        Vector3 p = transform.InverseTransformPoint(world);
        return new Vector2(p.x, p.z);
    }

    public Vector3 ToWorld(Vector2 local, float height = 0f) => transform.TransformPoint(new Vector3(local.x, height, local.y));

    public float GroundY => transform.position.y;
    public float ForwardYaw => transform.eulerAngles.y;
    public Vector3 StallCenterWorld => ToWorld(StallRect.center);

    // ===== 判定 =====
    public static bool AllInside(Rect r, Vector2[] pts)
    {
        foreach (var p in pts) if (!r.Contains(p)) return false;
        return true;
    }

    public static bool PointInPolygon(Vector2 p, Vector2[] poly)
    {
        bool inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
        {
            if ((poly[i].y > p.y) != (poly[j].y > p.y) &&
                p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x)
                inside = !inside;
        }
        return inside;
    }

    public Zone ZoneAt(Vector2 p)
    {
        if (StallRect.Contains(p)) return Zone.Stall;
        if (PauseRect.Contains(p)) return Zone.Pause;
        if (TurnRect.Contains(p)) return Zone.TurnArea;
        if (PointInPolygon(p, IslandPolygon)) return Zone.AirDig;
        return Zone.None;
    }

    public string DescribeLocation(Vector2 p)
    {
        switch (ZoneAt(p))
        {
            case Zone.Stall: return "停車格";
            case Zone.Pause: return "暫停區";
            case Zone.TurnArea: return "迴旋測試區";
            case Zone.AirDig: return "空挖測試區";
        }
        if (p.y < ZStallTop) return "停車格旁";
        if (p.y < ZWide0) return "出口斜角處";
        if (p.y < ZTurn0) return p.x > LaneWidth ? "前往迴旋測試區途中" : "主車道下段";
        if (p.y < ZTurn1) return p.x > LaneWidth ? "迴旋測試區旁" : "主車道（空挖測試區旁）";
        if (p.y < ZWide1) return p.x > LaneWidth ? "離開迴旋測試區途中" : "主車道上段";
        if (p.y < ZPause0) return "暫停區前斜角處";
        return "暫停區旁";
    }

    List<Segment> cachedLines;

    // 四邊形（履帶）是否壓到線，回傳壓到的線
    public bool QuadTouchesLines(Vector2[] quad, out Segment hit)
    {
        float hw = LineHalfWidth;
        if (cachedLines == null) cachedLines = PenaltyLines;
        foreach (var seg in cachedLines)
        {
            if (QuadTouchesSegment(quad, seg.a, seg.b, hw)) { hit = seg; return true; }
        }
        hit = default;
        return false;
    }

    static bool QuadTouchesSegment(Vector2[] q, Vector2 a, Vector2 b, float halfWidth)
    {
        if (PointInPolygon(a, q) || PointInPolygon(b, q)) return true;
        for (int i = 0; i < q.Length; i++)
        {
            Vector2 c = q[i], d = q[(i + 1) % q.Length];
            if (SegmentDistance(a, b, c, d) <= halfWidth) return true;
        }
        return false;
    }

    static float SegmentDistance(Vector2 p1, Vector2 p2, Vector2 q1, Vector2 q2)
    {
        if (SegmentsIntersect(p1, p2, q1, q2)) return 0f;
        return Mathf.Min(Mathf.Min(PointSeg(p1, q1, q2), PointSeg(p2, q1, q2)), Mathf.Min(PointSeg(q1, p1, p2), PointSeg(q2, p1, p2)));
    }

    static float PointSeg(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = ab.sqrMagnitude < 1e-8f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
        return Vector2.Distance(p, a + ab * t);
    }

    static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

    static bool SegmentsIntersect(Vector2 p1, Vector2 p2, Vector2 q1, Vector2 q2)
    {
        float d1 = Cross(q2 - q1, p1 - q1), d2 = Cross(q2 - q1, p2 - q1);
        float d3 = Cross(p2 - p1, q1 - p1), d4 = Cross(p2 - p1, q2 - p1);
        return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
    }

    // ===== 場地外觀 =====
    readonly Dictionary<Zone, Renderer> highlights = new Dictionary<Zone, Renderer>();
    Zone highlighted = Zone.None;
    public List<TrafficCone> Cones { get; } = new List<TrafficCone>();

    void Awake()
    {
        if (rebuildOnStart) Build();
        else CollectExisting();
    }

    void CollectExisting()
    {
        Cones.Clear();
        Cones.AddRange(GetComponentsInChildren<TrafficCone>(true));
        highlights.Clear();
        foreach (var r in GetComponentsInChildren<Renderer>(true))
        {
            if (!r.name.StartsWith("Highlight_")) continue;
            if (System.Enum.TryParse(r.name.Substring("Highlight_".Length), out Zone z)) highlights[z] = r;
        }
        SetHighlight(Zone.None);
    }

    void Update()
    {
        if (highlighted != Zone.None && highlights.TryGetValue(highlighted, out var r) && r != null)
        {
            // 目標區域閃爍
            r.enabled = Mathf.Repeat(Time.time, 1f) < 0.65f;
        }
    }

    public void SetHighlight(Zone zone)
    {
        highlighted = zone;
        foreach (var kv in highlights) if (kv.Value != null) kv.Value.enabled = kv.Key == zone;
    }

    [ContextMenu("重建場地")]
    public void Build()
    {
        cachedLines = null;
        var old = transform.Find("Generated");
        if (old != null)
        {
            if (Application.isPlaying) { old.gameObject.SetActive(false); Destroy(old.gameObject); }
            else DestroyImmediate(old.gameObject);
        }
        var root = new GameObject("Generated").transform;
        root.SetParent(transform, false);

        float lineW = lineWidthMeters * U;

        // 地面
        Rect wr = WorkRect;
        float margin = W * 1.5f;
        var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ground.name = "Ground";
        ground.tag = "terrain";
        ground.transform.SetParent(root, false);
        ground.transform.localScale = new Vector3(wr.width + margin * 2f, 1f, wr.height + margin * 2f);
        ground.transform.localPosition = new Vector3(wr.center.x, -0.5f, wr.center.y);
        SetMat(ground, groundMaterial);

        // 區域底色
        Quad(root, "Fill_Stall", StallRect, 0.004f, stallMaterial);
        Quad(root, "Fill_Pause", PauseRect, 0.004f, pauseMaterial);
        Quad(root, "Fill_Turn", TurnRect, 0.004f, turnAreaMaterial);
        Polygon(root, "Fill_AirDig", IslandPolygon, 0.004f, airDigMaterial);

        // 目標區域提示（閃爍）
        highlights.Clear();
        highlights[Zone.Stall] = Quad(root, "Highlight_Stall", StallRect, 0.007f, highlightMaterial);
        highlights[Zone.Pause] = Quad(root, "Highlight_Pause", PauseRect, 0.007f, highlightMaterial);
        highlights[Zone.TurnArea] = Quad(root, "Highlight_TurnArea", TurnRect, 0.007f, highlightMaterial);
        highlights[Zone.AirDig] = Polygon(root, "Highlight_AirDig", IslandPolygon, 0.007f, highlightMaterial);

        // 不可壓的線（白色實線）
        foreach (var seg in PenaltyLines) Line(root, "Line_" + seg.name, seg.a, seg.b, lineW, 0.012f, lineMaterial);

        // 標示線（黃色，不算壓線）
        Line(root, "Marker_StallTop", new Vector2(0f, ZStallTop), new Vector2(LaneWidth, ZStallTop), lineW, 0.011f, markerMaterial);
        Line(root, "Marker_PauseBottom", new Vector2(0f, ZPause0), new Vector2(LaneWidth, ZPause0), lineW, 0.011f, markerMaterial);
        DashedRect(root, "Marker_Turn", TurnRect, lineW, markerMaterial);
        DashedRect(root, "WorkArea", WorkRect, lineW * 1.5f, lineMaterial);

        // 文字標示
        Label(root, "停車格", StallRect.center, 0.2f * L, 0f);
        Label(root, "暫停區", PauseRect.center, 0.2f * L, 0f);
        Label(root, "迴旋\n測試區", TurnRect.center, 0.16f * L, 0f);
        Label(root, "空挖測試區", new Vector2(LaneWidth + 0.22f * W, (ZTurn0 + ZTurn1) * 0.5f), 0.12f * L, -90f);

        // 交通錐
        Cones.Clear();
        float r = 0.25f * U + lineW;
        PlaceCone(root, new Vector2(LaneWidth + r, ZWide1 + Chamfer + r * 1.5f));
        PlaceCone(root, new Vector2(LaneWidth + r, ZTurn1 - r));
        PlaceCone(root, new Vector2(LaneWidth + r, ZTurn0 + r));
        PlaceCone(root, new Vector2(LaneWidth + r, ZWide0 - Chamfer - r * 1.5f));
        PlaceCone(root, new Vector2(LaneWidth + r, ZStallTop));
        PlaceCone(root, new Vector2(-r, ZStallTop));

        if (practicePool) BuildPool(root);

        SetHighlight(Zone.None);
    }

    // 練習球池：四面矮牆＋可挖的球（高度網格＋彩球外觀）
    void BuildPool(Transform root)
    {
        PoolWalls.Clear();
        Rect r = PoolRect;
        float t = 0.15f * U, h = poolWallMeters * U;
        void Wall(string name, Rect w)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(w.center.x, h * 0.5f, w.center.y);
            go.transform.localScale = new Vector3(w.width, h, w.height);
            SetMat(go, poolWallMaterial != null ? poolWallMaterial : markerMaterial);
            PoolWalls.Add(go.GetComponent<Collider>());
        }
        Wall("PoolWall", new Rect(r.xMin - t, r.yMin - t, r.width + 2f * t, t));
        Wall("PoolWall", new Rect(r.xMin - t, r.yMax, r.width + 2f * t, t));
        Wall("PoolWall", new Rect(r.xMin - t, r.yMin, t, r.height));
        Wall("PoolWall", new Rect(r.xMax, r.yMin, t, r.height));

        var fieldGo = new GameObject("PoolBalls", typeof(MeshFilter), typeof(MeshRenderer));
        fieldGo.transform.SetParent(root, false);
        fieldGo.transform.localPosition = new Vector3(r.xMin, 0.01f, r.yMin);
        PoolField = fieldGo.AddComponent<SoilField>();
        PoolField.size = r.size;
        PoolField.cellSize = Mathf.Max(0.15f, 0.08f * U);
        PoolField.diggable = true;
        PoolField.floorHeight = 0f;
        PoolField.look = SoilParticles.Style.Balls;
        PoolField.ballRadius = 0.12f * U;
        fieldGo.GetComponent<MeshRenderer>().sharedMaterial = stallMaterial;
        PoolField.EnsureInit();
        float fill = poolFillMeters * U;
        PoolField.SetHeights((x, z) => fill);
        Label(root, "練習球池", new Vector2(r.center.x, r.yMax + 0.12f * L), 0.1f * L, 0f);
    }

    static void SetMat(GameObject go, Material m)
    {
        var r = go.GetComponent<Renderer>();
        if (r != null && m != null) r.sharedMaterial = m;
    }

    static GameObject Strip(Transform parent, string name, Vector3 localPos, Vector3 scale, float yaw, Material m)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        if (Application.isPlaying) Destroy(go.GetComponent<Collider>()); else DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        go.transform.localScale = scale;
        SetMat(go, m);
        var rend = go.GetComponent<Renderer>();
        rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go;
    }

    static Renderer Quad(Transform parent, string name, Rect r, float y, Material m)
    {
        return Strip(parent, name, new Vector3(r.center.x, y, r.center.y), new Vector3(r.width, 0.004f, r.height), 0f, m).GetComponent<Renderer>();
    }

    static void Line(Transform parent, string name, Vector2 a, Vector2 b, float width, float y, Material m)
    {
        Vector2 d = b - a;
        float len = d.magnitude + width;
        float yaw = Mathf.Atan2(d.x, d.y) * Mathf.Rad2Deg;
        Vector2 c = (a + b) * 0.5f;
        Strip(parent, name, new Vector3(c.x, y, c.y), new Vector3(width, 0.006f, len), yaw, m);
    }

    void DashedRect(Transform parent, string name, Rect r, float width, Material m)
    {
        var pts = new[] { new Vector2(r.xMin, r.yMin), new Vector2(r.xMin, r.yMax), new Vector2(r.xMax, r.yMax), new Vector2(r.xMax, r.yMin) };
        float dash = 1.0f * U, gap = 0.6f * U;
        for (int i = 0; i < 4; i++)
        {
            Vector2 a = pts[i], b = pts[(i + 1) % 4];
            float len = Vector2.Distance(a, b);
            Vector2 dir = (b - a) / len;
            for (float s = 0f; s < len; s += dash + gap)
                Line(parent, name, a + dir * s, a + dir * Mathf.Min(s + dash, len), width, 0.011f, m);
        }
    }

    static Renderer Polygon(Transform parent, string name, Vector2[] poly, float y, Material m)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var mesh = new Mesh { name = name };
        var verts = new Vector3[poly.Length + 1];
        Vector2 c = Vector2.zero;
        foreach (var p in poly) c += p;
        c /= poly.Length;
        verts[0] = new Vector3(c.x, y, c.y);
        for (int i = 0; i < poly.Length; i++) verts[i + 1] = new Vector3(poly[i].x, y, poly[i].y);
        var tris = new List<int>();
        for (int i = 0; i < poly.Length; i++)
        {
            // 由上往下看為順時針（Unity 正面）
            tris.Add(0); tris.Add(1 + (i + 1) % poly.Length); tris.Add(1 + i);
        }
        mesh.vertices = verts;
        mesh.triangles = tris.ToArray();
        mesh.RecalculateNormals();
        if (Vector3.Dot(mesh.normals[0], Vector3.up) < 0)
        {
            tris.Reverse();
            mesh.triangles = tris.ToArray();
            mesh.RecalculateNormals();
        }
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var rend = go.AddComponent<MeshRenderer>();
        rend.sharedMaterial = m;
        rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return rend;
    }

    static void Label(Transform parent, string text, Vector2 pos, float size, float yaw)
    {
        var go = new GameObject("Label_" + text.Replace("\n", ""));
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(pos.x, 0.02f, pos.y);
        go.transform.localRotation = Quaternion.Euler(90f, yaw, 0f);
        var tm = go.AddComponent<TextMesh>();
        tm.text = text;
        tm.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        tm.fontSize = 64;
        tm.characterSize = size / 10f;
        tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center;
        tm.color = new Color(1f, 1f, 1f, 0.85f);
        go.GetComponent<MeshRenderer>().sharedMaterial = tm.font.material;
    }

    void PlaceCone(Transform parent, Vector2 pos)
    {
        float h = coneHeightMeters * U;
        GameObject go;
        if (conePrefab != null)
        {
            go = Instantiate(conePrefab);
            go.name = "Cone";
            go.transform.SetParent(parent, false);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            // 依模型高度縮放到指定高度
            Bounds b = RendererBounds(go);
            float s = b.size.y > 0.001f ? h / b.size.y : 1f;
            go.transform.localScale = Vector3.one * s;
        }
        else
        {
            go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = "Cone";
            go.transform.SetParent(parent, false);
            go.transform.localScale = new Vector3(0.4f * U, h * 0.5f, 0.4f * U);
            go.GetComponent<Renderer>().sharedMaterial = airDigMaterial;
        }
        // 讓交通錐的底部中心落在指定位置
        go.transform.localPosition = Vector3.zero;
        Bounds wb = RendererBounds(go);
        Vector3 target = transform.TransformPoint(new Vector3(pos.x, 0f, pos.y));
        go.transform.position += new Vector3(target.x - wb.center.x, target.y - wb.min.y + 0.01f, target.z - wb.center.z);

        foreach (var c in go.GetComponentsInChildren<Collider>())
        {
            if (Application.isPlaying) Destroy(c); else DestroyImmediate(c);
        }
        wb = RendererBounds(go);
        var box = go.AddComponent<BoxCollider>();
        box.center = go.transform.InverseTransformPoint(wb.center);
        Vector3 ls = go.transform.lossyScale;
        box.size = new Vector3(wb.size.x / ls.x, wb.size.y / ls.y, wb.size.z / ls.z);
        var body = go.AddComponent<Rigidbody>();
        body.mass = 3f;
        go.AddComponent<TrafficCone>();
        Cones.Add(go.GetComponent<TrafficCone>());
    }

    static Bounds RendererBounds(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
        Bounds b = rs[0].bounds;
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    // 在 Scene 視窗中畫出場地輪廓（不需執行就能看到）
    void OnDrawGizmos()
    {
        Gizmos.color = Color.white;
        foreach (var seg in PenaltyLines) Gizmos.DrawLine(ToWorld(seg.a, 0.05f), ToWorld(seg.b, 0.05f));
        Gizmos.color = Color.cyan; DrawRect(TurnRect);
        Gizmos.color = Color.green; DrawRect(PauseRect);
        Gizmos.color = Color.yellow; DrawRect(StallRect);
        Gizmos.color = new Color(1f, 1f, 1f, 0.4f); DrawRect(WorkRect);
    }

    void DrawRect(Rect r)
    {
        Vector3 a = ToWorld(new Vector2(r.xMin, r.yMin), 0.05f), b = ToWorld(new Vector2(r.xMin, r.yMax), 0.05f);
        Vector3 c = ToWorld(new Vector2(r.xMax, r.yMax), 0.05f), d = ToWorld(new Vector2(r.xMax, r.yMin), 0.05f);
        Gizmos.DrawLine(a, b); Gizmos.DrawLine(b, c); Gizmos.DrawLine(c, d); Gizmos.DrawLine(d, a);
    }
}
