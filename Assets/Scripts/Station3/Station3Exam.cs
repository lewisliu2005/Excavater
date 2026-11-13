using System.Collections.Generic;
using System.Text;
using UnityEngine;

// 第三站「裝車作業」測驗（依勞動部挖掘機術科第三站評審表）
//   測試時間 5 分鐘：出停車格開始計時，回停車格挖斗平降至地面停止計時
//   將土石料挖裝至卡車料斗，裝料量須達 5 次平斗（挖斗 0.7~0.8 m³）
//   不可碰撞卡車、不可撒落料斗外、卸料不可高於駕駛室護頂、挖斗不可迴旋經過駕駛室上方、須均勻卸置
public class Station3Exam : ExamBase
{
    public Station3Course course;

    [Header("第三站")]
    public float timeLimit = 300f;
    [Tooltip("需要的平斗次數")]
    public int requiredLoads = 5;
    [Tooltip("挖斗原廠標準容積（立方公尺），用來換算場地比例")]
    public float bucketVolumeM3 = 0.75f;
    [Tooltip("一次卸料達平斗容量的比例才算一次平斗")]
    public float fullLoadRatio = 0.8f;
    [Tooltip("撒落料斗外超過平斗容量的這個比例才算撒落")]
    public float spillRatio = 0.04f;

    protected override StationCourse Course => course;
    protected override string Title => "第三站　裝車作業";
    protected override float WorkTimeLimit => timeLimit;
    protected override bool CanFinishInStall => true;

    // 計數
    int loads, truckHits, spillEvents, highDumpEvents, overCabEvents, partialLoads;
    float cycleBed, cycleSpill, totalBed, totalSpill;
    bool cycleHigh, overCab, spillWarned, wasLoaded;
    float lastTruckHit = -10f;
    string lastDump = "";

    protected override void Start()
    {
        if (course == null) course = FindObjectOfType<Station3Course>();
        base.Start();
    }

    protected override void OnSetup()
    {
        // 場地比例：依挖斗平斗容量換算（挖斗 bucketVolumeM3 立方公尺）
        float u = course.unitsPerMeter;
        Vector3 box = excavator.BucketWorldSize;
        if (box.sqrMagnitude > 1e-4f)
        {
            float cap = box.x * box.y * box.z * 0.45f;
            u = Mathf.Clamp(Mathf.Pow(cap / bucketVolumeM3, 1f / 3f), 1f, 4f);
        }
        if (excavator.modelUnitsPerMeter > 0f) u = excavator.modelUnitsPerMeter; // 真實比例模型
        // 卡車高度：依手臂能把挖斗舉到多高來決定（真實尺寸：側板頂 2.2m、護頂約 3.2m）
        float ground = excavator.GroundY, maxPin = float.NegativeInfinity;
        excavator.SampleArmPoses(14, (pin, teeth) => maxPin = Mathf.Max(maxPin, pin.y - ground));
        float bucketLen = Vector3.Distance(excavator.BucketPin, excavator.BucketTeeth);
        float wallTop = 2.2f * u, guard = 3.2f * u;
        if (!float.IsInfinity(maxPin))
        {
            wallTop = Mathf.Clamp(Mathf.Min(wallTop, maxPin - bucketLen * 0.9f), 1.2f * u, wallTop);
            guard = Mathf.Clamp(Mathf.Min(guard, maxPin - 0.15f * u), wallTop + 0.6f * u, Mathf.Max(guard, wallTop + 0.6f * u));
        }
        course.Configure(u, wallTop, guard);
        course.Build();

        SetupSoil(course.PileField, course.BedField);
        excavator.Obstacles.Clear();
        excavator.Obstacles.AddRange(course.TruckColliders);
        excavator.ObstacleHit += OnArmHitTruck;
        TruckPart.Hit += OnBodyHitTruck;
        soil.Poured += OnPoured;
    }

    void OnDestroy()
    {
        TruckPart.Hit -= OnBodyHitTruck;
        if (excavator != null) excavator.ObstacleHit -= OnArmHitTruck;
    }

    protected override void OnWorkStarted()
    {
        Say("s3go", $"前進至土石料堆，挖取土石料裝入卡車料斗，需達{requiredLoads}次平斗。", true);
    }

    void OnArmHitTruck(Collider c) => TruckHit("挖斗或挖臂");
    void OnBodyHitTruck(TruckPart p) => TruckHit("車身");

    void TruckHit(string part)
    {
        if (phase != Phase.Working && phase != Phase.Boarding) return;
        if (Time.time - lastTruckHit < 1.5f) return;
        lastTruckHit = Time.time;
        truckHits++;
        AddEvent("碰撞", $"{part}碰撞卡車");
        Warn("碰撞卡車！", "truck", "碰撞卡車");
    }

    void OnPoured(SoilField field, float v, Vector3 pos)
    {
        if (phase != Phase.Working) return;
        if (field == course.BedField)
        {
            cycleBed += v; totalBed += v;
            // 卸料高度不可超過駕駛室護頂
            if (!cycleHigh && soil.BucketCenter.y > course.GuardTopWorldY)
            {
                cycleHigh = true;
                highDumpEvents++;
                AddEvent("危險動作", "卸料高度超過卡車駕駛室護頂");
                Warn("卸料過高！", "high", "卸料高度不可超過駕駛室護頂");
            }
        }
        else if (field == null)
        {
            // 倒回料堆不算撒落；落在地面（料斗外）才算
            cycleSpill += v; totalSpill += v;
            if (!spillWarned && cycleSpill > soil.Capacity * spillRatio)
            {
                spillWarned = true;
                spillEvents++;
                AddEvent("撒落", "土石料撒落在卡車料斗外");
                Warn("土石料撒落料斗外！", "spill", "土石料撒落料斗外");
            }
        }
    }

    protected override void OnWorkUpdate(float now)
    {
        // 一斗結束（挖斗倒空）時結算這一斗
        bool loaded = soil.Load > soil.Capacity * 0.05f;
        if (wasLoaded && !loaded) EndCycle();
        wasLoaded = loaded;

        // 挖斗載土經過駕駛室上方
        Vector2 b = course.ToLocal(soil.BucketCenter);
        bool aboveCab = loaded && course.CabRect.Contains(b);
        if (aboveCab && !overCab)
        {
            overCabEvents++;
            AddEvent("危險動作", "挖斗迴旋經過卡車駕駛室上方");
            Warn("挖斗不可經過駕駛室上方！", "cab", "危險動作，挖斗不可經過駕駛室上方");
        }
        overCab = aboveCab;

        GetThirds(out float f0, out float f1, out float f2);
        string fill = $"挖斗 {Mathf.RoundToInt(soil.Fill * 100f)}%";
        string load = $"已裝 {loads} / {requiredLoads} 平斗";
        string bed = $"料斗 前{Pct(f0)} 中{Pct(f1)} 後{Pct(f2)}";
        if (loads < requiredLoads)
        {
            hud.SetInstruction(soil.Load > soil.Capacity * 0.5f ? "迴旋至卡車料斗上方卸料\n（不可碰撞卡車、不可高於護頂）" : "挖取土石料（挖滿一平斗）");
        }
        else hud.SetInstruction(ReturnInstruction);
        hud.SetStatus($"{fill}　{UiFactory.Colored(load, loads >= requiredLoads ? UiFactory.PassColor : Color.white)}　{bed}{(lastDump.Length > 0 ? "　" + lastDump : "")}");
    }

    string Pct(float v) => Mathf.RoundToInt(v / Mathf.Max(0.001f, soil.Capacity) * 100f) + "%";

    void EndCycle()
    {
        if (cycleBed >= soil.Capacity * fullLoadRatio)
        {
            loads++;
            lastDump = UiFactory.Colored($"第 {loads} 斗 OK", UiFactory.PassColor);
            Say("load" + loads, loads >= requiredLoads ? $"第{loads}斗，裝料完成，請駛回停車格。" : $"第{loads}斗", true);
        }
        else if (cycleBed > soil.Capacity * 0.1f)
        {
            partialLoads++;
            lastDump = UiFactory.Colored("未滿一平斗", UiFactory.FailColor);
            Say("partial", "這一斗未滿平斗", false);
        }
        cycleBed = 0f; cycleSpill = 0f; cycleHigh = false; spillWarned = false;
    }

    void GetThirds(out float a, out float b, out float c)
    {
        Vector2 o = course.BedInnerRect.min;
        Rect Local(Rect r) => new Rect(r.xMin - o.x, r.yMin - o.y, r.width, r.height);
        a = course.BedField.VolumeAbove(Local(course.BedThird(0)));
        b = course.BedField.VolumeAbove(Local(course.BedThird(1)));
        c = course.BedField.VolumeAbove(Local(course.BedThird(2)));
    }

    protected override void Evaluate(List<ItemGroup> groups, StringBuilder summary)
    {
        if (wasLoaded) EndCycle();
        GetThirds(out float f0, out float f1, out float f2);
        float avg = (f0 + f1 + f2) / 3f;
        bool even = avg > 0f && Mathf.Min(f0, Mathf.Min(f1, f2)) >= avg * 0.5f;
        bool enough = loads >= requiredLoads;

        summary.AppendLine("<b>【裝車結果】</b>");
        summary.AppendLine($"　平斗次數：{loads} / {requiredLoads}{(partialLoads > 0 ? $"（另有未滿斗 {partialLoads} 次）" : "")}　{PassFail(enough)}");
        summary.AppendLine($"　料斗內土石料：前 {Pct(f0)}、中 {Pct(f1)}、後 {Pct(f2)}（以一平斗為 100%）　{(even ? UiFactory.Colored("均勻", UiFactory.PassColor) : UiFactory.Colored("不均勻", UiFactory.FailColor))}");
        summary.AppendLine($"　撒落料斗外：{Pct(totalSpill)}　卡車碰撞：{truckHits} 次");
        summary.AppendLine($"<b>【是否碰撞】</b>　{(truckHits == 0 ? UiFactory.Colored("無", UiFactory.PassColor) : UiFactory.Colored($"碰撞卡車 {truckHits} 次", UiFactory.FailColor))}");
        bool danger = truckHits + highDumpEvents + overCabEvents + impactCount > 0;
        summary.AppendLine($"<b>【危險動作】</b>　{(danger ? UiFactory.Colored("有（詳見下方紀錄）", UiFactory.FailColor) : UiFactory.Colored("無", UiFactory.PassColor))}");

        var a = new ItemGroup("技能標準要求（一）", 1);
        a.items.Add(new Item("作業中未碰撞卡車", truckHits == 0, truckHits > 0 ? $"碰撞 {truckHits} 次" : ""));
        a.items.Add(new Item($"裝料量達到料斗指定容積（挖斗 0.7~0.8m³，{requiredLoads} 次平斗含以上）", enough, $"{loads} 次平斗"));
        groups.Add(a);

        var b = new ItemGroup("技能標準要求（二）", 2);
        b.items.Add(EngineItem());
        b.items.Add(PostureItem());
        b.items.Add(new Item("土石方料能均勻卸置卡車料斗", even, $"前 {Pct(f0)}／中 {Pct(f1)}／後 {Pct(f2)}"));
        b.items.Add(new Item("卸料未撒（掉）落卡車料斗外", spillEvents == 0, spillEvents > 0 ? $"撒落 {spillEvents} 次" : ""));
        b.items.Add(new Item("挖斗卸料未超過卡車駕駛室護頂高度", highDumpEvents == 0, highDumpEvents > 0 ? $"過高 {highDumpEvents} 次" : ""));
        b.items.Add(StallItem());
        b.items.Add(LockItem());
        groups.Add(b);

        var s = new ItemGroup("工作安全標準", 1);
        s.items.Add(new Item("無危險動作（如碰撞卡車、卸料過高、挖斗迴旋駕駛室上方…）", !danger,
            JoinNotes(truckHits > 0 ? "碰撞卡車" : "", highDumpEvents > 0 ? "卸料過高" : "", overCabEvents > 0 ? "挖斗經過駕駛室上方" : "", impactCount > 0 ? "挖斗大力觸地" : "")));
        s.items.Add(new Item("無損壞機具或設備（如挖碰履帶、挖斗拖犁地面…）", trackHitCount == 0 && dragCount == 0,
            JoinNotes(trackHitCount > 0 ? $"挖碰履帶 {trackHitCount} 次" : "", dragCount > 0 ? $"拖犁地面 {dragCount} 次" : "")));
        s.items.Add(new Item("無本題以外之違規操作（超出作業範圍…）", outOfAreaCount == 0 && !boardingTimeout,
            JoinNotes(outOfAreaCount > 0 ? "超出作業範圍" : "", boardingTimeout ? "逾 2 分鐘未駛出停車格" : "")));
        s.items.Add(HelmetItem());
        groups.Add(s);
    }
}
