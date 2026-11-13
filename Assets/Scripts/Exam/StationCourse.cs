using System.Collections.Generic;
using UnityEngine;

// 第三、四站場地的共用部分
//   座標：本物件為原點（停車格底邊中點），+Z 為前進方向、+X 為右邊
//   L = 全車長、W = 全車寬、U = 1 公尺等於幾個 Unity 單位
public abstract class StationCourse : MonoBehaviour
{
    [Header("機具尺寸（Unity 單位）")]
    public float vehicleLength = 15.8f;
    public float vehicleWidth = 7.4f;
    [Tooltip("1 公尺等於幾個 Unity 單位（執行時會依挖斗大小與手臂長度自動換算）")]
    public float unitsPerMeter = 2.5f;

    [Header("外觀")]
    public float lineWidthMeters = 0.15f;
    public float coneHeightMeters = 0.7f;
    public Material groundMaterial;
    public Material lineMaterial;
    public Material markerMaterial;
    public Material soilMaterial;
    public Material forbiddenMaterial;
    public Material truckMaterial;
    public Material truckCabMaterial;
    public Material darkMaterial;
    public GameObject conePrefab;

    public List<TrafficCone> Cones { get; } = new List<TrafficCone>();

    protected float L => vehicleLength;
    protected float W => vehicleWidth;
    protected float U => unitsPerMeter;
    protected float LineW => lineWidthMeters * U;

    // 停車格：寬 1.2W、長 1.2L
    public Rect StallRect => new Rect(-0.6f * W, 0f, 1.2f * W, 1.2f * L);
    public abstract Rect WorkRect { get; }
    // 測試區（在這裡面不檢查行駛姿態）
    public abstract Rect TestRect { get; }

    public Vector2 ToLocal(Vector3 world)
    {
        Vector3 p = transform.InverseTransformPoint(world);
        return new Vector2(p.x, p.z);
    }

    public Vector3 ToWorld(Vector2 local, float height = 0f) => transform.TransformPoint(new Vector3(local.x, height, local.y));
    public float GroundY => transform.position.y;
    public float ForwardYaw => transform.eulerAngles.y;
    public Vector3 StallCenterWorld => ToWorld(StallRect.center);

    public static bool AllInside(Rect r, Vector2[] pts)
    {
        foreach (var p in pts) if (!r.Contains(p)) return false;
        return true;
    }

    [ContextMenu("重建場地")]
    public void Build()
    {
        Cones.Clear();
        var root = CourseDraw.ResetRoot(transform);
        BuildContent(root);
    }

    protected abstract void BuildContent(Transform root);

    // 停車格線與兩個交通錐（停車格前緣兩側）
    protected void DrawStall(Transform root)
    {
        Rect s = StallRect;
        CourseDraw.RectLines(root, "Stall", s, LineW, lineMaterial, skipTop: true);
        CourseDraw.Line(root, "StallTop", new Vector2(s.xMin, s.yMax), new Vector2(s.xMax, s.yMax), LineW, 0.011f, markerMaterial);
        float r = 0.3f * U + LineW;
        Cones.Add(CourseDraw.Cone(root, conePrefab, new Vector2(s.xMin - r, s.yMax), coneHeightMeters * U, markerMaterial));
        Cones.Add(CourseDraw.Cone(root, conePrefab, new Vector2(s.xMax + r, s.yMax), coneHeightMeters * U, markerMaterial));
        CourseDraw.Label(root, "停車格", s.center, 0.15f * L);
    }

    protected void DrawWorkArea(Transform root)
    {
        CourseDraw.DashedRect(root, "WorkArea", WorkRect, LineW * 1.5f, 1.0f * U, 0.6f * U, lineMaterial);
    }

    protected virtual void OnDrawGizmos()
    {
        Gizmos.color = Color.yellow; DrawRect(StallRect);
        Gizmos.color = new Color(1f, 1f, 1f, 0.5f); DrawRect(WorkRect);
        Gizmos.color = Color.cyan; DrawRect(TestRect);
    }

    protected void DrawRect(Rect r)
    {
        Vector3 a = ToWorld(new Vector2(r.xMin, r.yMin), 0.05f), b = ToWorld(new Vector2(r.xMin, r.yMax), 0.05f);
        Vector3 c = ToWorld(new Vector2(r.xMax, r.yMax), 0.05f), d = ToWorld(new Vector2(r.xMax, r.yMin), 0.05f);
        Gizmos.DrawLine(a, b); Gizmos.DrawLine(b, c); Gizmos.DrawLine(c, d); Gizmos.DrawLine(d, a);
    }
}
