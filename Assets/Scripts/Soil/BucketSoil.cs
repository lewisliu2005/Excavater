using System.Collections.Generic;
using UnityEngine;

// 挖斗與土石料：挖斗伸進土裡會把土裝進挖斗，挖斗張開（齒朝下）時把土倒出來
// 要在 ExcavatorController 轉動關節之後才執行
[DefaultExecutionOrder(100)]
public class BucketSoil : MonoBehaviour
{
    public ExcavatorController excavator;
    public List<SoilField> fields = new List<SoilField>();
    [Tooltip("平斗容量佔挖斗外框體積的比例")]
    public float capacityFraction = 0.45f;
    [Tooltip("挖斗從收斗位置張開超過此角度（度）開始倒土")]
    public float pourStartAngle = 32f;
    [Tooltip("張開到此角度（度）時以最快速度倒土")]
    public float pourFullAngle = 50f;
    [Tooltip("倒完一整斗所需時間（秒）")]
    public float pourTime = 0.7f;
    public Material soilMaterial;

    public float Capacity { get; private set; } = 1f;
    public float Load { get; private set; }
    public float Fill => Capacity > 0f ? Load / Capacity : 0f;
    public bool IsPouring { get; private set; }
    public bool InSoil { get; private set; }       // 挖斗底部低於可挖的土面（插在土裡）
    public bool OnSoilSurface { get; private set; } // 挖斗貼著土面（含土裡）
    public Vector3 BucketCenter { get; private set; }

    // 挖到土：(網格, 體積, 位置)
    public event System.Action<SoilField, float, Vector3> Dug;
    // 倒出土：(落在哪個網格（沒有則為 null）, 體積, 落點)
    public event System.Action<SoilField, float, Vector3> Poured;

    Vector3 boxC, boxS, worldSize;
    float curlAngle;           // 挖斗收斗時的關節角度
    bool curlCalibrated;
    bool hasBox;
    Transform visual;

    void Start()
    {
        if (excavator == null) excavator = FindObjectOfType<ExcavatorController>();
        hasBox = excavator != null && excavator.GetBucketLocalBox(out boxC, out boxS);
        if (!hasBox) { enabled = false; return; }
        Vector3 ws = excavator.BucketWorldSize;
        worldSize = ws;
        Capacity = Mathf.Max(0.01f, ws.x * ws.y * ws.z * capacityFraction);
        excavator.GroundHeightAt = GroundAt;

        // 挖斗裡的土（依裝載量縮放）
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "BucketLoad";
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(excavator.BucketTransform, false);
        go.transform.localPosition = boxC;
        if (soilMaterial != null) go.GetComponent<Renderer>().sharedMaterial = soilMaterial;
        visual = go.transform;
        visual.gameObject.SetActive(false);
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
                Dug?.Invoke(f, v, wb.center);
                if (room <= 1e-4f) break;
            }
        }

        // 倒土：挖斗離開土面且張開（卸料）
        float open = OpenAngle;
        IsPouring = false;
        if (Load > 1e-4f && curlCalibrated && open > pourStartAngle && !InSoil)
        {
            float k = Mathf.Clamp01((open - pourStartAngle) / Mathf.Max(1f, pourFullAngle - pourStartAngle));
            float amount = Mathf.Min(Load, Capacity / pourTime * Mathf.Max(0.25f, k) * dt);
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
            if (target != null) target.Deposit(drop, Mathf.Max(0.3f, Mathf.Min(worldSize.x, worldSize.z) * 0.45f), amount);
            Poured?.Invoke(target, amount, drop);
        }
        if (Load < 1e-4f) Load = 0f;

        // 挖斗裡的土
        if (visual != null)
        {
            bool show = Fill > 0.02f;
            if (visual.gameObject.activeSelf != show) visual.gameObject.SetActive(show);
            if (show) visual.localScale = boxS * 0.8f * Mathf.Pow(Mathf.Clamp01(Fill), 1f / 3f);
        }
    }

    // 測驗重新開始時清空挖斗
    public void ClearLoad() { Load = 0f; }
}
