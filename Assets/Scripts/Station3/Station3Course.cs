using System.Collections.Generic;
using UnityEngine;

// 第三站「裝車作業」場地（依勞動部挖掘機術科第三站場地佈置圖）
//   停車格（1.2W × 1.2L）前方 2L 為 4m × 4m 土石料堆，傾卸卡車停在料堆左側
//   作業範圍：料堆左側 2W、右側 2m、前後各 1.5m
public class Station3Course : StationCourse
{
    [Header("土石料堆")]
    public float pileHeightMeters = 1.5f;

    [Header("卡車（單位：Unity，執行時依手臂可到達高度調整）")]
    [Tooltip("料斗側板頂部高度")]
    public float bedWallTop = 5f;
    [Tooltip("駕駛室護頂高度（卸料不可高於此高度）")]
    public float guardTop = 7f;
    public float bedWallHeightMeters = 0.6f;

    public SoilField PileField { get; private set; }
    public SoilField BedField { get; private set; }
    public List<Collider> TruckColliders { get; } = new List<Collider>();

    // ===== 尺寸 =====
    public Rect PileRect => new Rect(-2f * U, 3.2f * L, 4f * U, 4f * U);
    public Rect BedRect
    {
        get
        {
            // 料斗右緣距機具中心線：半車寬 + 迴旋半徑餘裕 3m
            Vector2 c = new Vector2(-(0.5f * W + 3f * U + 1.25f * U), PileRect.yMin - 0.75f * U);
            return new Rect(c.x - 1.25f * U, c.y - 2f * U, 2.5f * U, 4f * U);
        }
    }
    public Rect CabRect => new Rect(BedRect.xMin, BedRect.yMin - 1.9f * U, BedRect.width, 1.9f * U);
    public override Rect WorkRect
    {
        get
        {
            float x0 = PileRect.xMin - 2f * W, x1 = PileRect.xMax + 2f * U;
            float z0 = -1.5f * U, z1 = PileRect.yMax + 1.5f * U;
            return Rect.MinMaxRect(x0, z0, x1, z1);
        }
    }
    public override Rect TestRect => Rect.MinMaxRect(WorkRect.xMin, Mathf.Min(CabRect.yMin, PileRect.yMin - 1.0f * L), WorkRect.xMax, WorkRect.yMax);
    float WallThickness => 0.12f * U;
    public Rect BedInnerRect => new Rect(BedRect.xMin + WallThickness, BedRect.yMin + WallThickness, BedRect.width - 2f * WallThickness, BedRect.height - 2f * WallThickness);
    public float BedFloor => bedWallTop - bedWallHeightMeters * U;
    public float WallTopWorldY => GroundY + bedWallTop;
    public float GuardTopWorldY => GroundY + guardTop;

    // 料斗分成前、中、後三段（檢查是否均勻）
    public Rect BedThird(int i)
    {
        Rect r = BedInnerRect;
        float h = r.height / 3f;
        return new Rect(r.xMin, r.yMin + h * i, r.width, h);
    }

    // 執行時依挖斗大小與手臂可到達高度設定比例與卡車高度
    public void Configure(float unitsPerMeter, float wallTop, float guard)
    {
        this.unitsPerMeter = unitsPerMeter;
        bedWallTop = wallTop;
        guardTop = guard;
    }

    protected override void BuildContent(Transform root)
    {
        TruckColliders.Clear();
        CourseDraw.Ground(root, Grow(WorkRect, 1.5f * W), null, groundMaterial);
        DrawWorkArea(root);
        DrawStall(root);

        // 土石料堆
        Rect pile = PileRect;
        CourseDraw.RectLines(root, "PileLine", pile, LineW, markerMaterial);
        Rect field = Grow(pile, 1.5f * U);
        PileField = CourseDraw.Soil(root, "Pile", field, 0f, Mathf.Max(0.12f, 0.08f * U), true, 0f, soilMaterial);
        float hMax = pileHeightMeters * U, slope = 1.0f * U;
        PileField.SetHeights((x, z) =>
        {
            float wx = field.xMin + x, wz = field.yMin + z;
            float d = Mathf.Min(Mathf.Min(wx - pile.xMin, pile.xMax - wx), Mathf.Min(wz - pile.yMin, pile.yMax - wz));
            return hMax * Mathf.Clamp01((d + 0.3f * U) / slope);
        });
        CourseDraw.Label(root, "土石料堆", new Vector2(pile.center.x, pile.yMin - 0.6f * U), 0.08f * L);

        BuildTruck(root);
    }

    static Rect Grow(Rect r, float m) => new Rect(r.xMin - m, r.yMin - m, r.width + 2f * m, r.height + 2f * m);

    void BuildTruck(Transform root)
    {
        var truck = new GameObject("Truck").transform;
        truck.SetParent(root, false);
        Rect bed = BedRect, cab = CabRect;
        float t = WallThickness;
        float floor = BedFloor;
        float wheelR = Mathf.Min(0.5f * U, floor * 0.45f);
        float chassisBottom = wheelR * 0.8f;

        // 底盤
        Part(truck, "Chassis", new Rect(bed.xMin + 0.15f * bed.width, cab.yMin, bed.width * 0.7f, bed.yMax - cab.yMin), chassisBottom, floor - t, darkMaterial);
        // 料斗底板與四面側板
        Part(truck, "BedFloor", bed, floor - t, floor, truckMaterial);
        Part(truck, "WallLeft", new Rect(bed.xMin, bed.yMin, t, bed.height), floor, bedWallTop, truckMaterial);
        Part(truck, "WallRight", new Rect(bed.xMax - t, bed.yMin, t, bed.height), floor, bedWallTop, truckMaterial);
        Part(truck, "WallFront", new Rect(bed.xMin, bed.yMin, bed.width, t), floor, bedWallTop, truckMaterial);
        Part(truck, "WallBack", new Rect(bed.xMin, bed.yMax - t, bed.width, t), floor, bedWallTop, truckMaterial);
        // 駕駛室與護頂
        float cabTop = Mathf.Max(floor + 0.3f * U, guardTop - 0.25f * U);
        Part(truck, "Cab", new Rect(cab.xMin + 0.05f * cab.width, cab.yMin, cab.width * 0.9f, cab.height - 0.15f * U), chassisBottom, cabTop, truckCabMaterial);
        Part(truck, "Guard", new Rect(bed.xMin, cab.yMin + 0.4f * cab.height, bed.width, cab.yMax - (cab.yMin + 0.4f * cab.height)), guardTop - 0.1f * U, guardTop, truckMaterial);
        // 擋風玻璃
        var glass = CourseDraw.Box(truck, "Windshield", new Vector3(cab.center.x, (chassisBottom + cabTop) * 0.6f, cab.yMin - 0.01f), new Vector3(cab.width * 0.75f, (cabTop - chassisBottom) * 0.35f, 0.02f), darkMaterial);
        glass.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        // 車輪（外觀）
        float[] wz = { cab.yMin + cab.height * 0.5f, bed.yMin + bed.height * 0.55f, bed.yMin + bed.height * 0.85f };
        foreach (float z in wz)
            foreach (float x in new[] { bed.xMin + 0.05f * U, bed.xMax - 0.05f * U })
            {
                var w = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                w.name = "Wheel";
                CourseDraw.DestroyAny(w.GetComponent<Collider>());
                w.transform.SetParent(truck, false);
                w.transform.localPosition = new Vector3(x, wheelR, z);
                w.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                w.transform.localScale = new Vector3(wheelR * 2f, 0.25f * U, wheelR * 2f);
                if (darkMaterial != null) w.GetComponent<Renderer>().sharedMaterial = darkMaterial;
            }

        // 料斗內的土石料
        BedField = CourseDraw.Soil(truck, "BedSoil", BedInnerRect, floor + 0.01f, Mathf.Max(0.12f, 0.08f * U), false, 0f, soilMaterial);
        BedField.hideWhenEmpty = true;
        BedField.SetHeights((x, z) => 0f);

        CourseDraw.Label(root, "傾卸卡車", new Vector2(cab.center.x, cab.yMin - 0.8f * U), 0.06f * L);
    }

    void Part(Transform parent, string name, Rect r, float y0, float y1, Material m)
    {
        var go = CourseDraw.Box(parent, name, new Vector3(r.center.x, (y0 + y1) * 0.5f, r.center.y), new Vector3(r.width, Mathf.Max(0.02f, y1 - y0), r.height), m, true);
        go.AddComponent<TruckPart>();
        TruckColliders.Add(go.GetComponent<Collider>());
    }

    protected override void OnDrawGizmos()
    {
        base.OnDrawGizmos();
        Gizmos.color = new Color(0.8f, 0.5f, 0.2f); DrawRect(PileRect);
        Gizmos.color = Color.red; DrawRect(BedRect); DrawRect(CabRect);
    }
}
