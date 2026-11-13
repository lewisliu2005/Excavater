using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Part = ExcavatorController.Part;

// 第三、四站共用的測驗流程
//   準備（自動擺成行駛姿態）→ 上機（2 分鐘內駛出停車格）→ 作業（出停車格開始計時）
//   → 回停車格、挖斗平降至地面（停止計時）→ 液壓鎖制 → 結算
// 各站只要實作作業內容（OnWorkUpdate）與評分項目（Evaluate）
public abstract class ExamBase : MonoBehaviour
{
    protected enum Phase { Prepare, Boarding, Working, Lock, Finished }

    protected class ExamEvent
    {
        public float time;
        public string category;
        public string text;
    }

    protected class JointCal
    {
        public bool valid;
        public float angle;
    }

    public class Item
    {
        public string name;
        public bool pass;
        public string note;
        public Item(string name, bool pass, string note = "") { this.name = name; this.pass = pass; this.note = note ?? ""; }
    }

    // 一組評分項目：不及格項數達到 failLimit 時整組不及格
    public class ItemGroup
    {
        public string title;
        public int failLimit;
        public List<Item> items = new List<Item>();
        public ItemGroup(string title, int failLimit) { this.title = title; this.failLimit = failLimit; }
        public int Fails { get { int n = 0; foreach (var i in items) if (!i.pass) n++; return n; } }
        public bool Pass => Fails < failLimit;
    }

    [Header("場景物件（空白時自動尋找）")]
    public ExcavatorController excavator;

    [Header("時間限制（秒）")]
    public float boardingTimeLimit = 120f;
    [Tooltip("挖斗降到地面後，等待液壓鎖制的時間")]
    public float lockWaitTime = 20f;

    [Header("判定容許值")]
    [Tooltip("挖斗／挖臂離地面低於此高度（Unity 單位）視為觸地")]
    public float groundTolerance = 0.15f;
    public float stoppedSpeed = 0.15f;
    public float movingSpeed = 0.3f;
    public float postureGraceTime = 1.5f;
    public float stickFoldTolerance = 10f;
    public float bucketCurlTolerance = 12f;
    [Tooltip("行駛姿態連結銷高度的容許誤差（公尺，以機具比例換算）")]
    public float pinHeightToleranceMeters = 0.35f;
    [Tooltip("機具比例：1 公尺等於幾個 Unity 單位（用於行駛姿態判定）")]
    public float machineUnitsPerMeter = 2.5f;
    [Tooltip("挖斗以超過此速度（Unity 單位/秒）撞擊地面視為危險動作")]
    public float bucketImpactSpeed = 4f;
    [Tooltip("是否判定「挖斗大力觸地」（手臂全速放下就會觸發，預設關閉）")]
    public bool detectBucketImpact = false;

    protected ExamHud hud;
    protected VoiceGuide voice;
    protected Phase phase = Phase.Prepare;
    protected float boardingStart, workStart = -1f, workEnd = -1f, lockStart;
    protected string finishReason = "";
    protected readonly List<ExamEvent> events = new List<ExamEvent>();

    // 校正（行駛姿態）
    protected readonly JointCal stickCal = new JointCal();
    protected readonly JointCal bucketCal = new JointCal();
    protected bool boomCalValid;
    protected float pinTolerance;

    // 幾何
    protected readonly Vector2[] footprint = new Vector2[8];
    readonly Vector3[] cornerTmp = new Vector3[4];
    protected Vector2 center;

    // 共用計數
    protected int postureCount, trackHitCount, dragCount, outOfAreaCount, impactCount;
    protected bool boardingTimeout, workTimeout, bucketDown, finalInStall, lockDone;
    bool postureFlag, armOnTrack, dragging, outOfArea, bucketGrounded, oneMinuteWarned;
    float postureTimer;

    // ===== 各站實作 =====
    protected abstract StationCourse Course { get; }
    protected abstract string Title { get; }
    protected abstract float WorkTimeLimit { get; }
    protected virtual string BoardingSpeech => $"請上機，兩分鐘內將機具駛出停車格。駛出停車格後開始計時{Mathf.RoundToInt(WorkTimeLimit / 60f)}分鐘。";
    protected virtual void OnSetup() { }                // 場地建立（在擺放機具之前）
    protected virtual void OnWorkStarted() { }          // 駛出停車格時
    protected abstract void OnWorkUpdate(float now);    // 作業中每幀
    protected virtual bool CanFinishInStall => true;    // 是否允許回停車格結束
    protected abstract void Evaluate(List<ItemGroup> groups, StringBuilder summary);
    protected virtual string ReturnInstruction => "駛回停車格，將挖斗平降至地面";

    protected BucketSoil soil;

    protected virtual void Start()
    {
        if (excavator == null) excavator = FindObjectOfType<ExcavatorController>();
        if (Course == null || excavator == null)
        {
            Debug.LogError($"{Title}：找不到場地或挖土機（ExcavatorController）");
            enabled = false;
            return;
        }
        voice = VoiceGuide.EnsureInstance();
        hud = new GameObject("ExamHud").AddComponent<ExamHud>();
        hud.transform.SetParent(transform, false);
        hud.Build(IsStereo(), BackToSelect, ResetView, ToggleLock, Retry, new string[0], KeyboardHelp.Driving + KeyboardHelp.CommonExtra);
        hud.SetTitle(Title);

        OnSetup();
        StartCoroutine(Run());
    }

    bool IsStereo()
    {
        int eyes = 0;
        float eyeDepth = float.NegativeInfinity;
        foreach (var cam in excavator.GetComponentsInChildren<Camera>())
            if (cam.enabled && cam.rect.width < 0.9f && cam.name.Contains("Eye")) { eyes++; eyeDepth = Mathf.Max(eyeDepth, cam.depth); }
        if (eyes < 2) return false;
        foreach (var cam in FindObjectsOfType<Camera>())
            if (cam.enabled && cam.rect.width > 0.9f && cam.rect.height > 0.9f && cam.depth >= eyeDepth && cam.targetTexture == null) return false;
        return true;
    }

    // 建立挖斗與土石料的連動
    protected BucketSoil SetupSoil(params SoilField[] fields)
    {
        soil = gameObject.AddComponent<BucketSoil>();
        soil.excavator = excavator;
        soil.soilMaterial = Course.soilMaterial;
        soil.fields.AddRange(fields);
        return soil;
    }

    // ================= 流程 =================

    IEnumerator Run()
    {
        phase = Phase.Prepare;
        hud.SetHudVisible(false);
        hud.ShowOverlay("系統準備中…\n機具調整為行駛姿態");
        excavator.DriveEnabled = false;
        excavator.ArmsEnabled = false;
        excavator.HydraulicLocked = false;

        PlaceInStall();
        yield return new WaitForSeconds(0.5f);
        yield return Calibrate();
        if (soil != null) soil.CalibrateOpening();
        PlaceInStall();
        yield return new WaitForSeconds(0.3f);
        hud.ShowOverlay(null);

        phase = Phase.Boarding;
        boardingStart = Time.time;
        hud.SetHudVisible(true);
        excavator.DriveEnabled = true;
        excavator.ArmsEnabled = true;
        Say("board", BoardingSpeech, true);
    }

    protected void PlaceInStall()
    {
        var course = Course;
        Vector3 c = course.StallCenterWorld;
        excavator.Teleport(c, course.ForwardYaw);
        Vector3 fwd = course.transform.forward;
        float zMin = float.PositiveInfinity, zMax = float.NegativeInfinity;
        Vector3 fc = excavator.FootprintCenter;
        foreach (var r in excavator.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled || r is ParticleSystemRenderer || r.name == "BucketLoad") continue;
            Bounds b = r.bounds;
            for (int k = 0; k < 8; k++)
            {
                Vector3 p = b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                float z = Vector3.Dot(p - fc, fwd);
                zMin = Mathf.Min(zMin, z); zMax = Mathf.Max(zMax, z);
            }
        }
        float offset = (zMin + zMax) * 0.5f;
        if (!float.IsInfinity(offset)) excavator.Teleport(c - fwd * offset, course.ForwardYaw);
    }

    // 自動調整成行駛姿態，同時找出各關節「收起」的方向
    IEnumerator Calibrate()
    {
        yield return excavator.LiftClear(1.5f);
        yield return FoldJoint(Part.Stick, () => Vector3.Distance(excavator.BoomPivot, excavator.BucketPin), stickCal);
        yield return FoldJoint(Part.Bucket, () => Vector3.Distance(excavator.StickPivot, excavator.BucketTeeth), bucketCal);
        yield return AlignBoom();
        yield return AlignSwing();
        excavator.ClearOverrides();
    }

    IEnumerator FoldJoint(Part part, System.Func<float> metric, JointCal result)
    {
        float speed = excavator.GetMaxSpeed(part);
        float dir = 0f;
        for (int attempt = 0; attempt < 2 && dir == 0f; attempt++)
        {
            float s = attempt == 0 ? 1f : -1f;
            float a0 = excavator.GetJointAngle(part), m0 = metric();
            excavator.SetJointOverride(part, s * speed);
            yield return new WaitForSeconds(0.35f);
            excavator.SetJointOverride(part, 0f);
            yield return new WaitForFixedUpdate();
            float da = excavator.GetJointAngle(part) - a0, dm = metric() - m0;
            if (Mathf.Abs(da) > 1f && Mathf.Abs(dm) > 0.005f) dir = dm < 0f ? s : -s;
        }
        if (dir == 0f) { result.valid = false; yield break; }

        excavator.SetJointOverride(part, dir * speed);
        float last = excavator.GetJointAngle(part), still = 0f;
        for (float t = 0f; t < 4f; t += 0.1f)
        {
            yield return new WaitForSeconds(0.1f);
            float a = excavator.GetJointAngle(part);
            still = Mathf.Abs(a - last) < 0.3f ? still + 0.1f : 0f;
            last = a;
            if (still >= 0.3f) break;
        }
        excavator.SetJointOverride(part, 0f);
        yield return new WaitForSeconds(0.1f);
        result.valid = true;
        result.angle = excavator.GetJointAngle(part);
    }

    IEnumerator AlignBoom()
    {
        float speed = excavator.GetMaxSpeed(Part.Boom);
        float y0 = excavator.BucketPin.y;
        excavator.SetJointOverride(Part.Boom, speed);
        yield return new WaitForSeconds(0.3f);
        excavator.SetJointOverride(Part.Boom, 0f);
        yield return new WaitForFixedUpdate();
        float dy = excavator.BucketPin.y - y0;
        float u = machineUnitsPerMeter;
        if (Mathf.Abs(dy) < 0.01f) { boomCalValid = false; yield break; }
        float k = Mathf.Sign(dy);
        float err = 0f;
        for (float t = 0f; t < 5f; t += Time.fixedDeltaTime)
        {
            err = excavator.TrackTopY - excavator.BucketPin.y;
            if (Mathf.Abs(err) < 0.05f * u) break;
            excavator.SetJointOverride(Part.Boom, Mathf.Clamp(err / (0.5f * u), -1f, 1f) * speed * k);
            yield return new WaitForFixedUpdate();
        }
        excavator.SetJointOverride(Part.Boom, 0f);
        // 挖斗若還貼著地面，再抬高一點（離地約 0.3 公尺）
        float minClear = 0.3f * u;
        for (float t = 0f; t < 3f && excavator.BucketClearance < minClear; t += Time.fixedDeltaTime)
        {
            excavator.SetJointOverride(Part.Boom, speed * 0.5f * k);
            yield return new WaitForFixedUpdate();
        }
        excavator.SetJointOverride(Part.Boom, 0f);
        yield return new WaitForSeconds(0.1f);
        err = excavator.TrackTopY - excavator.BucketPin.y;
        boomCalValid = true;
        pinTolerance = Mathf.Max(pinHeightToleranceMeters * u, Mathf.Abs(err) + 0.2f * u);
    }

    IEnumerator AlignSwing()
    {
        float speed = excavator.GetMaxSpeed(Part.Swing);
        if (Mathf.Abs(excavator.RelativeSwingYaw) < 1f) yield break;
        float y0 = excavator.RelativeSwingYaw;
        excavator.SetJointOverride(Part.Swing, speed);
        yield return new WaitForSeconds(0.2f);
        excavator.SetJointOverride(Part.Swing, 0f);
        yield return new WaitForFixedUpdate();
        float k = Mathf.Sign(Mathf.DeltaAngle(y0, excavator.RelativeSwingYaw));
        for (float t = 0f; t < 6f; t += Time.fixedDeltaTime)
        {
            float err = -excavator.RelativeSwingYaw;
            if (Mathf.Abs(err) < 0.5f) break;
            excavator.SetJointOverride(Part.Swing, Mathf.Clamp(err / 10f, -1f, 1f) * speed * k);
            yield return new WaitForFixedUpdate();
        }
        excavator.SetJointOverride(Part.Swing, 0f);
    }

    // ================= 每幀 =================

    protected virtual void Update()
    {
        if (hud == null) return;
        HandleShortcuts();
        hud.SetLockState(excavator.HydraulicLocked);
        if (phase != Phase.Boarding && phase != Phase.Working && phase != Phase.Lock) return;

        UpdateGeometry();
        float now = Time.time;
        var course = Course;

        if (phase == Phase.Boarding)
        {
            float t = now - boardingStart;
            hud.SetTimer($"上機 {UiFactory.FormatTime(t)} / {UiFactory.FormatTime(boardingTimeLimit)}");
            hud.SetInstruction("駛出停車格（兩分鐘內）");
            hud.SetStatus(PostureStatus());
            if (!course.StallRect.Contains(center))
            {
                phase = Phase.Working;
                workStart = now;
                Say("start", "開始計時。", true);
                OnWorkStarted();
            }
            else if (t > boardingTimeLimit)
            {
                boardingTimeout = true;
                AddEvent("違規", "上機後逾 2 分鐘仍未將機具駛出停車格");
                Finish("上機後逾 2 分鐘未駛出停車格（逕以不及格論）");
                return;
            }
            MonitorCommon();
            return;
        }

        if (phase == Phase.Working)
        {
            float t = now - workStart, left = WorkTimeLimit - t;
            hud.SetTimer($"作業 {UiFactory.FormatTime(t)}　剩 {UiFactory.FormatTime(left)}");
            if (!oneMinuteWarned && left <= 60f) { oneMinuteWarned = true; Say("oneMinute", "剩餘一分鐘", false); }
            if (left <= 0f)
            {
                workTimeout = true;
                AddEvent("違規", $"未在 {Mathf.RoundToInt(WorkTimeLimit / 60f)} 分鐘內完成");
                Say("timeout", "時間到", true);
                Finish("作業時間超過限制");
                return;
            }
            MonitorCommon();
            OnWorkUpdate(now);

            // 回停車格、挖斗平降至地面 → 停止計時
            if (CanFinishInStall && t > 5f && StationCourse.AllInside(course.StallRect, footprint) && Stopped &&
                excavator.BucketClearance < groundTolerance)
            {
                workEnd = now;
                bucketDown = true;
                finalInStall = true;
                phase = Phase.Lock;
                lockStart = now;
                hud.SetInstruction("引擎怠速並液壓鎖制\n（按「液壓鎖制」或空白鍵）");
                Say("lock", "停止計時。請將引擎怠速並液壓鎖制。", true);
            }
            return;
        }

        // 液壓鎖制
        hud.SetTimer($"作業 {UiFactory.FormatTime(workEnd - workStart)}（已停止計時）");
        hud.SetStatus($"等待液壓鎖制　{UiFactory.FormatTime(lockWaitTime - (now - lockStart))}");
        if (excavator.HydraulicLocked) { lockDone = true; Finish("完成"); }
        else if (now - lockStart > lockWaitTime) { AddEvent("程序", "未實施液壓鎖制"); Finish("完成（未液壓鎖制）"); }
    }

    void UpdateGeometry()
    {
        var course = Course;
        for (int i = 0; i < 2; i++)
        {
            excavator.GetTrackCorners(i, cornerTmp);
            for (int k = 0; k < 4; k++) footprint[i * 4 + k] = course.ToLocal(cornerTmp[k]);
        }
        center = course.ToLocal(excavator.FootprintCenter);
    }

    protected bool Stopped => Mathf.Abs(excavator.ForwardSpeed) < stoppedSpeed && Mathf.Abs(excavator.YawRate) < 3f;
    protected bool Moving => Mathf.Abs(excavator.ForwardSpeed) > movingSpeed || Mathf.Abs(excavator.YawRate) > 5f;
    protected bool InTestArea => Course.TestRect.Contains(center);

    void MonitorCommon()
    {
        // 挖臂、挖斗碰撞履帶
        bool onTrack = excavator.ArmTouchingTrack;
        if (onTrack && !armOnTrack)
        {
            trackHitCount++;
            AddEvent("危險動作", "挖斗或挖臂碰撞履帶");
            Warn("挖斗碰撞履帶！", "trackHit", "挖斗碰撞履帶");
        }
        armOnTrack = onTrack;

        // 挖斗（含臂）拖犁地面：觸地或插在土裡時移動履帶
        bool touch = Mathf.Min(excavator.BucketClearance, excavator.ArmClearance) < groundTolerance || (soil != null && soil.InSoil);
        bool drag = touch && Moving && phase == Phase.Working;
        if (drag && !dragging)
        {
            dragCount++;
            AddEvent("損壞機具", "挖斗觸地（或在土中）時移動履帶拖行");
            Warn("挖斗拖地！", "drag", "挖斗著地時不可移動履帶");
        }
        dragging = drag;

        // 挖斗大力撞擊地面
        bool grounded = excavator.BucketClearance < groundTolerance;
        bool overSoil = soil != null && soil.OverSoil;
        if (detectBucketImpact && grounded && !bucketGrounded && !overSoil && -excavator.BucketVelocity.y > bucketImpactSpeed)
        {
            impactCount++;
            AddEvent("危險動作", "挖斗大力撞擊地面");
            Warn("危險動作：挖斗大力觸地！", "impact", "危險動作，挖斗大力觸地");
        }
        bucketGrounded = grounded;

        // 超出作業範圍
        bool outside = !StationCourse.AllInside(Course.WorkRect, footprint);
        if (outside && !outOfArea)
        {
            outOfAreaCount++;
            AddEvent("違規", "機具超出作業範圍");
            Warn("超出作業範圍！", "out", "超出作業範圍");
        }
        outOfArea = outside;

        // 行駛姿態（測試區以外行駛時）
        if (!InTestArea && Moving && Mathf.Abs(excavator.ForwardSpeed) > movingSpeed)
        {
            bool ok = PostureOk(out string detail);
            postureTimer = ok ? 0f : postureTimer + Time.deltaTime;
            if (postureTimer > postureGraceTime && !postureFlag)
            {
                postureFlag = true;
                postureCount++;
                AddEvent("行駛姿態", "行駛姿態不正確：" + detail);
                Warn("行駛姿態不正確！", "posture", "行駛姿態不正確，" + detail);
            }
            if (ok) postureFlag = false;
        }
        else postureTimer = 0f;
    }

    protected bool PostureOk(out string detail)
    {
        var list = new List<string>();
        if (stickCal.valid && Mathf.Abs(excavator.GetJointAngle(Part.Stick) - stickCal.angle) > stickFoldTolerance) list.Add("小臂未完全收置");
        if (bucketCal.valid && Mathf.Abs(excavator.GetJointAngle(Part.Bucket) - bucketCal.angle) > bucketCurlTolerance) list.Add("挖斗未完全收置");
        if (boomCalValid && Mathf.Abs(excavator.BucketPin.y - excavator.TrackTopY) > pinTolerance)
            list.Add(excavator.BucketPin.y > excavator.TrackTopY ? "大臂過高（連結銷高於上履帶面）" : "大臂過低（連結銷低於上履帶面）");
        detail = string.Join("、", list);
        return list.Count == 0;
    }

    protected string PostureStatus()
    {
        bool ok = PostureOk(out string detail);
        return "行駛姿態：" + (ok ? UiFactory.Colored("正確", UiFactory.PassColor) : UiFactory.Colored(detail, UiFactory.FailColor));
    }

    protected float WorkElapsed => workStart < 0f ? 0f : (workEnd >= 0f ? workEnd : Time.time) - workStart;

    protected void AddEvent(string category, string text)
    {
        float t = workStart >= 0f ? Time.time - workStart : Time.time - boardingStart;
        events.Add(new ExamEvent { time = t, category = category, text = text });
    }

    protected void Warn(string text, string key, string speech)
    {
        hud.ShowWarning(text);
        Say(key, speech, false);
    }

    protected void Say(string key, string text, bool interrupt)
    {
        if (voice != null) voice.Speak(key, text, interrupt);
    }

    // ================= 結算 =================

    protected void Finish(string reason)
    {
        if (phase == Phase.Finished) return;
        finishReason = reason;
        if (workStart >= 0f && workEnd < 0f) workEnd = Time.time;
        phase = Phase.Finished;
        excavator.DriveEnabled = false;
        excavator.ArmsEnabled = false;
        bool overall = BuildResult(out string text);
        hud.ShowResult(text);
        Say("result", overall ? "測驗結束，本站及格。" : "測驗結束，本站不及格。請查看結算畫面。", true);
    }

    // 共用評分項目
    protected Item EngineItem() => new Item("測試全程引擎未熄火", true, "模擬系統引擎不會熄火");
    protected Item PostureItem() => new Item("行駛姿態正確（完全收置小臂及挖斗、連結銷至上履帶面高度）", postureCount == 0, postureCount > 0 ? $"姿態不正確 {postureCount} 次" : "");
    protected Item StallItem() => new Item("作業後停至停車格內、挖斗平降至地面", bucketDown && finalInStall, bucketDown ? "" : "未完成");
    protected Item LockItem() => new Item("引擎怠速並液壓鎖制", lockDone, lockDone ? "" : "未液壓鎖制");
    protected Item HelmetItem() => new Item("測試全程正確配戴安全帽並繫扣安全帶", true, "模擬系統不評");
    protected bool Completed => workStart >= 0f && bucketDown && !workTimeout && !boardingTimeout;

    protected static string JoinNotes(params string[] notes)
    {
        var list = new List<string>();
        foreach (var n in notes) if (!string.IsNullOrEmpty(n)) list.Add(n);
        return string.Join("、", list);
    }

    protected static string PassFail(bool pass) => pass ? UiFactory.Colored("及格", UiFactory.PassColor) : UiFactory.Colored("不及格", UiFactory.FailColor);

    bool BuildResult(out string text)
    {
        var groups = new List<ItemGroup>();
        var summary = new StringBuilder();
        Evaluate(groups, summary);
        float workTime = WorkElapsed;
        bool timePass = Completed && workTime <= WorkTimeLimit;
        bool overall = timePass && !boardingTimeout;
        foreach (var g in groups) overall &= g.Pass;

        var sb = new StringBuilder();
        sb.AppendLine($"<size=56><b>{Title}　結算</b></size>");
        sb.AppendLine($"<size=48>本站結果：{PassFail(overall)}</size>");
        sb.AppendLine($"結束原因：{finishReason}");
        sb.AppendLine();
        sb.AppendLine("<b>【耗費時間】</b>");
        if (workStart >= 0f) sb.AppendLine($"　上機至駛出停車格：{UiFactory.FormatTime(workStart - boardingStart)}（限 2 分鐘）");
        else sb.AppendLine($"　上機至今：{UiFactory.FormatTime(Time.time - boardingStart)}（限 2 分鐘）");
        sb.AppendLine($"　測試作業時間：{UiFactory.FormatTime(workTime)}（限 {Mathf.RoundToInt(WorkTimeLimit / 60f)} 分鐘）　{PassFail(timePass)}");
        sb.AppendLine();
        if (summary.Length > 0) { sb.Append(summary); sb.AppendLine(); }

        int n = 1;
        foreach (var g in groups)
        {
            sb.AppendLine($"<b>{n++}. {g.title}</b>　{PassFail(g.Pass)}　（{(g.failLimit <= 1 ? "任 1 項不及格即不及格" : $"任 {g.failLimit} 項（含）以上不及格為不及格")}）");
            for (int i = 0; i < g.items.Count; i++)
            {
                var it = g.items[i];
                sb.Append($"　{i + 1}. {it.name}　{PassFail(it.pass)}");
                if (!string.IsNullOrEmpty(it.note)) sb.Append($"　<color=#B0B8C0>（{it.note}）</color>");
                sb.AppendLine();
            }
            sb.AppendLine();
        }
        sb.AppendLine($"<b>{n}. 標準作業時間 {Mathf.RoundToInt(WorkTimeLimit / 60f)} 分鐘</b>　{PassFail(timePass)}");
        sb.AppendLine();
        sb.AppendLine("<b>【過程紀錄】</b>（時間為出停車格後經過時間）");
        if (events.Count == 0) sb.AppendLine("　無");
        // 連續相同的紀錄合併；最多列 40 筆（文字太長畫面無法顯示）
        int shown = 0;
        for (int i = 0; i < events.Count && shown < 40; i++)
        {
            var e = events[i];
            int repeat = 1;
            while (i + 1 < events.Count && events[i + 1].category == e.category && events[i + 1].text == e.text) { repeat++; i++; }
            sb.AppendLine($"　{UiFactory.FormatTime(e.time)}　[{e.category}] {e.text}{(repeat > 1 ? $"（×{repeat}）" : "")}");
            shown++;
        }
        if (shown >= 40) sb.AppendLine("　…（其餘省略）");
        text = sb.ToString();
        return overall;
    }

    // ================= 按鈕與快捷鍵 =================

    void HandleShortcuts()
    {
        if (Input.GetKeyDown(KeyCode.H)) hud.ToggleHelp();
        if (Input.GetKeyDown(KeyCode.Escape)) { BackToSelect(); return; }
        if (phase == Phase.Finished)
        {
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) Retry();
            return;
        }
        if (Input.GetKeyDown(KeyCode.R)) ResetView();
    }

    protected void BackToSelect() => SceneFlow.BackToSelectMode();
    protected void Retry() => SceneFlow.Reload();

    protected void ResetView()
    {
        var vr = excavator.GetComponentInChildren<VRCamera>();
        if (vr != null) vr.InitializeForward();
    }

    protected void ToggleLock()
    {
        excavator.HydraulicLocked = !excavator.HydraulicLocked;
        hud.SetLockState(excavator.HydraulicLocked);
    }
}
