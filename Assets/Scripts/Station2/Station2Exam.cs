using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using Part = ExcavatorController.Part;
using Zone = Station2Course.Zone;

// 第二站「作業前檢查」測驗流程與評分（依勞動部挖掘機術科第二站評審表）
//   1. 儀表符號辨識：3 分鐘內抽測 5 題，錯 2 題（含）以上不及格
//   2. 上機後 2 分鐘內須駛出停車格，否則不及格
//   3. 動態操作 4 分鐘：出停車格開始計時，回停車格挖斗平降至地面停止計時
//      前進 → 迴旋測試區左迴旋 90° → 空挖、卸料 → 右迴旋 90° → 前進至暫停區 → 直線後退回停車格
//      → 挖斗平降至地面 → 液壓鎖制
public class Station2Exam : MonoBehaviour
{
    enum Phase { Prepare, Quiz, Boarding, Dynamic, Finished }
    enum Step { DriveToTurn, SwingLeft, AirDig, SwingRight, DriveToPause, Reverse, LowerBucket, Lock, Done }

    class ExamEvent
    {
        public float time;
        public string category;
        public string text;
    }

    class JointCal
    {
        public bool valid;
        public float angle;
    }

    // 儀表符號（依「作業前檢查儀表符號辨識表」）
    public static readonly string[] OptionNames =
    {
        "空氣濾芯", "引擎進氣壓力", "冷卻液溫度", "引擎機油溫度", "引擎機油壓力",
        "液壓油溫度", "燃油量", "液壓油濾清器", "液壓油壓力", "冷卻液面",
        "引擎機油面", "液壓油面", "充電系", "引擎時數表", "引擎機油濾清器",
    };
    // 符號 (1)~(20) 的正確答案（OptionNames 的索引，A=0 … O=14）
    public static readonly int[] AnswerKey = { 4, 0, 11, 2, 7, 14, 3, 13, 12, 10, 6, 8, 5, 7, 2, 10, 11, 1, 9, 0 };

    [Header("場景物件（空白時自動尋找）")]
    public Station2Course course;
    public ExcavatorController excavator;

    [Header("儀表符號辨識")]
    public bool includeSymbolQuiz = true;
    public Sprite[] symbolSprites = new Sprite[20];
    public int quizCount = 5;

    [Header("時間限制（秒）")]
    public float quizTimeLimit = 180f;
    public float boardingTimeLimit = 120f;
    public float dynamicTimeLimit = 240f;
    public float totalTimeLimit = 420f;
    [Tooltip("挖斗降到地面後，等待液壓鎖制的時間")]
    public float lockWaitTime = 20f;

    [Header("判定容許值")]
    public float swingTolerance = 12f;
    public float parallelTolerance = 10f;
    [Tooltip("挖斗／挖臂離地面低於此高度（Unity 單位）視為觸地")]
    public float groundTolerance = 0.12f;
    public float tiltDangerAngle = 6f;
    [Tooltip("挖斗以超過此速度（Unity 單位/秒）撞擊地面視為危險動作")]
    public float bucketImpactSpeed = 4f;
    [Tooltip("是否判定「挖斗大力觸地」（手臂全速放下就會觸發，預設關閉）")]
    public bool detectBucketImpact = false;
    public float stopGraceTime = 1f;
    public float postureGraceTime = 1.5f;
    public float stickFoldTolerance = 10f;
    public float bucketCurlTolerance = 12f;
    public float pinHeightToleranceMeters = 0.35f;
    public float stoppedSpeed = 0.15f;
    public float movingSpeed = 0.3f;

    ExamHud hud;
    VoiceGuide voice;
    Phase phase = Phase.Prepare;
    Step step = Step.DriveToTurn;

    // 時間
    float quizStart, quizEnd = -1f;
    float boardingStart, dynamicStart, dynamicEnd = -1f, stepStart;
    string finishReason = "";

    // 校正
    readonly JointCal stickCal = new JointCal();
    readonly JointCal bucketCal = new JointCal();
    bool boomCalValid;
    float pinTolerance;

    // 儀表符號
    readonly List<int> quizQuestions = new List<int>();
    readonly List<int> quizAnswers = new List<int>();
    int currentQuestion;

    // 幾何暫存
    readonly Vector2[][] trackQuads = { new Vector2[4], new Vector2[4] };
    readonly Vector2[] footprint = new Vector2[8];
    readonly Vector3[] cornerTmp = new Vector3[4];
    Vector2 center;

    // 計數與旗標
    readonly List<ExamEvent> events = new List<ExamEvent>();
    int linePressCount, coneHitCount, groundTouchCount, dragCount, trackHitCount, shakeCount;
    int wrongDirCount, stopCount, postureCount, reverseSwingCount, outOfAreaCount, wrongSwingCount;
    bool bucketGrounded, armOnTrack;
    bool pressing, touching, dragging, shaking, outOfArea, wrongDir, stopFlag, postureFlag, reverseSwing;
    float pressDuration, stopTimer, postureTimer;
    bool continuousPress, procedureViolation, boardingTimeout, dynamicTimeout;
    bool swingLeftDone, swingRightDone, airDigDone, bucketDown, finalInStall, lockDone;
    bool oneMinuteWarned;

    // 空挖
    bool digDone, dumpDone;
    float maxOpen, minOpenAfterDig, boomMin, boomMax, stickMin, stickMax;
    readonly List<string> airDigFaults = new List<string>();

    void Start()
    {
        if (course == null) course = FindObjectOfType<Station2Course>();
        if (excavator == null) excavator = FindObjectOfType<ExcavatorController>();
        if (course == null || excavator == null)
        {
            Debug.LogError("第二站：找不到場地（Station2Course）或挖土機（ExcavatorController）");
            enabled = false;
            return;
        }
        voice = VoiceGuide.EnsureInstance();

        hud = new GameObject("ExamHud").AddComponent<ExamHud>();
        hud.transform.SetParent(transform, false);
        var labels = new string[OptionNames.Length];
        for (int i = 0; i < labels.Length; i++) labels[i] = $"({(char)('A' + i)}) {OptionNames[i]}";
        hud.Build(IsStereo(), BackToMenu, ResetView, ToggleLock, Retry, labels);
        hud.SetTitle("第二站　作業前檢查");

        TrafficCone.Hit += OnConeHit;

        // 練習球池：挖斗可以挖球、倒球；碰到池壁會停住
        if (course.PoolField != null)
        {
            poolSoil = gameObject.AddComponent<BucketSoil>();
            poolSoil.excavator = excavator;
            poolSoil.fields.Add(course.PoolField);
            excavator.Obstacles.AddRange(course.PoolWalls);
        }

        StartCoroutine(Run());
    }

    BucketSoil poolSoil;

    // 挖斗在練習球池上方時，觸地、拖地等不扣分
    bool BucketOverPool => poolSoil != null && course.PoolRect.Contains(course.ToLocal(poolSoil.BucketCenter));

    void OnDestroy()
    {
        TrafficCone.Hit -= OnConeHit;
    }

    // 左右眼分割畫面是否真的看得到（沒有被全螢幕鏡頭蓋住）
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
        if (poolSoil != null) poolSoil.CalibrateOpening();
        PlaceInStall();
        yield return new WaitForSeconds(0.3f);
        hud.ShowOverlay(null);

        if (includeSymbolQuiz && HasSymbols())
            yield return RunQuiz();

        // 上機
        phase = Phase.Boarding;
        boardingStart = Time.time;
        hud.SetHudVisible(true);
        excavator.DriveEnabled = true;
        excavator.ArmsEnabled = true;
        course.SetHighlight(Zone.None);
        Say("board", "請上機，兩分鐘內將機具駛出停車格。駛出停車格後開始計時四分鐘。", true);
    }

    void PlaceInStall()
    {
        // 先把履帶中心放在停車格中心，再依整台機具長度前後置中
        Vector3 c = course.StallCenterWorld;
        excavator.Teleport(c, course.ForwardYaw);
        Vector3 fwd = course.transform.forward;
        float zMin = float.PositiveInfinity, zMax = float.NegativeInfinity;
        Vector3 fc = excavator.FootprintCenter;
        foreach (var r in excavator.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled || r is ParticleSystemRenderer) continue;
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

    // ----- 自動調整成行駛姿態，同時找出各關節「收起」的方向 -----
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

    // 大臂：讓挖斗連結銷與上履帶面齊高
    IEnumerator AlignBoom()
    {
        float speed = excavator.GetMaxSpeed(Part.Boom);
        float y0 = excavator.BucketPin.y;
        excavator.SetJointOverride(Part.Boom, speed);
        yield return new WaitForSeconds(0.3f);
        excavator.SetJointOverride(Part.Boom, 0f);
        yield return new WaitForFixedUpdate();
        float dy = excavator.BucketPin.y - y0;
        float u = course.unitsPerMeter;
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

    // ----- 儀表符號辨識 -----
    bool HasSymbols()
    {
        if (symbolSprites == null || symbolSprites.Length < AnswerKey.Length) return false;
        foreach (var s in symbolSprites) if (s == null) return false;
        return true;
    }

    IEnumerator RunQuiz()
    {
        phase = Phase.Quiz;
        var pool = new List<int>();
        for (int i = 0; i < AnswerKey.Length; i++) pool.Add(i);
        for (int i = 0; i < quizCount && pool.Count > 0; i++)
        {
            int k = Random.Range(0, pool.Count);
            quizQuestions.Add(pool[k]);
            pool.RemoveAt(k);
        }
        currentQuestion = 0;
        quizStart = Time.time;
        hud.ShowQuiz(true, OnQuizAnswer);
        ShowQuestion();
        Say("quiz", "儀表符號辨識，請在三分鐘內選出每個符號的名稱。", true);

        while (currentQuestion < quizQuestions.Count)
        {
            float left = quizTimeLimit - (Time.time - quizStart);
            hud.SetQuizTimer("剩餘 " + UiFactory.FormatTime(left));
            if (left <= 0f) break;
            if (skipQuizRequested)
            {
                // 測試用：略過儀表符號測驗（結算時顯示「本次未測」）
                quizQuestions.Clear();
                quizAnswers.Clear();
                hud.ShowQuiz(false);
                yield break;
            }
            yield return null;
        }
        quizEnd = Time.time;
        while (quizAnswers.Count < quizQuestions.Count) quizAnswers.Add(-1);
        hud.ShowQuiz(false);
        int wrong = QuizWrongCount();
        hud.ShowOverlay($"儀表符號辨識結束\n答錯 {wrong} 題，用時 {UiFactory.FormatTime(quizEnd - quizStart)}\n\n接著進行動態操作");
        yield return new WaitForSeconds(3f);
        hud.ShowOverlay(null);
    }

    void ShowQuestion()
    {
        int idx = quizQuestions[currentQuestion];
        hud.SetQuizQuestion(symbolSprites[idx], $"儀表符號辨識　第 {currentQuestion + 1} / {quizQuestions.Count} 題\n符號編號 ({idx + 1})，請選出名稱（鍵盤 A～O）");
    }

    void OnQuizAnswer(int option)
    {
        if (phase != Phase.Quiz || currentQuestion >= quizQuestions.Count) return;
        quizAnswers.Add(option);
        currentQuestion++;
        if (currentQuestion < quizQuestions.Count) ShowQuestion();
    }

    int QuizWrongCount()
    {
        int wrong = 0;
        for (int i = 0; i < quizQuestions.Count; i++)
            if (i >= quizAnswers.Count || quizAnswers[i] != AnswerKey[quizQuestions[i]]) wrong++;
        return wrong;
    }

    bool QuizTaken => quizQuestions.Count > 0;
    bool QuizPass => !QuizTaken || (QuizWrongCount() < 2 && quizEnd - quizStart <= quizTimeLimit);

    // ================= 每幀判定 =================

    void Update()
    {
        if (hud == null) return;
        HandleShortcuts();
        hud.SetLockState(excavator.HydraulicLocked);
        if (phase != Phase.Boarding && phase != Phase.Dynamic) return;

        UpdateGeometry();
        float now = Time.time;

        if (phase == Phase.Boarding)
        {
            float t = now - boardingStart;
            hud.SetTimer($"上機 {UiFactory.FormatTime(t)} / {UiFactory.FormatTime(boardingTimeLimit)}");
            hud.SetInstruction("駛出停車格（兩分鐘內）");
            hud.SetStatus(PostureStatus());
            if (!course.StallRect.Contains(center))
            {
                phase = Phase.Dynamic;
                dynamicStart = now;
                GoStep(Step.DriveToTurn);
            }
            else if (t > boardingTimeLimit)
            {
                boardingTimeout = true;
                AddEvent("違規", "上機後逾 2 分鐘仍未將機具駛出停車格");
                Finish("上機後逾 2 分鐘未駛出停車格（逕以不及格論）");
                return;
            }
            MonitorSafety(now);
            return;
        }

        // ----- 動態操作 -----
        if (dynamicEnd < 0f)
        {
            float t = now - dynamicStart;
            float left = dynamicTimeLimit - t;
            hud.SetTimer($"動態 {UiFactory.FormatTime(t)}　剩 {UiFactory.FormatTime(left)}");
            if (!oneMinuteWarned && left <= 60f)
            {
                oneMinuteWarned = true;
                Say("oneMinute", "剩餘一分鐘", false);
            }
            if (left <= 0f)
            {
                dynamicTimeout = true;
                AddEvent("違規", "未在 4 分鐘內完成動態操作");
                Say("timeout", "時間到", true);
                Finish("動態操作超過 4 分鐘");
                return;
            }
        }
        else
        {
            hud.SetTimer($"動態 {UiFactory.FormatTime(dynamicEnd - dynamicStart)}（已停止計時）");
        }

        MonitorSafety(now);
        MonitorDriving(now);
        UpdateSteps(now);
    }

    void UpdateGeometry()
    {
        for (int i = 0; i < 2; i++)
        {
            excavator.GetTrackCorners(i, cornerTmp);
            for (int k = 0; k < 4; k++)
            {
                trackQuads[i][k] = course.ToLocal(cornerTmp[k]);
                footprint[i * 4 + k] = trackQuads[i][k];
            }
        }
        center = course.ToLocal(excavator.FootprintCenter);
    }

    bool Stopped => Mathf.Abs(excavator.ForwardSpeed) < stoppedSpeed && Mathf.Abs(excavator.YawRate) < 3f;
    bool Moving => Mathf.Abs(excavator.ForwardSpeed) > movingSpeed;
    float BucketGap => excavator.BucketLowestY - course.GroundY;
    float LowestGap => Mathf.Min(excavator.BucketLowestY, excavator.ArmLowestY) - course.GroundY;

    // 壓線、觸地、車身晃動、超出作業範圍（上機後全程檢查）
    void MonitorSafety(float now)
    {
        // 壓線
        bool press = false;
        Station2Course.Segment seg = default;
        for (int i = 0; i < 2 && !press; i++) press = course.QuadTouchesLines(trackQuads[i], out seg);
        if (press && !pressing)
        {
            linePressCount++;
            AddEvent("壓線", $"履帶壓到{seg.name}（{course.DescribeLocation(center)}）");
            Warn("壓線！", "line", "壓線");
        }
        pressing = press;
        pressDuration = press ? pressDuration + Time.deltaTime : 0f;
        if (!continuousPress && (pressDuration > 3f || linePressCount >= 3))
        {
            continuousPress = true;
            AddEvent("危險動作", "行駛過程連續壓線");
        }

        // 挖臂、挖斗觸地（最後放下挖斗時除外）
        if ((step < Step.LowerBucket || phase == Phase.Boarding) && !BucketOverPool)
        {
            bool touch = LowestGap < groundTolerance;
            if (touch && !touching)
            {
                groundTouchCount++;
                AddEvent("觸地", $"挖臂或挖斗觸及地面（{course.DescribeLocation(center)}）");
                Warn("挖斗觸地！", "ground", "挖斗觸地");
            }
            touching = touch;
            bool drag = touch && Moving;
            if (drag && !dragging)
            {
                dragCount++;
                AddEvent("損壞機具", "挖斗拖犁地面");
            }
            dragging = drag;
        }

        // 挖斗大力撞擊地面（危險動作，全程檢查）
        bool grounded = BucketGap < groundTolerance;
        if (detectBucketImpact && grounded && !bucketGrounded && !BucketOverPool && -excavator.BucketVelocity.y > bucketImpactSpeed)
        {
            shakeCount++;
            AddEvent("危險動作", "挖斗大力撞擊地面，車身晃動");
            Warn("危險動作：挖斗大力觸地！", "impact", "危險動作，挖斗大力觸地");
        }
        bucketGrounded = grounded;

        // 挖臂、挖斗碰撞履帶
        bool onTrack = excavator.ArmTouchingTrack;
        if (onTrack && !armOnTrack) OnBucketHitTrack();
        armOnTrack = onTrack;

        // 車身晃動
        bool shake = excavator.TiltAngle > tiltDangerAngle;
        if (shake && !shaking)
        {
            shakeCount++;
            AddEvent("危險動作", $"車身晃動（傾斜 {excavator.TiltAngle:0} 度）");
            Warn("危險動作：車身晃動！", "shake", "危險動作，車身晃動");
        }
        shaking = shake;

        // 超出作業範圍
        bool outside = !Station2Course.AllInside(course.WorkRect, footprint);
        if (outside && !outOfArea)
        {
            outOfAreaCount++;
            AddEvent("違規", "機具超出作業範圍");
            Warn("超出作業範圍！", "out", "超出作業範圍");
        }
        outOfArea = outside;
    }

    // 前進／後退／停駛、行駛姿態、後退時迴旋
    void MonitorDriving(float now)
    {
        bool travelStep = step == Step.DriveToTurn || step == Step.DriveToPause || step == Step.Reverse;
        if (!travelStep) { stopTimer = 0f; postureTimer = 0f; return; }

        Zone z = course.ZoneAt(center);
        bool exempt = z == Zone.TurnArea || z == Zone.Pause || z == Zone.Stall;

        if (!exempt)
        {
            bool wrong = step == Step.Reverse ? excavator.ForwardSpeed > 0.4f : excavator.ForwardSpeed < -0.4f;
            if (wrong && !wrongDir)
            {
                wrongDirCount++;
                AddEvent("行駛", step == Step.Reverse ? "後退行駛時前進" : "前進行駛時後退");
                Warn(step == Step.Reverse ? "後退時不可前進！" : "前進時不可後退！", "dir", step == Step.Reverse ? "後退時不可前進" : "前進時不可後退");
            }
            wrongDir = wrong;

            bool idle = Stopped && Mathf.Abs(excavator.LeftInput) < 0.01f && Mathf.Abs(excavator.RightInput) < 0.01f;
            stopTimer = idle ? stopTimer + Time.deltaTime : 0f;
            if (stopTimer > stopGraceTime && !stopFlag)
            {
                stopFlag = true;
                stopCount++;
                AddEvent("行駛", $"行駛中停駛（兩側履帶同時靜止，{course.DescribeLocation(center)}）");
                Warn("行駛中不可停駛！", "stop", "行駛中不可停駛");
            }
            if (!idle) stopFlag = false;
        }
        else
        {
            stopTimer = 0f;
            wrongDir = false;
        }

        // 行駛姿態（測試區以外）
        if (z != Zone.TurnArea && Moving)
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

        // 後退時不可迴旋上機體
        if (step == Step.Reverse)
        {
            bool swung = Mathf.Abs(excavator.RelativeSwingYaw) > parallelTolerance + 5f;
            if (swung && !reverseSwing)
            {
                reverseSwingCount++;
                AddEvent("後退", "後退行駛時迴旋上機體");
                Warn("後退時不可迴旋上機體！", "revSwing", "後退時不可迴旋上機體");
            }
            reverseSwing = swung;
        }
    }

    bool PostureOk(out string detail)
    {
        var sb = new List<string>();
        if (stickCal.valid && Mathf.Abs(excavator.GetJointAngle(Part.Stick) - stickCal.angle) > stickFoldTolerance) sb.Add("小臂未完全收置");
        if (bucketCal.valid && Mathf.Abs(excavator.GetJointAngle(Part.Bucket) - bucketCal.angle) > bucketCurlTolerance) sb.Add("挖斗未完全收置");
        if (boomCalValid && Mathf.Abs(excavator.BucketPin.y - excavator.TrackTopY) > pinTolerance)
            sb.Add(excavator.BucketPin.y > excavator.TrackTopY ? "大臂過高（連結銷高於上履帶面）" : "大臂過低（連結銷低於上履帶面）");
        detail = string.Join("、", sb);
        return sb.Count == 0;
    }

    string PostureStatus()
    {
        bool ok = PostureOk(out string detail);
        return "行駛姿態：" + (ok ? UiFactory.Colored("正確", UiFactory.PassColor) : UiFactory.Colored(detail, UiFactory.FailColor));
    }

    string SwingText(float yaw)
    {
        if (Mathf.Abs(yaw) < 1f) return "正前方";
        return (yaw < 0f ? "左 " : "右 ") + Mathf.Abs(yaw).ToString("0") + "°";
    }

    // ----- 動態操作步驟 -----
    void GoStep(Step s)
    {
        step = s;
        stepStart = Time.time;
        switch (s)
        {
            case Step.DriveToTurn:
                hud.SetInstruction("前進行駛至迴旋測試區並停車");
                course.SetHighlight(Zone.TurnArea);
                Say("s1", "開始計時。保持行駛姿態，前進至迴旋測試區停車。", true);
                break;
            case Step.SwingLeft:
                hud.SetInstruction("上機體向左迴旋 90 度");
                course.SetHighlight(Zone.AirDig);
                Say("s2", "請將上機體向左迴旋九十度，對準空挖測試區。", true);
                break;
            case Step.AirDig:
                hud.SetInstruction("空挖：大臂、小臂、挖斗連續動作\n先空挖再卸料，再收回行駛姿態");
                digDone = dumpDone = false;
                maxOpen = 0f; minOpenAfterDig = float.PositiveInfinity;
                boomMin = boomMax = excavator.GetJointAngle(Part.Boom);
                stickMin = stickMax = excavator.GetJointAngle(Part.Stick);
                Say("s3", "進行空挖。挖斗齒要低於視線高度，且不可碰到地面。先空挖，再卸料，完成後收回行駛姿態。", true);
                break;
            case Step.SwingRight:
                hud.SetInstruction("上機體向右迴旋 90 度，回到前進方向");
                course.SetHighlight(Zone.None);
                Say("s4", "請將上機體向右迴旋九十度，回到前進方向。", true);
                break;
            case Step.DriveToPause:
                hud.SetInstruction("前進行駛至暫停區，上機體與履帶平行");
                course.SetHighlight(Zone.Pause);
                Say("s5", "保持行駛姿態，前進至暫停區停車。", true);
                break;
            case Step.Reverse:
                hud.SetInstruction("直線後退至停車格（不可迴旋上機體）");
                course.SetHighlight(Zone.Stall);
                Say("s6", "請直線後退回停車格，後退時不可迴旋上機體。", true);
                break;
            case Step.LowerBucket:
                hud.SetInstruction("在停車格內將挖斗平降至地面");
                course.SetHighlight(Zone.Stall);
                Say("s7", "請將挖斗平降至地面。", true);
                break;
            case Step.Lock:
                hud.SetInstruction("引擎怠速並液壓鎖制\n（按「液壓鎖制」或空白鍵）");
                course.SetHighlight(Zone.None);
                Say("s8", "停止計時。請將引擎怠速並液壓鎖制。", true);
                break;
        }
    }

    void UpdateSteps(float now)
    {
        bool stopped = Stopped;
        float yaw = excavator.RelativeSwingYaw;
        bool inTurn = course.TurnRect.Contains(center);
        bool swingIdle = Mathf.Abs(excavator.GetCommand(Part.Swing)) < 0.01f;

        switch (step)
        {
            case Step.DriveToTurn:
                hud.SetStatus(PostureStatus());
                if (Station2Course.AllInside(course.TurnRect, footprint) && stopped) GoStep(Step.SwingLeft);
                else if (Station2Course.AllInside(course.PauseRect, footprint))
                {
                    Procedure("未完成迴旋及空挖測試就前往暫停區");
                    GoStep(Step.DriveToPause);
                }
                break;

            case Step.SwingLeft:
                hud.SetStatus($"迴旋角度：{SwingText(yaw)}（目標：左 90°）");
                if (!inTurn) { Procedure("未在迴旋測試區完成迴旋"); GoStep(Step.DriveToPause); break; }
                if (yaw > 30f && wrongSwingCount == 0)
                {
                    wrongSwingCount++;
                    AddEvent("迴旋", "迴旋方向錯誤（應先向左迴旋）");
                    Warn("方向錯誤：請向左迴旋！", "swingDir", "方向錯誤，請向左迴旋");
                }
                if (Mathf.Abs(yaw + 90f) <= swingTolerance && swingIdle)
                {
                    swingLeftDone = true;
                    GoStep(Step.AirDig);
                }
                break;

            case Step.AirDig:
                if (!inTurn) { Procedure("空挖時機具離開迴旋測試區"); GoStep(Step.DriveToPause); break; }
                UpdateAirDig(yaw);
                break;

            case Step.SwingRight:
                hud.SetStatus($"迴旋角度：{SwingText(yaw)}（目標：正前方）");
                if (!inTurn) { Procedure("未在迴旋測試區完成迴旋"); GoStep(Step.DriveToPause); break; }
                if (Mathf.Abs(yaw) <= parallelTolerance && swingIdle)
                {
                    swingRightDone = true;
                    GoStep(Step.DriveToPause);
                }
                break;

            case Step.DriveToPause:
                hud.SetStatus(PostureStatus() + $"　上機體：{SwingText(yaw)}");
                if (Station2Course.AllInside(course.PauseRect, footprint) && stopped)
                {
                    if (Mathf.Abs(yaw) <= parallelTolerance) GoStep(Step.Reverse);
                    else hud.SetInstruction("請將上機體與履帶平行");
                }
                else if (Station2Course.AllInside(course.StallRect, footprint))
                {
                    Procedure("未行駛至暫停區");
                    GoStep(Step.LowerBucket);
                }
                break;

            case Step.Reverse:
                hud.SetStatus(PostureStatus() + $"　上機體：{SwingText(yaw)}");
                if (Station2Course.AllInside(course.StallRect, footprint) && stopped) GoStep(Step.LowerBucket);
                break;

            case Step.LowerBucket:
                hud.SetStatus($"挖斗離地：{Mathf.Max(0f, BucketGap) / course.unitsPerMeter * 100f:0} 公分");
                if (BucketGap < groundTolerance && stopped)
                {
                    dynamicEnd = now;
                    bucketDown = true;
                    finalInStall = Station2Course.AllInside(course.StallRect, footprint);
                    GoStep(Step.Lock);
                }
                break;

            case Step.Lock:
                hud.SetStatus($"等待液壓鎖制　{UiFactory.FormatTime(lockWaitTime - (now - stepStart))}");
                if (excavator.HydraulicLocked)
                {
                    lockDone = true;
                    Finish("完成");
                }
                else if (now - stepStart > lockWaitTime)
                {
                    AddEvent("程序", "未實施液壓鎖制");
                    Finish("完成（未液壓鎖制）");
                }
                break;
        }
    }

    // 空挖：挖斗先「收」（空挖）再「開」（卸料），大臂、小臂需一起動作，最後收回行駛姿態
    void UpdateAirDig(float yaw)
    {
        float bucketAngle = excavator.GetJointAngle(Part.Bucket);
        float open = bucketCal.valid ? Mathf.Abs(bucketAngle - bucketCal.angle) : Mathf.Abs(bucketAngle);
        float boom = excavator.GetJointAngle(Part.Boom), stick = excavator.GetJointAngle(Part.Stick);
        boomMin = Mathf.Min(boomMin, boom); boomMax = Mathf.Max(boomMax, boom);
        stickMin = Mathf.Min(stickMin, stick); stickMax = Mathf.Max(stickMax, stick);
        bool atDigArea = Mathf.Abs(yaw + 90f) <= swingTolerance + 8f;

        // 空挖（收斗）到卸料完成之間，挖斗齒須低於駕駛平視高度
        bool digging = maxOpen >= 30f && maxOpen - open >= 5f;
        // （挖斗完全收起時齒尖朝上，不列入計算）
        if ((digging || digDone) && !dumpDone && open >= 15f && excavator.BucketTeeth.y > excavator.EyeHeight) AirDigFault("挖斗齒高於駕駛平視高度");
        if (BucketGap < groundTolerance) AirDigFault("空挖時挖斗觸及地面");

        if (!digDone)
        {
            maxOpen = Mathf.Max(maxOpen, open);
            if (maxOpen >= 30f && open <= maxOpen - 20f)
            {
                digDone = true;
                minOpenAfterDig = open;
                if (!atDigArea) AirDigFault("空挖位置不在空挖測試區");
                Say("dig", "空挖完成，請卸料。", true);
            }
        }
        else if (!dumpDone)
        {
            minOpenAfterDig = Mathf.Min(minOpenAfterDig, open);
            if (open >= minOpenAfterDig + 20f)
            {
                dumpDone = true;
                if (!atDigArea) AirDigFault("卸料位置不在空挖測試區");
                Say("dump", "卸料完成，請收回行駛姿態。", true);
            }
        }

        bool postureOk = PostureOk(out string detail);
        string mark(bool b) => b ? UiFactory.Colored("○", UiFactory.PassColor) : UiFactory.Colored("╳", UiFactory.FailColor);
        hud.SetStatus($"空挖 {mark(digDone)}　卸料 {mark(dumpDone)}　行駛姿態 {mark(postureOk)}　迴旋 {SwingText(yaw)}");

        if (dumpDone && postureOk)
        {
            if (boomMax - boomMin < 5f || stickMax - stickMin < 10f) AirDigFault("大臂、小臂及挖斗未做連續動作");
            airDigDone = true;
            GoStep(Step.SwingRight);
        }
        else if ((!digDone || !dumpDone) && Mathf.Abs(yaw) < parallelTolerance && Time.time - stepStart > 1f)
        {
            // 還沒完成空挖就轉回正前方
            AirDigFault("空挖未完成即迴旋回正");
            swingRightDone = true;
            GoStep(Step.DriveToPause);
        }
    }

    void AirDigFault(string text)
    {
        if (airDigFaults.Contains(text)) return;
        airDigFaults.Add(text);
        AddEvent("空挖", text);
        Warn(text, "airdig" + airDigFaults.Count, text);
    }

    void Procedure(string text)
    {
        procedureViolation = true;
        AddEvent("違規", text);
        Warn(text, "proc", text);
    }

    void OnConeHit(TrafficCone cone, string part)
    {
        if (phase != Phase.Boarding && phase != Phase.Dynamic) return;
        coneHitCount++;
        AddEvent("碰撞", $"{part}碰撞交通錐（{course.DescribeLocation(course.ToLocal(cone.transform.position))}）");
        Warn("碰撞交通錐！", "cone", "碰撞交通錐");
    }

    void OnBucketHitTrack()
    {
        if (phase != Phase.Boarding && phase != Phase.Dynamic) return;
        trackHitCount++;
        AddEvent("損壞機具", "挖斗碰撞履帶");
        Warn("挖斗碰撞履帶！", "trackHit", "挖斗碰撞履帶");
    }

    void AddEvent(string category, string text)
    {
        float t = phase == Phase.Dynamic ? Time.time - dynamicStart : Time.time - boardingStart;
        events.Add(new ExamEvent { time = t, category = category, text = text });
    }

    void Warn(string text, string key, string speech)
    {
        hud.ShowWarning(text);
        Say(key, speech, false);
    }

    void Say(string key, string text, bool interrupt)
    {
        if (voice != null) voice.Speak(key, text, interrupt);
    }

    // ================= 結算 =================

    void Finish(string reason)
    {
        if (phase == Phase.Finished) return;
        finishReason = reason;
        if (phase == Phase.Dynamic && dynamicEnd < 0f) dynamicEnd = Time.time;
        phase = Phase.Finished;
        step = Step.Done;
        excavator.DriveEnabled = false;
        excavator.ArmsEnabled = false;
        course.SetHighlight(Zone.None);

        bool overall = BuildResult(out string text);
        hud.ShowResult(text);
        Say("result", overall ? "測驗結束，本站及格。" : "測驗結束，本站不及格。請查看結算畫面。", true);
    }

    struct Item
    {
        public string name;
        public bool pass;
        public string note;
        public Item(string name, bool pass, string note = "") { this.name = name; this.pass = pass; this.note = note; }
    }

    bool BuildResult(out string text)
    {
        bool completed = dynamicStart > 0f && bucketDown && !dynamicTimeout && !boardingTimeout;
        float dynTime = dynamicStart > 0f ? dynamicEnd - dynamicStart : 0f;
        float quizTime = QuizTaken ? quizEnd - quizStart : 0f;
        bool conesKnocked = false;
        foreach (var c in course.Cones) if (c != null && c.IsKnockedOver) conesKnocked = true;

        // 技能標準
        var skills = new List<Item>
        {
            new Item("測試全程引擎未熄火", true, "模擬系統引擎不會熄火"),
            new Item("行駛姿態正確（小臂、挖斗完全收置，連結銷與上履帶面齊高）", postureCount == 0, postureCount > 0 ? $"姿態不正確 {postureCount} 次" : ""),
            new Item("迴旋測試區動作正確（左、右迴旋 90 度各一次）", swingLeftDone && swingRightDone && wrongSwingCount == 0,
                (swingLeftDone ? "" : "未完成左迴旋 ") + (swingRightDone ? "" : "未完成右迴旋 ") + (wrongSwingCount > 0 ? "迴旋方向錯誤" : "")),
            new Item("空挖測試區動作正確（連續動作、齒低於平視高度不觸地、先空挖再卸料、回行駛姿態）", airDigDone && airDigFaults.Count == 0,
                airDigDone ? string.Join("、", airDigFaults) : "未完成空挖" + (airDigFaults.Count > 0 ? "：" + string.Join("、", airDigFaults) : "")),
            new Item("履帶未壓線、未碰撞交通錐、後退無迴旋上機體、挖臂與挖斗未觸地", linePressCount == 0 && coneHitCount == 0 && reverseSwingCount == 0 && groundTouchCount == 0,
                JoinNotes(linePressCount > 0 ? $"壓線 {linePressCount} 次" : "", coneHitCount > 0 ? $"碰撞交通錐 {coneHitCount} 次" : "",
                          reverseSwingCount > 0 ? $"後退迴旋 {reverseSwingCount} 次" : "", groundTouchCount > 0 ? $"觸地 {groundTouchCount} 次" : "")),
            new Item("前進時不後退、後退時不前進、無停駛", wrongDirCount == 0 && stopCount == 0,
                JoinNotes(wrongDirCount > 0 ? $"方向錯誤 {wrongDirCount} 次" : "", stopCount > 0 ? $"停駛 {stopCount} 次" : "")),
            new Item("作業後履帶停至停車格內、挖斗平降至地面", bucketDown && finalInStall, bucketDown ? (finalInStall ? "" : "履帶未完全在停車格內") : "未完成"),
            new Item("引擎怠速並液壓鎖制", lockDone, lockDone ? "" : "未液壓鎖制"),
        };
        int skillFails = 0;
        foreach (var s in skills) if (!s.pass) skillFails++;
        bool skillPass = completed && skillFails < 2 && dynTime <= dynamicTimeLimit;

        // 工作安全標準
        var safety = new List<Item>
        {
            new Item("無危險動作（如跳車、行駛過程連續壓線…）", shakeCount == 0 && !continuousPress,
                JoinNotes(shakeCount > 0 ? $"車身晃動 {shakeCount} 次" : "", continuousPress ? "連續壓線" : "")),
            new Item("無損壞機具或設備（如挖碰履帶、挖斗端拖犁地面…）", trackHitCount == 0 && dragCount == 0 && !conesKnocked,
                JoinNotes(trackHitCount > 0 ? $"挖斗碰履帶 {trackHitCount} 次" : "", dragCount > 0 ? $"拖犁地面 {dragCount} 次" : "", conesKnocked ? "撞倒交通錐" : "")),
            new Item("無本題以外之違規操作（未依程序及路線、超出作業範圍…）", !procedureViolation && outOfAreaCount == 0 && !boardingTimeout,
                JoinNotes(procedureViolation ? "未依操作程序" : "", outOfAreaCount > 0 ? "超出作業範圍" : "", boardingTimeout ? "逾 2 分鐘未駛出停車格" : "")),
            new Item("測試全程正確配戴安全帽並繫扣安全帶", true, "模擬系統不評"),
        };
        bool safetyPass = true;
        foreach (var s in safety) if (!s.pass) safetyPass = false;

        bool timePass = completed && (QuizTaken ? quizTime <= quizTimeLimit : true) && dynTime <= dynamicTimeLimit;
        bool overall = QuizPass && skillPass && safetyPass && timePass && !boardingTimeout;

        var sb = new StringBuilder();
        sb.AppendLine($"<size=56><b>第二站　作業前檢查　結算</b></size>");
        sb.AppendLine($"<size=48>本站結果：{PassFail(overall)}</size>");
        sb.AppendLine($"結束原因：{finishReason}");
        sb.AppendLine();
        sb.AppendLine("<b>【耗費時間】</b>");
        if (QuizTaken) sb.AppendLine($"　儀表符號辨識：{UiFactory.FormatTime(quizTime)}（限 3 分鐘）");
        if (dynamicStart > 0f) sb.AppendLine($"　上機至駛出停車格：{UiFactory.FormatTime(dynamicStart - boardingStart)}（限 2 分鐘）");
        else sb.AppendLine($"　上機至今：{UiFactory.FormatTime(Time.time - boardingStart)}（限 2 分鐘）");
        sb.AppendLine($"　動態操作：{UiFactory.FormatTime(dynTime)}（限 4 分鐘）");
        sb.AppendLine($"　標準作業時間合計：{UiFactory.FormatTime(quizTime + dynTime)}（限 7 分鐘）　{PassFail(timePass)}");
        sb.AppendLine();
        sb.AppendLine($"<b>【是否壓線】</b>　{(linePressCount == 0 ? UiFactory.Colored("無壓線", UiFactory.PassColor) : UiFactory.Colored($"壓線 {linePressCount} 次", UiFactory.FailColor))}");
        sb.AppendLine($"<b>【危險動作】</b>　{(shakeCount + trackHitCount + dragCount == 0 && !continuousPress ? UiFactory.Colored("無", UiFactory.PassColor) : UiFactory.Colored("有（詳見下方紀錄）", UiFactory.FailColor))}");
        sb.AppendLine();

        sb.AppendLine($"<b>1. 儀表符號辨識</b>　{(QuizTaken ? PassFail(QuizPass) : "（本次未測）")}");
        if (QuizTaken)
        {
            for (int i = 0; i < quizQuestions.Count; i++)
            {
                int q = quizQuestions[i];
                int a = i < quizAnswers.Count ? quizAnswers[i] : -1;
                bool ok = a == AnswerKey[q];
                string ans = a < 0 ? "未作答" : $"({(char)('A' + a)}) {OptionNames[a]}";
                sb.AppendLine($"　符號 ({q + 1})：{ans}　{(ok ? UiFactory.Colored("○", UiFactory.PassColor) : UiFactory.Colored($"╳　正解 ({(char)('A' + AnswerKey[q])}) {OptionNames[AnswerKey[q]]}", UiFactory.FailColor))}");
            }
            sb.AppendLine("　（錯誤 2 項含以上或超過 3 分鐘為不及格）");
        }
        sb.AppendLine();

        sb.AppendLine($"<b>2. 技能標準要求</b>　{PassFail(skillPass)}　（任 2 項不及格或超過 4 分鐘為不及格）");
        AppendItems(sb, skills);
        sb.AppendLine();
        sb.AppendLine($"<b>3. 工作安全標準</b>　{PassFail(safetyPass)}　（任 1 項不及格即不及格）");
        AppendItems(sb, safety);
        sb.AppendLine();
        sb.AppendLine($"<b>4. 標準作業時間合計 7 分鐘</b>　{PassFail(timePass)}");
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

    static string JoinNotes(params string[] notes)
    {
        var list = new List<string>();
        foreach (var n in notes) if (!string.IsNullOrEmpty(n)) list.Add(n);
        return string.Join("、", list);
    }

    static void AppendItems(StringBuilder sb, List<Item> items)
    {
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            sb.Append($"　{i + 1}. {it.name}　{PassFail(it.pass)}");
            if (!string.IsNullOrEmpty(it.note)) sb.Append($"　<color=#B0B8C0>（{it.note}）</color>");
            sb.AppendLine();
        }
    }

    static string PassFail(bool pass) => pass ? UiFactory.Colored("及格", UiFactory.PassColor) : UiFactory.Colored("不及格", UiFactory.FailColor);

    // ================= 按鈕 =================

    // ================= 鍵盤快捷鍵（電腦測試用） =================

    bool skipQuizRequested;

    void HandleShortcuts()
    {
        if (Input.GetKeyDown(KeyCode.H)) hud.ToggleHelp();
        if (Input.GetKeyDown(KeyCode.Escape)) { BackToMenu(); return; }

        if (phase == Phase.Quiz)
        {
            if (Input.GetKeyDown(KeyCode.Tab)) skipQuizRequested = true;
            // A～O 選答案
            for (int i = 0; i < OptionNames.Length; i++)
                if (Input.GetKeyDown(KeyCode.A + i)) { OnQuizAnswer(i); break; }
            return;
        }
        if (phase == Phase.Finished)
        {
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) Retry();
            return;
        }
        if (Input.GetKeyDown(KeyCode.R)) ResetView();
    }

    void BackToMenu() => SceneFlow.BackToSelectMode();
    void Retry() => SceneManager.LoadScene(SceneManager.GetActiveScene().name);

    void ResetView()
    {
        var vr = excavator.GetComponentInChildren<VRCamera>();
        if (vr != null) vr.InitializeForward();
    }

    void ToggleLock()
    {
        excavator.HydraulicLocked = !excavator.HydraulicLocked;
        hud.SetLockState(excavator.HydraulicLocked);
    }
}
