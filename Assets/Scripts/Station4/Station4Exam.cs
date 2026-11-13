using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Part = ExcavatorController.Part;

// 第四站「挖溝回填整平作業」測驗（依勞動部挖掘機術科第四站評審表）
//   測試時間 10 分鐘：出停車格開始計時，回停車格挖斗平降至地面停止計時
//   挖溝：寬＝挖斗寬（+10cm）、深＝連接銷至挖斗平降底部（±10cm）、長 5m，溝底 1～4m 須平整
//   掘出土石方放在右側暫放區 → 挖斗著地放在暫放區內 → 量測 → 回填整平（不可用掃把式迴旋整平）
public class Station4Exam : ExamBase
{
    struct Measurement
    {
        public bool done;
        public float[] depth;   // 1m～4m 深度
        public float[] width;   // 1m～4m 溝寬
        public float length;
        public float maxDepth;
    }

    public Station4Course course;

    [Header("第四站")]
    public float timeLimit = 600f;
    [Tooltip("挖斗原廠標準容積（立方公尺），用來換算挖斗比例")]
    public float bucketVolumeM3 = 0.75f;
    [Tooltip("容許誤差（公尺，依挖斗比例換算）")]
    public float toleranceMeters = 0.1f;
    [Tooltip("回填平整的容許高低差（倍數 × 容許誤差）")]
    public float flatToleranceScale = 1.5f;
    [Tooltip("溝深標準 = 挖斗銷到挖斗齒距離 × 此比例")]
    public float depthFromBucketLength = 0.75f;
    [Tooltip("迴旋速度超過此值（度/秒）且挖斗貼著土面，視為掃把式迴旋整平")]
    public float sweepSwingRate = 10f;
    [Tooltip("挖斗貼著土面連續橫掃超過此距離（公尺）才算掃把式整平（微調位置不算）")]
    public float sweepDistanceMeters = 2f;

    protected override StationCourse Course => course;
    protected override string Title => "第四站　挖溝回填整平作業";
    protected override float WorkTimeLimit => timeLimit;

    float ub = 2.5f;   // 挖斗比例（Unity 單位／公尺）
    float tol;
    Measurement measure;
    Measurement live;
    float liveTimer;
    bool forbiddenDig, earlyBackfill, misplacedWarned, sweeping;
    int sweepCount;
    float misplacedVolume;
    float lastSwing, measureIdle, swingSampleTime, sweepTime, calmTime, earlyVolume, sweepDist;
    Vector3 lastSweepPos;

    protected override void Start()
    {
        if (course == null) course = FindObjectOfType<Station4Course>();
        base.Start();
    }

    protected override void OnSetup()
    {
        float u4 = course.unitsPerMeter;
        float bw = course.bucketWidth, depth = course.depthTarget, trenchX = course.trenchCenterX;
        Vector3 box = excavator.BucketWorldSize;
        if (box.sqrMagnitude > 1e-4f)
        {
            ub = Mathf.Clamp(Mathf.Pow(box.x * box.y * box.z * 0.45f / bucketVolumeM3, 1f / 3f), 1f, 4f);
            // 挖斗寬：挖斗外框中與機具左右方向最接近的軸
            Transform bt = excavator.BucketTransform;
            float best = -1f; // box 為世界尺寸，軸向沿用挖斗座標軸
            for (int k = 0; k < 3; k++)
            {
                Vector3 axis = k == 0 ? bt.right : k == 1 ? bt.up : bt.forward;
                float d = Mathf.Abs(Vector3.Dot(axis, excavator.transform.right));
                if (d > best) { best = d; bw = box[k]; }
            }
        }
        if (excavator.modelUnitsPerMeter > 0f) ub = excavator.modelUnitsPerMeter; // 真實比例模型
        depth = Vector3.Distance(excavator.BucketPin, excavator.BucketTeeth) * depthFromBucketLength;
        // 溝的中心線：挖斗在機具左右方向的位置
        trenchX = excavator.transform.InverseTransformPoint(excavator.BucketPin).x - excavator.transform.InverseTransformPoint(excavator.FootprintCenter).x;

        // 場地比例：讓 5m 溝渠在手臂可挖到的範圍內
        Transform swing = excavator.GetJointTransform(Part.Swing);
        if (swing != null)
        {
            float ground = excavator.GroundY, reach = 0f;
            Vector3 fwd = excavator.transform.forward;
            excavator.SampleArmPoses(16, (pin, teeth) =>
            {
                if (pin.y - ground <= 0.1f) reach = Mathf.Max(reach, Vector3.Dot(pin - swing.position, fwd));
            });
            var corners = new Vector3[4];
            float front = 0f;
            for (int i = 0; i < 2; i++)
            {
                excavator.GetTrackCorners(i, corners);
                foreach (var c in corners) front = Mathf.Max(front, Vector3.Dot(c - swing.position, fwd));
            }
            // 手臂一次可挖到整條溝時的比例；這台模型挖斗特別大，所以放大比例（挖溝途中需要後退一次）
            if (reach > front) u4 = Mathf.Clamp((0.85f * reach - front - 0.5f) / 6.1f * 1.8f, 0.6f, ub);
        }
        tol = Mathf.Max(toleranceMeters * ub, 0.12f);
        course.Configure(u4, bw, trenchX, depth, tol);
        course.Build();
        tol = Mathf.Max(tol, course.CellSize * 1.5f);

        SetupSoil(course.Field);
        soil.Dug += OnDug;
        soil.Poured += OnPoured;
        lastSwing = excavator.RelativeSwingYaw;
    }

    protected override void OnWorkStarted()
    {
        Say("s4go", "前進至挖溝區前停車，挖掘五公尺長的溝渠，掘出的土石方放在右側暫放區。", true);
    }

    // 深度是否合格：合格／還差幾公分／過深
    string DepthMark(float depth)
    {
        float diff = depth - course.depthTarget;
        if (Mathf.Abs(diff) <= tol) return "<color=#5CFF7A>(合格)</color>";
        return diff < 0f ? $"<color=#FFB347>(差{Cm(-diff)})</color>" : $"<color=#FF5C5C>(過深{Cm(diff)})</color>";
    }

    string Cm(float units) => Mathf.RoundToInt(units / ub * 100f) + "";
    string M(float units) => (units / course.unitsPerMeter).ToString("0.00");

    void OnDug(SoilField f, float v, Vector3 pos)
    {
        if (phase != Phase.Working) return;
        Vector2 p = course.ToLocal(pos);
        bool outside = course.InForbidden(p) || p.y < course.ZStrip;
        if (!forbiddenDig && outside && !Grow(course.TrenchZoneRect, tol).Contains(p))
        {
            forbiddenDig = true;
            AddEvent("違規", "在禁止作業區域挖掘");
            Warn("禁止作業區域！", "forbidden", "這裡是禁止作業區域");
        }
    }

    void OnPoured(SoilField f, float v, Vector3 pos)
    {
        if (phase != Phase.Working) return;
        Vector2 p = course.ToLocal(pos);
        if (course.SpoilRect.Contains(p)) return;
        if (Grow(course.TrenchZoneRect, tol).Contains(p))
        {
            // 挖掘時掉回溝裡的土不算；挖斗舉高刻意倒土才算回填
            if (!measure.done && soil.BucketCenter.y > excavator.GroundY + 1f) earlyVolume += v;
            if (!measure.done && !earlyBackfill && earlyVolume > soil.Capacity * 0.15f)
            {
                earlyBackfill = true;
                AddEvent("違規", "未待量測即回填土石方");
                Warn("尚未量測，不可回填！", "early", "尚未量測，不可回填");
            }
            return;
        }
        misplacedVolume += v;
        if (!misplacedWarned && misplacedVolume > soil.Capacity * 0.05f)
        {
            misplacedWarned = true;
            AddEvent("土石方", "掘出土石方未置於指定暫放區域");
            Warn("土石方要放在暫放區！", "misplaced", "土石方要放在右側暫放區域");
        }
    }

    static Rect Grow(Rect r, float m) => new Rect(r.xMin - m, r.yMin - m, r.width + 2f * m, r.height + 2f * m);

    protected override void OnWorkUpdate(float now)
    {
        // 掃把式迴旋整平：挖斗貼著土面時持續迴旋（每 0.2 秒取樣迴旋速度）
        if (now - swingSampleTime >= 0.2f)
        {
            float yaw = excavator.RelativeSwingYaw;
            float rate = Mathf.Abs(Mathf.DeltaAngle(lastSwing, yaw)) / Mathf.Max(now - swingSampleTime, 1e-3f);
            lastSwing = yaw;
            float dt = now - swingSampleTime;
            swingSampleTime = now;
            // 只在回填整平階段判定；挖溝時在溝裡微調迴旋不算。挖斗必須貼著地面（不是在溝裡），
            //   而且要連續橫掃一段距離才算
            Vector3 bc = soil.BucketCenter;
            Vector2 local = course.ToLocal(bc);
            bool inField = course.FieldRect.Contains(local);
            bool nearGround = course.HeightAt(local) > -course.depthTarget * 0.3f;
            bool sweep = measure.done && rate > sweepSwingRate && soil.OnSoilSurface && inField && nearGround;
            Vector3 step = bc - lastSweepPos; step.y = 0f;
            lastSweepPos = bc;
            sweepDist = sweep ? sweepDist + step.magnitude : 0f;
            sweepTime = sweep ? sweepTime + dt : 0f;
            calmTime = sweep ? 0f : calmTime + dt;
            if (sweepTime >= 0.6f && sweepDist >= sweepDistanceMeters * course.unitsPerMeter && !sweeping)
            {
                sweeping = true;
                sweepCount++;
                AddEvent("整平", "掃把式迴旋整平動作");
                Warn("不可用迴旋方式整平！", "sweep", "不可用掃把式迴旋整平");
            }
            if (calmTime >= 1f) sweeping = false;
        }

        liveTimer -= Time.deltaTime;
        if (liveTimer <= 0f) { liveTimer = 0.3f; live = Measure(); }

        if (!measure.done)
        {
            hud.SetInstruction($"挖溝：長 5m、寬＝挖斗寬、深 {Cm(course.depthTarget)} 公分\n土石方放右側暫放區，完成後挖斗著地放在暫放區");
            var d = live.depth;
            var sb = new StringBuilder($"深度（目標 {Cm(course.depthTarget)}±{Cm(tol)}）");
            for (int k = 0; k < 4; k++) sb.Append($"  {k + 1}m:{Cm(d[k])}{DepthMark(d[k])}");
            sb.Append($"\n長{M(live.length)}/5.00m　寬 {Cm(live.width[1])}cm　挖斗 {Mathf.RoundToInt(soil.Fill * 100f)}%");
            hud.SetStatus(sb.ToString());

            // 挖斗空著、著地放在暫放區內，停 1 秒 → 量測
            bool armsIdle = true;
            foreach (Part p in System.Enum.GetValues(typeof(Part))) if (Mathf.Abs(excavator.GetCommand(p)) > 0.01f) armsIdle = false;
            // 溝已大致挖好（長度 8 成、深度 7 成以上）才會量測，避免挖到一半停在暫放區就被量測
            bool ready = live.maxDepth >= course.depthTarget * 0.7f && live.length >= course.TrenchLength * 0.8f && soil.Fill < 0.05f && soil.OnSoilSurface &&
                         course.SpoilRect.Contains(course.ToLocal(soil.BucketCenter)) && armsIdle && Stopped;
            measureIdle = ready ? measureIdle + Time.deltaTime : 0f;
            if (measureIdle > 1f) DoMeasure();
        }
        else
        {
            float dev = FlatDeviation(out float worst);
            bool flat = dev <= tol * flatToleranceScale;
            hud.SetInstruction(flat ? ReturnInstruction : "回填整平：把土石方填回溝渠，\n挖溝區域與暫放區域都要恢復平整");
            hud.SetStatus($"平整度：高低差 {Cm(dev)} 公分（容許 {Cm(tol * flatToleranceScale)}）　最大 {Cm(worst)} 公分　挖斗 {Mathf.RoundToInt(soil.Fill * 100f)}%");
        }
    }

    void DoMeasure()
    {
        measure = Measure();
        string d = $"{Cm(measure.depth[0])}、{Cm(measure.depth[1])}、{Cm(measure.depth[2])}、{Cm(measure.depth[3])}";
        AddEvent("量測", $"溝長 {M(measure.length)}m，溝寬 {Cm(measure.width[1])}cm，深度 {d} 公分");
        hud.ShowWarning("量測完成，可以開始回填整平", 3f);
        Say("measured", "量測完成，可以開始回填整平。", true);
    }

    // 量測溝渠：中心線上 1～4m 的深度與寬度、溝長
    Measurement Measure()
    {
        var m = new Measurement { done = true, depth = new float[4], width = new float[4] };
        float cx = course.trenchCenterX, half = course.depthTarget * 0.5f, cell = course.CellSize;
        for (int k = 0; k < 4; k++)
        {
            float z = course.ZTrench0 + (k + 1) * course.unitsPerMeter;
            m.depth[k] = Mathf.Max(0f, -course.HeightAt(new Vector2(cx, z)));
            int n = 0;
            for (float x = cx; x < cx + course.bucketWidth * 2f; x += cell) { if (-course.HeightAt(new Vector2(x, z)) >= half) n++; else break; }
            for (float x = cx - cell; x > cx - course.bucketWidth * 2f; x -= cell) { if (-course.HeightAt(new Vector2(x, z)) >= half) n++; else break; }
            m.width[k] = n * cell;
        }
        float first = float.NaN, last = float.NaN;
        for (float z = course.FieldRect.yMin + cell * 0.5f; z < course.FieldRect.yMax; z += cell)
        {
            float d = -course.HeightAt(new Vector2(cx, z));
            m.maxDepth = Mathf.Max(m.maxDepth, d);
            if (d >= half) { if (float.IsNaN(first)) first = z; last = z; }
        }
        m.length = float.IsNaN(first) ? 0f : last - first + cell;
        return m;
    }

    // 回填平整度：挖溝區域與暫放區域的高低差（取 90% 的格子）
    float FlatDeviation(out float worst)
    {
        var values = new List<float>();
        foreach (var r in new[] { Grow(course.TrenchZoneRect, tol), course.SpoilRect })
            course.Field.ForCells(course.ToFieldLocal(r), (i, j, k) => values.Add(Mathf.Abs(course.Field.GetCell(i, j))));
        if (values.Count == 0) { worst = 0f; return 0f; }
        values.Sort();
        worst = values[values.Count - 1];
        return values[Mathf.Clamp(Mathf.FloorToInt(values.Count * 0.9f), 0, values.Count - 1)];
    }

    protected override void Evaluate(List<ItemGroup> groups, StringBuilder summary)
    {
        float dev = FlatDeviation(out float worst);
        bool flat = measure.done && dev <= tol * flatToleranceScale;
        float lenTol = Mathf.Max(0.1f * course.unitsPerMeter, course.CellSize * 1.5f);
        bool lengthOk = measure.done && Mathf.Abs(measure.length - course.TrenchLength) <= lenTol;
        float bw = course.bucketWidth;
        bool widthOk = measure.done && measure.width[1] >= bw - course.CellSize * 1.5f && measure.width[1] <= bw + tol + course.CellSize;
        bool spoilOk = misplacedVolume <= soil.Capacity * 0.05f;

        summary.AppendLine("<b>【量測結果】</b>" + (measure.done ? "" : UiFactory.Colored("　未完成量測（挖斗未著地放在暫放區）", UiFactory.FailColor)));
        summary.AppendLine($"　標準：寬 {Cm(bw)} 公分（+{Cm(tol)}）、深 {Cm(course.depthTarget)} 公分（±{Cm(tol)}）、長 5m");
        if (measure.done)
        {
            summary.AppendLine($"　溝長 {M(measure.length)} m　溝寬 {Cm(measure.width[0])}／{Cm(measure.width[1])}／{Cm(measure.width[2])}／{Cm(measure.width[3])} 公分");
            summary.AppendLine($"　溝深 1m:{Cm(measure.depth[0])}　2m:{Cm(measure.depth[1])}　3m:{Cm(measure.depth[2])}　4m:{Cm(measure.depth[3])} 公分");
        }
        summary.AppendLine($"　回填平整：高低差 {Cm(dev)} 公分（容許 {Cm(tol * flatToleranceScale)}）　{(flat ? UiFactory.Colored("平整", UiFactory.PassColor) : UiFactory.Colored("不平整", UiFactory.FailColor))}");
        bool danger = trackHitCount + impactCount > 0;
        summary.AppendLine($"<b>【危險動作】</b>　{(danger ? UiFactory.Colored("有（詳見下方紀錄）", UiFactory.FailColor) : UiFactory.Colored("無", UiFactory.PassColor))}");

        var a = new ItemGroup("技能標準要求（一）", 1);
        a.items.Add(new Item("回填區域均須達到平整", flat, $"高低差 {Cm(dev)} 公分"));
        a.items.Add(new Item("測試時無掃把式迴旋整平動作", sweepCount == 0, sweepCount > 0 ? $"{sweepCount} 次" : ""));
        a.items.Add(new Item("溝渠長度達到 5m（未超出或縮短長度）", lengthOk, measure.done ? $"量測值 {M(measure.length)} m" : "未量測"));
        groups.Add(a);

        var b = new ItemGroup("技能標準要求（二）", 3);
        b.items.Add(EngineItem());
        b.items.Add(PostureItem());
        b.items.Add(new Item("溝渠寬度達到挖斗寬（誤差 +10cm）", widthOk, measure.done ? $"量測值 {Cm(measure.width[1])} 公分" : "未量測"));
        for (int k = 0; k < 4; k++)
        {
            bool ok = measure.done && Mathf.Abs(measure.depth[k] - course.depthTarget) <= tol;
            b.items.Add(new Item($"溝底 {k + 1}m 深度達到標準（誤差 ±10cm）", ok, measure.done ? $"量測值 {Cm(measure.depth[k])} 公分" : "未量測"));
        }
        b.items.Add(new Item("掘出土石方能置放於指定暫放區域", spoilOk, spoilOk ? "" : "有土石方放在暫放區外"));
        b.items.Add(StallItem());
        b.items.Add(LockItem());
        groups.Add(b);

        var s = new ItemGroup("工作安全標準", 1);
        s.items.Add(new Item("無危險動作（如挖碰履帶…）", !danger,
            JoinNotes(trackHitCount > 0 ? $"挖碰履帶 {trackHitCount} 次" : "", impactCount > 0 ? "挖斗大力觸地" : "")));
        s.items.Add(new Item("無損壞機具或設備（如挖斗於溝底拖行…）", dragCount == 0, dragCount > 0 ? $"拖行 {dragCount} 次" : ""));
        s.items.Add(new Item("無本題以外之違規操作（超出作業範圍、禁止作業區域、未待量測即回填…）",
            outOfAreaCount == 0 && !forbiddenDig && !earlyBackfill && !boardingTimeout,
            JoinNotes(outOfAreaCount > 0 ? "超出作業範圍" : "", forbiddenDig ? "於禁止作業區域挖掘" : "", earlyBackfill ? "未待量測即回填" : "", boardingTimeout ? "逾 2 分鐘未駛出停車格" : "")));
        s.items.Add(HelmetItem());
        groups.Add(s);
    }
}
