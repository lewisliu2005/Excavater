using System.Collections.Generic;
using UnityEngine;

// 第四站「挖溝回填整平作業」場地（依勞動部挖掘機術科第四站場地佈置圖）
//   停車格（1.2W × 1.2L）前方 2L 開始為作業區：禁止作業區 → 挖溝區域（長 5m）→ 禁止作業區（2m）
//   挖溝區域右側為土石方料暫放區域，左側為禁止作業區；作業範圍左 0.5W、右 1.5W、後 2m
public class Station4Course : StationCourse
{
    [Header("挖溝（執行時依挖斗與手臂自動設定）")]
    [Tooltip("溝渠中心線的 X（與停車格中心的距離，依挖斗位置決定）")]
    public float trenchCenterX = 0f;
    [Tooltip("挖斗寬（溝寬標準）")]
    public float bucketWidth = 5f;
    [Tooltip("溝深標準（連接銷至挖斗平降底部）")]
    public float depthTarget = 2.5f;
    [Tooltip("溝寬、溝深與平整度的容許誤差（Unity 單位）")]
    public float tolerance = 0.28f;

    public SoilField Field { get; private set; }

    public float ZStrip => 3.2f * L;
    public float ZTrench0 => ZStrip + 1.1f * U;
    public float ZTrench1 => ZTrench0 + 5f * U;
    float ZTop => ZTrench1 + 2f * U;
    public float TrenchLength => 5f * U;

    public override Rect WorkRect => Rect.MinMaxRect(-1.1f * W, -2f * U, 2.1f * W, ZTop);
    public override Rect TestRect => Rect.MinMaxRect(WorkRect.xMin, ZStrip - 1.0f * L, WorkRect.xMax, WorkRect.yMax);
    // 土石料網格：比禁止作業區再往停車格方向多 0.4L，挖溝前端時挖斗後半部也在網格內
    public Rect FieldRect => Rect.MinMaxRect(WorkRect.xMin, ZStrip - 0.4f * L, WorkRect.xMax, ZTop);
    // 標準溝渠（挖斗寬 × 5m）
    public Rect TrenchRect => new Rect(trenchCenterX - bucketWidth * 0.5f, ZTrench0, bucketWidth, TrenchLength);
    // 挖溝區域（溝寬可多 tolerance）
    public Rect TrenchZoneRect => new Rect(TrenchRect.xMin, ZTrench0, bucketWidth + tolerance, TrenchLength);
    public Rect SpoilRect => Rect.MinMaxRect(TrenchZoneRect.xMax + 0.5f * U, ZTrench0, WorkRect.xMax - 0.3f * U, ZTrench1);
    public List<Rect> ForbiddenRects => new List<Rect>
    {
        Rect.MinMaxRect(WorkRect.xMin, ZStrip, WorkRect.xMax, ZTrench0),           // 溝前
        Rect.MinMaxRect(WorkRect.xMin, ZTrench1, WorkRect.xMax, ZTop),             // 溝後 2m
        Rect.MinMaxRect(WorkRect.xMin, ZTrench0, TrenchRect.xMin, ZTrench1),       // 溝左側
    };

    // 可以挖到地面以下的範圍（場地本地座標）
    public Rect DigLimitRect => Rect.MinMaxRect(TrenchZoneRect.xMin - 0.3f * U, ZTrench0 - 0.5f * U, TrenchZoneRect.xMax + 0.3f * U, ZTrench1 + 0.5f * U);

    static Material depthMat;
    static Material DepthMarkerMaterial()
    {
        if (depthMat != null) return depthMat;
        // 手機版：URP/Unlit 沒有其他材質使用，建置時會被刪掉，所以用 Resources 裡的材質
        var res = Resources.Load<Material>("YiBi/DepthTarget");
        if (res != null) { depthMat = new Material(res) { name = "DepthTarget" }; return depthMat; }
        var sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
        depthMat = new Material(sh) { name = "DepthTarget" };
        Color c = new Color(0.1f, 1f, 0.3f, 0.55f);
        depthMat.SetColor("_BaseColor", c);
        depthMat.color = c;
        depthMat.SetFloat("_Surface", 1f);
        depthMat.SetFloat("_Blend", 0f);
        depthMat.SetOverrideTag("RenderType", "Transparent");
        depthMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        depthMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        depthMat.SetInt("_ZWrite", 0);
        depthMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        depthMat.renderQueue = 3000;
        return depthMat;
    }

    public float CellSize => Mathf.Clamp(tolerance * 0.5f, 0.08f, 0.2f);

    public void Configure(float unitsPerMeter, float bucketWidth, float trenchCenterX, float depthTarget, float tolerance)
    {
        this.unitsPerMeter = unitsPerMeter;
        this.bucketWidth = bucketWidth;
        this.trenchCenterX = trenchCenterX;
        this.depthTarget = depthTarget;
        this.tolerance = tolerance;
    }

    // 場地本地座標 → 土石料網格的本地座標
    public Vector2 ToFieldLocal(Vector2 courseLocal) => courseLocal - FieldRect.min;
    public Rect ToFieldLocal(Rect r) => new Rect(r.xMin - FieldRect.xMin, r.yMin - FieldRect.yMin, r.width, r.height);

    // 某點的土面高度（相對地面，負值為挖下去的深度）
    public float HeightAt(Vector2 courseLocal)
    {
        Field.LocalToCell(ToFieldLocal(courseLocal), out int i, out int j);
        return Field.GetCell(i, j);
    }

    public bool InForbidden(Vector2 p)
    {
        foreach (var r in ForbiddenRects) if (r.Contains(p)) return true;
        return false;
    }

    protected override void BuildContent(Transform root)
    {
        Rect field = FieldRect;
        CourseDraw.Ground(root, Grow(WorkRect, 1.5f * W), field, groundMaterial);
        DrawWorkArea(root);
        DrawStall(root);

        Field = CourseDraw.Soil(root, "TrenchField", field, 0f, CellSize, true, -depthTarget * 2.5f, soilMaterial);
        Field.SetHeights((x, z) => 0f);
        // 地底隔離牆：只有溝渠（左右各留 0.3m、前後各留 0.5m）可以挖到地面以下，
        //   挖斗不能在地底橫移穿到暫放區或禁止作業區
        Rect digRect = DigLimitRect;
        float deepest = -depthTarget * 2.5f;
        Field.floorAt = local => digRect.Contains(local + FieldRect.min) ? deepest : 0f;

        // 目標深度標示：溝底挖到合格深度時，會露出這片綠色半透明的板子
        var marker = CourseDraw.Box(root, "DepthTarget", new Vector3(TrenchZoneRect.center.x, -(depthTarget - tolerance), TrenchZoneRect.center.y),
                                    new Vector3(TrenchZoneRect.width, 0.02f, TrenchZoneRect.height), DepthMarkerMaterial());
        marker.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        CourseDraw.Label(root, $"目標深度 {Mathf.RoundToInt(depthTarget / Mathf.Max(0.01f, unitsPerMeter) * 100f)} 公分\n挖到看見綠色底板即合格", new Vector2(TrenchRect.xMin - 2.2f * U, ZTrench0 + 2.5f * U), 0.03f * L, 0f, 0.03f);

        // 禁止作業區（打叉）
        foreach (var r in ForbiddenRects) DrawCrosses(root, r);
        // 挖溝區域（細虛線）、土石方料暫放區域（虛線）
        CourseDraw.DashedRect(root, "TrenchZone", TrenchZoneRect, LineW * 0.8f, 0.25f * U, 0.2f * U, markerMaterial);
        CourseDraw.DashedRect(root, "SpoilArea", SpoilRect, LineW, 0.8f * U, 0.5f * U, lineMaterial);
        CourseDraw.Label(root, "挖溝區域", new Vector2(trenchCenterX, ZTrench0 + TrenchLength * 0.5f), 0.06f * L, -90f, 0.03f);
        CourseDraw.Label(root, "土石方料\n暫放區域", SpoilRect.center, 0.07f * L, 0f, 0.03f);

        // 量測點 1m～4m（標在溝的左側）
        for (int k = 1; k <= 4; k++)
        {
            float z = ZTrench0 + k * U;
            CourseDraw.Line(root, "Measure" + k, new Vector2(TrenchRect.xMin - 0.8f * U, z), new Vector2(TrenchRect.xMin - 0.2f * U, z), LineW, 0.03f, markerMaterial);
            CourseDraw.Label(root, k + "m", new Vector2(TrenchRect.xMin - 1.3f * U, z), 0.035f * L, 0f, 0.03f);
        }
        // 交通錐：溝的起點與終點（左側）
        float h = coneHeightMeters * U;
        Cones.Add(CourseDraw.Cone(root, conePrefab, new Vector2(TrenchRect.xMin - 0.6f * U, ZTrench0), h, markerMaterial));
        Cones.Add(CourseDraw.Cone(root, conePrefab, new Vector2(TrenchRect.xMin - 0.6f * U, ZTrench1), h, markerMaterial));
    }

    void DrawCrosses(Transform root, Rect r)
    {
        float step = Mathf.Max(1.2f * U, r.height);
        step = Mathf.Min(step, 2.5f * U);
        for (float x = r.xMin; x + step * 0.5f <= r.xMax; x += step)
            for (float z = r.yMin; z + step * 0.5f <= r.yMax + 0.01f; z += step)
            {
                float s = Mathf.Min(step, r.height) * 0.35f;
                Vector2 c = new Vector2(x + step * 0.5f, Mathf.Min(z + step * 0.5f, r.center.y));
                if (r.height < step) c.y = r.center.y;
                CourseDraw.Line(root, "Forbidden", c + new Vector2(-s, -s), c + new Vector2(s, s), LineW * 0.7f, 0.03f, forbiddenMaterial);
                CourseDraw.Line(root, "Forbidden", c + new Vector2(-s, s), c + new Vector2(s, -s), LineW * 0.7f, 0.03f, forbiddenMaterial);
                if (r.height < step) break;
            }
    }

    static Rect Grow(Rect r, float m) => new Rect(r.xMin - m, r.yMin - m, r.width + 2f * m, r.height + 2f * m);

    protected override void OnDrawGizmos()
    {
        base.OnDrawGizmos();
        Gizmos.color = new Color(0.8f, 0.5f, 0.2f); DrawRect(TrenchRect);
        Gizmos.color = Color.green; DrawRect(SpoilRect);
        Gizmos.color = Color.red; foreach (var r in ForbiddenRects) DrawRect(r);
    }
}
