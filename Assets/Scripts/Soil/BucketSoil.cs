using System.Collections.Generic;
using UnityEngine;

// 挖斗與土石料：挖斗伸進土裡會把土裝進挖斗，挖斗張開時把土倒出來
//   挖起時噴出小土塊、挖斗裡看得到土塊（或球池的彩球）、倒出時一顆顆掉下，落地後融入土面（SoilParticles）
// 要在 ExcavatorController 轉動關節之後才執行
[DefaultExecutionOrder(100)]
public class BucketSoil : MonoBehaviour
{
    public ExcavatorController excavator;
    public List<SoilField> fields = new List<SoilField>();
    [Tooltip("平斗容量佔挖斗外框體積的比例")]
    public float capacityFraction = 0.45f;
    [Tooltip("挖斗齒尖與「垂直向下」的夾角（往機身那側為正）小於此角度時開始掉土")]
    public float pourStartTilt = 40f;
    [Tooltip("齒尖轉到垂直向下再往外此角度（負值）時，挖斗完全倒空")]
    public float pourEmptyTilt = -15f;
    [Tooltip("倒完一整斗所需時間（秒）")]
    public float pourTime = 0.7f;
    public Material soilMaterial;
    [Tooltip("挖斗裡最多顯示幾顆土塊／彩球")]
    public int maxVisibleInBucket = 45;

    public float Capacity { get; private set; } = 1f;
    public float Load { get; private set; }
    public float Fill => Capacity > 0f ? Load / Capacity : 0f;
    public bool IsPouring { get; private set; }
    public bool InSoil { get; private set; }       // 挖斗底部低於可挖的土面（插在土裡）
    public bool OnSoilSurface { get; private set; } // 挖斗貼著土面（含土裡）
    public Vector3 BucketCenter { get; private set; }
    // 挖斗正下方有土石料網格（土堆、球池、溝）
    public bool OverSoil { get; private set; }

    // 挖到土：(網格, 體積, 位置)
    public event System.Action<SoilField, float, Vector3> Dug;
    // 倒出土：(落在哪個網格（沒有則為 null）, 體積, 落點)
    public event System.Action<SoilField, float, Vector3> Poured;

    Vector3 boxC, boxS;
    float curlAngle;           // 挖斗收斗時的關節角度
    bool curlCalibrated;
    bool hasBox;
    SoilParticles.Style loadStyle = SoilParticles.Style.Soil;
    float ballRadius = 0.3f, clodRadius = 0.22f;
    float pourCarry, digCarry;
    Vector3[] contentPoints;          // 挖斗內土塊的位置（挖斗座標系，由下往上排序）
    Quaternion[] contentRots;
    readonly List<Matrix4x4>[] contentBatches = new List<Matrix4x4>[4];

    void Start()
    {
        if (excavator == null) excavator = FindObjectOfType<ExcavatorController>();
        hasBox = excavator != null && excavator.GetBucketLocalBox(out boxC, out boxS);
        if (!hasBox) { enabled = false; return; }
        Vector3 ws = excavator.BucketWorldSize;
        Capacity = excavator.modelUnitsPerMeter > 0f
            ? excavator.bucketCapacityM3 * Mathf.Pow(excavator.modelUnitsPerMeter, 3f)   // 真實比例模型：直接用挖斗容量
            : Mathf.Max(0.01f, ws.x * ws.y * ws.z * capacityFraction);                    // 否則依挖斗外框推算
        excavator.GroundHeightAt = GroundAt;
        float u = excavator.modelUnitsPerMeter > 0f ? excavator.modelUnitsPerMeter : 2.5f;
        clodRadius = 0.09f * u;
        for (int i = 0; i < contentBatches.Length; i++) contentBatches[i] = new List<Matrix4x4>();
        SoilParticles.EnsureInstance();
        BuildContentPoints(excavator.BucketTransform.InverseTransformDirection(Vector3.up));
    }

    // 挖斗內土塊的排列：在挖斗外框內隨機取點，依「朝上」方向由低到高排序（裝得越多，堆得越高）
    void BuildContentPoints(Vector3 upLocal)
    {
        upLocal = upLocal.normalized;
        var rng = new System.Random(7);
        var pts = new List<Vector3>();
        Vector3 absUp = new Vector3(Mathf.Abs(upLocal.x), Mathf.Abs(upLocal.y), Mathf.Abs(upLocal.z));
        float ext = Vector3.Dot(boxS * 0.5f, absUp);
        for (int tries = 0; tries < 2000 && pts.Count < maxVisibleInBucket; tries++)
        {
            Vector3 r = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f);
            Vector3 p = boxC + Vector3.Scale(r, boxS * 0.7f);
            float h = Vector3.Dot(p - boxC, upLocal);
            if (h > ext * 0.25f) continue; // 不超出斗口
            pts.Add(p);
        }
        pts.Sort((a, b) => Vector3.Dot(a - boxC, upLocal).CompareTo(Vector3.Dot(b - boxC, upLocal)));
        contentPoints = pts.ToArray();
        contentRots = new Quaternion[contentPoints.Length];
        for (int i = 0; i < contentRots.Length; i++) contentRots[i] = Quaternion.Euler(rng.Next(360), rng.Next(360), rng.Next(360));
    }

    void OnDestroy()
    {
        if (excavator != null && excavator.GroundHeightAt == (System.Func<Vector3, float>)GroundAt) excavator.GroundHeightAt = null;
    }

    // 在挖斗完全收起（行駛姿態）時呼叫：記錄收斗角度
    public void CalibrateOpening()
    {
        if (excavator == null) return;
        curlAngle = excavator.GetJointAngle(ExcavatorController.Part.Bucket);
        curlCalibrated = true;
        // 收斗時朝上的方向就是斗口方向，用來排列挖斗內的土塊
        BuildContentPoints(excavator.BucketTransform.InverseTransformDirection(Vector3.up));
    }

    // 挖斗齒尖方向與垂直向下的夾角（度）：往機身那側為正，往外（卸料）為負，範圍 -180～180
    public float TeethTilt { get; private set; } = 180f;
    float ComputeTeethTilt()
    {
        Vector3 pin = excavator.BucketPin, t = excavator.BucketTeeth - pin;
        Vector3 back = excavator.transform.position - pin; back.y = 0f;
        if (back.sqrMagnitude < 1e-6f) back = -excavator.transform.forward;
        back.Normalize();
        return Mathf.Atan2(Vector3.Dot(t, back), -t.y) * Mathf.Rad2Deg;
    }

    // 挖斗從收斗位置張開的角度（度）
    public float OpenAngle => curlCalibrated ? Mathf.Abs(excavator.GetJointAngle(ExcavatorController.Part.Bucket) - curlAngle) : 0f;

    // 給挖土機判斷「不可穿過的高度」：沒裝滿時可以挖進土裡
    float GroundAt(Vector3 p)
    {
        bool canDig = Load < Capacity * 0.98f;
        float best = float.NegativeInfinity;
        bool any = false;
        foreach (var f in fields)
        {
            if (f == null || !f.Contains(p)) continue;
            best = Mathf.Max(best, f.HardSurfaceAt(p, canDig));
            any = true;
        }
        return any ? best : excavator.GroundY;
    }

    // 挖斗外框在 (x, z) 這條垂直線上的最低點（世界 Y）
    public float? BottomAt(float x, float z)
    {
        Transform bt = excavator.BucketTransform;
        Vector3 o = bt.InverseTransformPoint(new Vector3(x, 0f, z));
        Vector3 d = bt.InverseTransformVector(Vector3.up);
        float tmin = float.NegativeInfinity, tmax = float.PositiveInfinity;
        for (int k = 0; k < 3; k++)
        {
            float lo = boxC[k] - boxS[k] * 0.5f, hi = boxC[k] + boxS[k] * 0.5f;
            if (Mathf.Abs(d[k]) < 1e-6f)
            {
                if (o[k] < lo || o[k] > hi) return null;
                continue;
            }
            float t1 = (lo - o[k]) / d[k], t2 = (hi - o[k]) / d[k];
            if (t1 > t2) { float t = t1; t1 = t2; t2 = t; }
            tmin = Mathf.Max(tmin, t1); tmax = Mathf.Min(tmax, t2);
            if (tmin > tmax) return null;
        }
        return tmin;
    }

    public Bounds BucketWorldBounds()
    {
        Transform bt = excavator.BucketTransform;
        Bounds b = new Bounds(bt.TransformPoint(boxC), Vector3.zero);
        for (int k = 0; k < 8; k++)
            b.Encapsulate(bt.TransformPoint(boxC + Vector3.Scale(boxS * 0.5f, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1))));
        return b;
    }

    // 挖斗下方的土面高度（沒有土石料網格則為地面）
    public float SurfaceUnder(Vector3 p)
    {
        float best = float.NegativeInfinity;
        bool any = false;
        foreach (var f in fields)
            if (f != null && f.Contains(p)) { best = Mathf.Max(best, f.SurfaceAt(p)); any = true; }
        return any ? best : excavator.GroundY;
    }

    // 只算可挖的土石料（卡車料斗裡的土不算「插在土裡」，才能順利卸料）
    float DiggableSurfaceUnder(Vector3 p)
    {
        float best = float.NegativeInfinity;
        foreach (var f in fields)
            if (f != null && f.diggable && f.Contains(p)) best = Mathf.Max(best, f.SurfaceAt(p));
        return best;
    }

    void FixedUpdate()
    {
        if (!hasBox) return;
        float dt = Time.fixedDeltaTime;
        Bounds wb = BucketWorldBounds();
        BucketCenter = wb.center;
        float surface = SurfaceUnder(wb.center);
        InSoil = wb.min.y < DiggableSurfaceUnder(wb.center) - 0.02f;
        OverSoil = false;
        foreach (var f in fields) if (f != null && f.Contains(wb.center)) OverSoil = true;
        OnSoilSurface = wb.min.y < surface + 0.15f;

        // 挖掘
        float room = Capacity - Load;
        if (room > 1e-4f)
        {
            foreach (var f in fields)
            {
                if (f == null || !f.diggable) continue;
                float v = f.Carve(BottomAt, wb, room);
                if (v <= 0f) continue;
                Load += v; room -= v;
                loadStyle = f.look;
                if (f.look == SoilParticles.Style.Balls) ballRadius = f.ballRadius;
                EmitDigClods(v, wb, f);
                Dug?.Invoke(f, v, wb.center);
                if (room <= 1e-4f) break;
            }
        }

        // 挖斗已滿又壓進土裡：被推開的土從挖斗上方溢出、掉回土面
        if (Load >= Capacity - 1e-4f)
        {
            foreach (var f in fields)
            {
                if (f == null || !f.diggable) continue;
                float pushed = f.Carve(BottomAt, wb, Capacity * 0.08f);
                if (pushed > 0f) EmitOverflow(pushed, wb, f.look);
            }
        }

        // 倒土：依挖斗在世界中的實際傾角決定還裝得住多少，多出來的就掉出去
        //   齒尖朝機身水平（斗口朝上）→ 全部裝得住；齒尖離垂直向下剩 pourStartTilt 度 → 開始掉；
        //   轉過垂直向下 |pourEmptyTilt| 度 → 全部倒空
        TeethTilt = ComputeTeethTilt();
        // 斗口朝向與正上方的夾角：往機身（卸料方向）為正。齒尖離垂直剩 pourStartTilt 度時，斗口傾斜 90-pourStartTilt 度
        float mouth = Mathf.DeltaAngle(0f, 90f - TeethTilt);
        float keep = mouth >= 0f
            ? Mathf.InverseLerp(90f - pourEmptyTilt, 90f - pourStartTilt, mouth)   // 卸料方向：照規定 40 度開始掉
            : Mathf.InverseLerp(130f, 80f, -mouth);                                 // 收斗過頭（斗口朝前）：較寬鬆
        float hold = Mathf.SmoothStep(0f, 1f, keep) * Capacity;
        IsPouring = false;
        if (Load > hold + 1e-4f && !InSoil)
        {
            float amount = Mathf.Min(Load - hold, Capacity / pourTime * dt);
            Load -= amount;
            IsPouring = true;
            Vector3 drop = new Vector3(wb.center.x, 0f, wb.center.z);
            SoilField target = null;
            float top = float.NegativeInfinity;
            foreach (var f in fields)
            {
                if (f == null || !f.Contains(drop)) continue;
                float s = f.SurfaceAt(drop);
                if (s > top) { top = s; target = f; }
            }
            // 土石料變成粒子掉下去，落地後才融入土面
            EmitPour(amount, wb, Load <= 1e-4f);
            Poured?.Invoke(target, amount, drop);
        }
        if (Load < 1e-4f) Load = 0f;
    }

    float ParticleRadius => loadStyle == SoilParticles.Style.Balls ? ballRadius : clodRadius;
    float ParticleVolume { get { float r = ParticleRadius; return 4.18879f * r * r * r * 1.6f; } }

    void EmitPour(float amount, Bounds wb, bool last)
    {
        var sp = SoilParticles.Instance;
        if (sp == null) return;
        pourCarry += amount;
        float vp = ParticleVolume;
        int n = 0;
        while ((pourCarry >= vp || (last && pourCarry > 1e-4f)) && n < 8)
        {
            float vol = Mathf.Min(vp, pourCarry);
            pourCarry -= vol;
            Vector3 pos = new Vector3(wb.center.x + Random.Range(-0.3f, 0.3f) * wb.size.x, wb.min.y + Random.Range(0.15f, 0.45f) * wb.size.y, wb.center.z + Random.Range(-0.3f, 0.3f) * wb.size.z);
            Vector3 vel = new Vector3(Random.Range(-0.6f, 0.6f), Random.Range(-1f, 0.3f), Random.Range(-0.6f, 0.6f));
            sp.Emit(pos, vel, ParticleRadius * Random.Range(0.85f, 1.15f), vol, loadStyle);
            n++;
        }
    }

    float overflowCarry;
    void EmitOverflow(float volume, Bounds wb, SoilParticles.Style style)
    {
        var sp = SoilParticles.Instance;
        if (sp == null) return;
        overflowCarry += volume;
        float vp = ParticleVolume;
        int n = 0;
        while (overflowCarry > 1e-4f && n < 6)
        {
            float vol = Mathf.Min(vp, overflowCarry);
            overflowCarry -= vol;
            Vector3 pos = new Vector3(wb.center.x + Random.Range(-0.4f, 0.4f) * wb.size.x, wb.max.y, wb.center.z + Random.Range(-0.4f, 0.4f) * wb.size.z);
            Vector3 vel = new Vector3(Random.Range(-1.5f, 1.5f), Random.Range(0.5f, 2f), Random.Range(-1.5f, 1.5f));
            sp.Emit(pos, vel, ParticleRadius * Random.Range(0.8f, 1.1f), vol, style);
            n++;
        }
    }

    // 挖掘時從切口噴出一些小土塊（只是外觀，不帶體積）
    void EmitDigClods(float dugVolume, Bounds wb, SoilField f)
    {
        var sp = SoilParticles.Instance;
        if (sp == null) return;
        digCarry += dugVolume;
        float every = Capacity * 0.02f;
        int n = 0;
        if (f.look == SoilParticles.Style.Soil && digCarry > every) SoilDust.Puff(wb.center - Vector3.up * wb.extents.y * 0.6f, 3, false);
        while (digCarry >= every && n < 3)
        {
            digCarry -= every;
            Vector3 pos = new Vector3(wb.center.x + Random.Range(-0.45f, 0.45f) * wb.size.x, 0f, wb.center.z + Random.Range(-0.45f, 0.45f) * wb.size.z);
            pos.y = f.SurfaceAt(pos) + ParticleRadius;
            Vector3 vel = new Vector3(Random.Range(-1.2f, 1.2f), Random.Range(1.5f, 3.5f), Random.Range(-1.2f, 1.2f));
            sp.Emit(pos, vel, ParticleRadius * Random.Range(0.6f, 1f), 0f, f.look);
            n++;
        }
    }

    // 挖斗裡的土塊／彩球（依裝載量顯示，由低往高堆）
    void Update()
    {
        if (!hasBox || contentPoints == null || contentPoints.Length == 0 || Fill < 0.02f) return;
        var sp = SoilParticles.Instance;
        if (sp == null) return;
        Transform bt = excavator.BucketTransform;
        int count = Mathf.Clamp(Mathf.RoundToInt(Fill * contentPoints.Length), 1, contentPoints.Length);
        foreach (var b in contentBatches) b.Clear();
        bool balls = loadStyle == SoilParticles.Style.Balls;
        float r = ParticleRadius * (balls ? 1f : 1.6f);
        int colors = sp.ColorCount(loadStyle);
        for (int i = 0; i < count; i++)
        {
            Vector3 sc = balls ? Vector3.one * r * 2f : new Vector3(2.2f, 1.4f, 2f) * r;
            contentBatches[i % colors].Add(Matrix4x4.TRS(bt.TransformPoint(contentPoints[i]), bt.rotation * contentRots[i], sc));
        }
        for (int c = 0; c < colors; c++)
            if (contentBatches[c].Count > 0) SoilParticles.DrawBatch(sp.SphereMesh, sp.MaterialFor(loadStyle, c), contentBatches[c]);
    }

    // 測驗重新開始時清空挖斗
    public void ClearLoad() { Load = 0f; }
}
