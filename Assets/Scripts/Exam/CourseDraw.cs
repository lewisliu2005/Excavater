using System.Collections.Generic;
using UnityEngine;

// 產生場地外觀用的小工具（地面、線、虛線框、文字、交通錐、方塊）
// 座標都是「場地本地座標」：x 右、z 前（Vector2 的 y 代表 z）
public static class CourseDraw
{
    public static void DestroyAny(Object o)
    {
        if (o == null) return;
        if (Application.isPlaying) Object.Destroy(o); else Object.DestroyImmediate(o);
    }

    public static Transform ResetRoot(Transform parent, string name = "Generated")
    {
        var old = parent.Find(name);
        if (old != null) { old.gameObject.SetActive(false); DestroyAny(old.gameObject); }
        var root = new GameObject(name).transform;
        root.SetParent(parent, false);
        return root;
    }

    // 方塊（可選擇是否保留碰撞體）
    public static GameObject Box(Transform parent, string name, Vector3 localCenter, Vector3 size, Material m, bool collider = false, float yaw = 0f)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        if (!collider) DestroyAny(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localCenter;
        go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        go.transform.localScale = size;
        var r = go.GetComponent<Renderer>();
        if (m != null) r.sharedMaterial = m;
        return go;
    }

    public static Renderer Quad(Transform parent, string name, Rect r, float y, Material m)
    {
        var go = Box(parent, name, new Vector3(r.center.x, y, r.center.y), new Vector3(r.width, 0.004f, r.height), m);
        var rend = go.GetComponent<Renderer>();
        rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return rend;
    }

    public static void Line(Transform parent, string name, Vector2 a, Vector2 b, float width, float y, Material m)
    {
        Vector2 d = b - a;
        float len = d.magnitude + width;
        float yaw = Mathf.Atan2(d.x, d.y) * Mathf.Rad2Deg;
        Vector2 c = (a + b) * 0.5f;
        var go = Box(parent, name, new Vector3(c.x, y, c.y), new Vector3(width, 0.006f, len), m, false, yaw);
        go.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    public static void RectLines(Transform parent, string name, Rect r, float width, Material m, bool skipTop = false)
    {
        Line(parent, name, new Vector2(r.xMin, r.yMin), new Vector2(r.xMin, r.yMax), width, 0.012f, m);
        Line(parent, name, new Vector2(r.xMax, r.yMin), new Vector2(r.xMax, r.yMax), width, 0.012f, m);
        Line(parent, name, new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin), width, 0.012f, m);
        if (!skipTop) Line(parent, name, new Vector2(r.xMin, r.yMax), new Vector2(r.xMax, r.yMax), width, 0.012f, m);
    }

    public static void DashedRect(Transform parent, string name, Rect r, float width, float dash, float gap, Material m)
    {
        var pts = new[] { new Vector2(r.xMin, r.yMin), new Vector2(r.xMin, r.yMax), new Vector2(r.xMax, r.yMax), new Vector2(r.xMax, r.yMin) };
        for (int i = 0; i < 4; i++)
        {
            Vector2 a = pts[i], b = pts[(i + 1) % 4];
            float len = Vector2.Distance(a, b);
            if (len < 1e-4f) continue;
            Vector2 dir = (b - a) / len;
            for (float s = 0f; s < len; s += dash + gap)
                Line(parent, name, a + dir * s, a + dir * Mathf.Min(s + dash, len), width, 0.013f, m);
        }
    }

    // 地面：整片矩形，可挖一個洞（洞內由土石料網格顯示）
    public static void Ground(Transform parent, Rect area, Rect? hole, Material m)
    {
        // 碰撞用的整片地面（看不見）
        var col = Box(parent, "GroundCollider", new Vector3(area.center.x, -0.5f, area.center.y), new Vector3(area.width, 1f, area.height), null, true);
        col.tag = "terrain";
        col.GetComponent<Renderer>().enabled = false;
        if (!hole.HasValue)
        {
            Quad(parent, "Ground", area, -0.002f, m);
            return;
        }
        Rect h = hole.Value;
        var parts = new List<Rect>
        {
            Rect.MinMaxRect(area.xMin, area.yMin, area.xMax, h.yMin),
            Rect.MinMaxRect(area.xMin, h.yMax, area.xMax, area.yMax),
            Rect.MinMaxRect(area.xMin, h.yMin, h.xMin, h.yMax),
            Rect.MinMaxRect(h.xMax, h.yMin, area.xMax, h.yMax),
        };
        foreach (var p in parts) if (p.width > 0.01f && p.height > 0.01f) Quad(parent, "Ground", p, -0.002f, m);
    }

    public static void Label(Transform parent, string text, Vector2 pos, float size, float yaw = 0f, float y = 0.02f)
    {
        var go = new GameObject("Label_" + text.Replace("\n", ""));
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(pos.x, y, pos.y);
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

    // 交通錐（底部中心放在 pos），回傳 TrafficCone
    public static TrafficCone Cone(Transform parent, GameObject prefab, Vector2 pos, float height, Material fallback)
    {
        GameObject go;
        if (prefab != null)
        {
            go = Object.Instantiate(prefab);
            go.name = "Cone";
            go.transform.SetParent(parent, false);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            Bounds b0 = RendererBounds(go);
            go.transform.localScale = Vector3.one * (b0.size.y > 0.001f ? height / b0.size.y : 1f);
        }
        else
        {
            go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = "Cone";
            go.transform.SetParent(parent, false);
            go.transform.localScale = new Vector3(height * 0.55f, height * 0.5f, height * 0.55f);
            if (fallback != null) go.GetComponent<Renderer>().sharedMaterial = fallback;
        }
        go.transform.localPosition = Vector3.zero;
        Bounds wb = RendererBounds(go);
        Vector3 target = parent.TransformPoint(new Vector3(pos.x, 0f, pos.y));
        go.transform.position += new Vector3(target.x - wb.center.x, target.y - wb.min.y + 0.01f, target.z - wb.center.z);
        foreach (var c in go.GetComponentsInChildren<Collider>()) DestroyAny(c);
        wb = RendererBounds(go);
        var box = go.AddComponent<BoxCollider>();
        box.center = go.transform.InverseTransformPoint(wb.center);
        Vector3 ls = go.transform.lossyScale;
        box.size = new Vector3(wb.size.x / ls.x, wb.size.y / ls.y, wb.size.z / ls.z);
        go.AddComponent<Rigidbody>().mass = 3f;
        return go.AddComponent<TrafficCone>();
    }

    public static Bounds RendererBounds(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
        Bounds b = rs[0].bounds;
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    // 建立土石料網格（本地矩形 rect，左下角為原點）
    public static SoilField Soil(Transform parent, string name, Rect rect, float y, float cellSize, bool diggable, float floor, Material m)
    {
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(rect.xMin, y, rect.yMin);
        var f = go.AddComponent<SoilField>();
        f.size = rect.size;
        f.cellSize = cellSize;
        f.diggable = diggable;
        f.floorHeight = floor;
        go.GetComponent<MeshRenderer>().sharedMaterial = m;
        f.EnsureInit();
        return f;
    }
}
