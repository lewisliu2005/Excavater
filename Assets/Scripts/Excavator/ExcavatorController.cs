using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// 挖土機控制：接收 ESP32 的 UDP 資料，控制履帶行走與四個關節
// 資料格式（逗號分隔 6 個數值）：L,R,小臂,迴旋,大臂,挖斗
//   L / R ：左右履帶踏板（0~4095）。trackBackwardStart ~ trackForwardStart（預設 1800~2100）不動，
//           超過 2100 前進、低於 1800 後退，離越遠越快
//   其餘   ：armDeadLow ~ armDeadHigh（預設 1000~2000）為不動區，超出越多速度越快
// 鍵盤（電腦測試用，按鍵說明見 KeyboardHelp）：
//   行駛：↑↓ 前進後退、←→ 原地轉向；Q/A 左履帶前進後退、E/D 右履帶前進後退
//   手臂：J/L 迴旋左右、I/K 大臂上升下降、U/O 小臂收回伸出、N/M 挖斗收回張開
//   按住左 Shift 慢速微調；空白鍵 液壓鎖制
//
// 手臂控制方式（kinematicArms）：
//   開啟（預設）：由程式直接轉動關節，角度精準、行駛時不會下垂；挖斗碰到地面或履帶會停住
//   關閉        ：使用原本的 HingeJoint 馬達（物理關節）
[RequireComponent(typeof(Rigidbody))]
public class ExcavatorController : MonoBehaviour
{
    public enum Part { Swing, Boom, Stick, Bucket }

    [System.Serializable]
    public class JointChannel
    {
        public jointcontrol joint;
        [Tooltip("數值大於不動區上限時的轉動方向（+1 或 -1）")]
        public float direction = 1f;
        [Tooltip("最大角速度（度/秒）")]
        public float maxSpeed = 30f;
        [HideInInspector] public HingeJoint hinge;

        // 程式控制關節用
        [System.NonSerialized] public Quaternion restRotation;
        [System.NonSerialized] public Vector3 axis = Vector3.right;
        [System.NonSerialized] public bool useLimits;
        [System.NonSerialized] public float minAngle, maxAngle;
        [System.NonSerialized] public float angle;
    }

    [Header("關節（迴旋 / 大臂 / 小臂 / 挖斗）")]
    public JointChannel swing = new JointChannel { direction = 1f, maxSpeed = 25f };
    public JointChannel boom = new JointChannel { direction = 1f, maxSpeed = 25f };
    public JointChannel stick = new JointChannel { direction = -1f, maxSpeed = 30f };
    public JointChannel bucket = new JointChannel { direction = -1f, maxSpeed = 70f };
    [Tooltip("由程式直接轉動關節（建議開啟）")]
    public bool kinematicArms = true;
    [Tooltip("模型比例：1 公尺 = 幾個 Unity 單位（0 表示模型不是真實比例，由挖斗大小推算）")]
    public float modelUnitsPerMeter = 0f;
    [Tooltip("挖斗平斗容量（立方公尺），模型為真實比例時使用")]
    public float bucketCapacityM3 = 0.75f;

    [Header("履帶")]
    public Animator leftTrack;
    public Animator rightTrack;
    [Tooltip("最大行駛速度（Unity 單位/秒）：踏板踩到底時的前進／後退速度，覺得太慢就調大")]
    [Range(0.5f, 30f)] public float maxTravelSpeed = 5f;
    [Tooltip("踏板剛超出不動區時就有的速度比例（0 = 從 0 慢慢加；0.3 = 一踩就有 30% 速度）")]
    [Range(0f, 1f)] public float trackMinSpeedFraction = 0.3f;
    [Tooltip("原地轉向最大角速度（度/秒）")]
    [Range(5f, 180f)] public float maxTurnRate = 30f;
    [Tooltip("加速度（Unity 單位/秒²）：數值越大，踩下踏板越快達到目標速度")]
    [Range(0.5f, 50f)] public float acceleration = 4f;
    [Tooltip("放開踏板時的減速度（Unity 單位/秒²）")]
    [Range(0.5f, 50f)] public float deceleration = 10f;
    [Tooltip("轉向加速度（度/秒²）")]
    [Range(10f, 720f)] public float turnAcceleration = 90f;

    [Header("輸入設定：履帶（L / R）")]
    [Tooltip("踏板數值超過這個值開始前進（踏板放開時約 1900~2000）")]
    public float trackForwardStart = 2100f;
    [Tooltip("踏板數值低於這個值開始後退")]
    public float trackBackwardStart = 1800f;
    [Tooltip("數值達到這個值時為最大前進速度")]
    public float trackForwardFull = 4095f;
    [Tooltip("數值降到這個值時為最大後退速度")]
    public float trackBackwardFull = 0f;
    public bool invertLeftTrack = false;
    public bool invertRightTrack = false;

    [Header("輸入設定：手臂（1000~2000 不動區）")]
    public float armDeadLow = 1000f;
    public float armDeadHigh = 2000f;
    [Tooltip("數值達到這個值時為最大速度")]
    public float armFullHigh = 3000f;
    [Tooltip("數值降到這個值時為最大速度")]
    public float armFullLow = 0f;
    [Tooltip("剛離開不動區時的速度比例")]
    [Range(0f, 1f)] public float armMinSpeedFraction = 0.2f;

    [Header("物理穩定")]
    [Tooltip("物理關節模式的馬達扭力")]
    public float jointMotorForce = 200000f;
    public int solverIterations = 30;
    public int solverVelocityIterations = 10;
    [Tooltip("鎖住車身前後左右傾斜，行駛較穩定")]
    public bool lockBodyTilt = true;

    [Header("鍵盤測試")]
    public bool keyboardControl = true;
    [Tooltip("按住左 Shift 時的速度比例")]
    [Range(0.05f, 1f)] public float keyboardSlowScale = 0.3f;
    // 鍵盤按「正向鍵」時關節角度變化的方向（依這台模型量測：大臂角度增加＝下降、小臂/挖斗角度增加＝收回、迴旋角度增加＝向右）
    [Tooltip("I 鍵（大臂上升）時大臂角度的變化方向")]
    public float keyboardBoomUpSign = -1f;
    [Tooltip("U 鍵（小臂收回）時小臂角度的變化方向")]
    public float keyboardStickInSign = 1f;
    [Tooltip("N 鍵（挖斗收回）時挖斗角度的變化方向")]
    public float keyboardBucketCurlSign = 1f;
    [Tooltip("L 鍵（向右迴旋）時迴旋角度的變化方向")]
    public float keyboardSwingRightSign = 1f;

    [Header("音效")]
    public AudioSource audioSource;
    public AudioClip idleSound;
    public float minPitch = 1f;
    public float maxPitch = 2f;
    public float minVolume = 0.5f;
    public float maxVolume = 1f;

    // ===== 狀態（給評分系統讀取） =====
    public bool HydraulicLocked { get; set; }
    public bool DriveEnabled { get; set; } = true;
    public bool ArmsEnabled { get; set; } = true;
    public float LeftInput { get; private set; }    // -1~1
    public float RightInput { get; private set; }   // -1~1
    public float ForwardSpeed { get; private set; } // 實際前進速度（負值為後退）
    public float YawRate { get; private set; }      // 度/秒，正值為右轉
    public Vector3 BucketVelocity { get; private set; }
    public bool ArmTouchingTrack { get; private set; } // 挖臂或挖斗碰到自己的履帶
    public string LastBlockReason { get; private set; } = ""; // 關節被擋住的原因（地面／履帶）

    // 地面高度（null＝平地，高度＝履帶底部）。第三、四站的土石料會改用自己的高度
    public System.Func<Vector3, float> GroundHeightAt;
    // 手臂與上機體不可穿過的物體（例如卡車），碰到時停住並觸發 ObstacleHit
    public readonly List<Collider> Obstacles = new List<Collider>();
    public event System.Action<Collider> ObstacleHit;
    public float[] LastRawValues { get; } = { 1950, 1950, 1500, 1500, 1500, 1500 };
    public Rigidbody Body => rb;

    Rigidbody rb;
    float currentSpeed;
    float currentYaw;
    readonly Dictionary<Part, float?> overrides = new Dictionary<Part, float?>();
    readonly float[] commands = new float[4];
    Vector3 lastTeeth;

    // 幾何資料（在 Awake 量測）
    readonly Vector3[] trackMin = new Vector3[2];
    readonly Vector3[] trackMax = new Vector3[2];
    Vector3 footprintCenterLocal;
    float trackBottomLocalY;
    float trackTopLocalY;
    Vector3 teethLocal;   // 挖斗齒在挖斗座標系的位置
    Vector3 swingRefLocal = Vector3.forward; // 上機體座標系中「朝前」的水平方向（模型軸向不同也能算迴旋角）
    Transform eye;
    readonly List<Collider> bucketColliders = new List<Collider>();
    readonly List<Collider> armColliders = new List<Collider>();
    readonly List<Collider> trackColliders = new List<Collider>();
    readonly List<Collider> upperColliders = new List<Collider>(); // 上機體（迴旋時一起轉動，不含手臂）
    static readonly Dictionary<Collider, Vector3[]> shapePoints = new Dictionary<Collider, Vector3[]>();

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        AutoFindReferences();
        MeasureGeometry();
        SetupPhysics();
        lastTeeth = BucketTeeth;
    }

    void SetupPhysics()
    {
        foreach (var body in GetComponentsInChildren<Rigidbody>(true))
        {
            body.solverIterations = solverIterations;
            body.solverVelocityIterations = solverVelocityIterations;
            if (body != rb) body.useGravity = false; // 上機體與手臂由關節支撐
        }
        if (lockBodyTilt) rb.constraints |= RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;

        // 挖土機自己的零件之間不產生物理碰撞（手臂碰履帶改用重疊偵測），避免把車身推走
        var mine = GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < mine.Length; i++)
            for (int k = i + 1; k < mine.Length; k++)
                if (mine[i].attachedRigidbody != mine[k].attachedRigidbody)
                    Physics.IgnoreCollision(mine[i], mine[k], true);

        if (!kinematicArms)
        {
            foreach (var ch in AllChannels()) if (ch.joint != null) ch.joint.SetMotorForce(jointMotorForce);
            return;
        }

        // 程式控制關節：記錄初始姿態與角度限制，移除 HingeJoint，手臂改為 Kinematic
        foreach (var ch in AllChannels())
        {
            if (ch.joint == null) continue;
            var t = ch.joint.transform;
            ch.restRotation = t.localRotation;
            ch.angle = 0f;
            if (ch.hinge != null)
            {
                ch.axis = ch.hinge.axis.normalized;
                ch.useLimits = ch.hinge.useLimits;
                ch.minAngle = ch.hinge.limits.min;
                ch.maxAngle = ch.hinge.limits.max;
                DestroyImmediate(ch.hinge);
                ch.hinge = null;
            }
            ch.joint.enabled = false; // 不再使用 jointcontrol 的馬達
            var body = t.GetComponent<Rigidbody>();
            if (body != null) body.isKinematic = true;
        }
    }

    void OnEnable() { UdpController.MessageReceived += OnUDPMessage; }
    void OnDisable() { UdpController.MessageReceived -= OnUDPMessage; }

    void Start()
    {
        UdpController.EnsureInstance();
        if (audioSource != null && idleSound != null)
        {
            audioSource.clip = idleSound;
            audioSource.loop = true;
            audioSource.volume = minVolume;
            audioSource.pitch = minPitch;
            audioSource.Play();
        }
    }

    // 若 Inspector 沒有指定，依物件名稱自動尋找
    void AutoFindReferences()
    {
        var joints = GetComponentsInChildren<jointcontrol>(true);
        foreach (var j in joints)
        {
            string n = j.name.ToLower();
            if (n.Contains("bigarm") || n == "boom") { if (boom.joint == null) boom.joint = j; }
            else if (n.Contains("smallarm") || n == "stick") { if (stick.joint == null) stick.joint = j; }
            else if (n.Contains("bucket")) { if (bucket.joint == null) bucket.joint = j; }
            else if (swing.joint == null) swing.joint = j;
        }
        foreach (var ch in AllChannels()) if (ch.joint != null) ch.hinge = ch.joint.GetComponent<HingeJoint>();

        foreach (var a in GetComponentsInChildren<Animator>(true))
        {
            if (leftTrack == null && a.transform.parent != null && a.transform.parent.name.Contains("Left")) leftTrack = a;
            if (rightTrack == null && a.transform.parent != null && a.transform.parent.name.Contains("Right")) rightTrack = a;
        }
        if (audioSource == null) audioSource = GetComponent<AudioSource>();
        var vr = GetComponentInChildren<VRCamera>(true);
        eye = vr != null ? vr.transform : null;
    }

    IEnumerable<JointChannel> AllChannels()
    {
        yield return swing; yield return boom; yield return stick; yield return bucket;
    }

    JointChannel Channel(Part p)
    {
        switch (p)
        {
            case Part.Swing: return swing;
            case Part.Boom: return boom;
            case Part.Stick: return stick;
            default: return bucket;
        }
    }

    void MeasureGeometry()
    {
        // 履帶外框（以本體座標表示）
        int ti = 0;
        foreach (var col in GetComponentsInChildren<Collider>(true))
        {
            if (ti >= 2 || col.isTrigger) continue;
            if (!col.transform.parent || !col.transform.parent.name.Contains("Track")) continue;
            trackColliders.Add(col);
            LocalBox(col, out Vector3 c, out Vector3 s);
            Vector3 mn = Vector3.positiveInfinity, mx = Vector3.negativeInfinity;
            for (int k = 0; k < 8; k++)
            {
                Vector3 p = transform.InverseTransformPoint(col.transform.TransformPoint(Corner(c, s, k)));
                mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p);
            }
            trackMin[ti] = mn; trackMax[ti] = mx; ti++;
        }
        if (ti < 2)
        {
            // 找不到履帶碰撞體時，用整體的估計值
            trackMin[0] = new Vector3(-3.5f, -1f, -3.5f); trackMax[0] = new Vector3(-1.2f, 1f, 3.5f);
            trackMin[1] = new Vector3(1.2f, -1f, -3.5f); trackMax[1] = new Vector3(3.5f, 1f, 3.5f);
        }
        Vector3 fmn = Vector3.Min(trackMin[0], trackMin[1]);
        Vector3 fmx = Vector3.Max(trackMax[0], trackMax[1]);
        footprintCenterLocal = (fmn + fmx) * 0.5f;
        trackBottomLocalY = fmn.y;
        trackTopLocalY = fmx.y;

        // 手臂與挖斗碰撞體
        if (bucket.joint != null)
            foreach (var col in bucket.joint.GetComponentsInChildren<Collider>(true))
                if (!col.isTrigger) bucketColliders.Add(col);
        foreach (var j in new[] { boom.joint, stick.joint })
        {
            if (j == null) continue;
            // 這個關節底下（不含下一節手臂）的碰撞體
            foreach (var col in j.GetComponentsInChildren<Collider>(true))
                if (!col.isTrigger && col.GetComponentInParent<jointcontrol>(true) == j) armColliders.Add(col);
        }

        if (swing.joint != null)
            foreach (var col in swing.joint.GetComponentsInChildren<Collider>(true))
                if (!col.isTrigger && !armColliders.Contains(col) && !bucketColliders.Contains(col)) upperColliders.Add(col);
        foreach (var col in armColliders) CacheShapePoints(col);
        foreach (var col in bucketColliders) CacheShapePoints(col);

        // 挖斗齒：挖斗碰撞體中離挖斗銷最遠的角
        if (bucket.joint != null)
        {
            Transform bt = bucket.joint.transform;
            float best = -1f;
            foreach (var col in bucketColliders)
            {
                if (!col.enabled) continue;
                LocalBox(col, out Vector3 c, out Vector3 s);
                for (int k = 0; k < 8; k++)
                {
                    Vector3 p = bt.InverseTransformPoint(col.transform.TransformPoint(Corner(c, s, k)));
                    if (p.sqrMagnitude > best) { best = p.sqrMagnitude; teethLocal = p; }
                }
            }
        }

        if (swing.joint != null)
            swingRefLocal = swing.joint.transform.InverseTransformDirection(Flat(transform.forward));
    }

    // 碰撞體的外緣點（MeshCollider 取模型在各方向最外側的頂點，其餘取外框 8 個角）
    static void CacheShapePoints(Collider col)
    {
        if (shapePoints.ContainsKey(col)) return;
        if (col is MeshCollider mc && mc.sharedMesh != null && mc.sharedMesh.isReadable)
        {
            Vector3[] verts = mc.sharedMesh.vertices;
            var pts = new List<Vector3>();
            const int n = 96;
            for (int i = 0; i < n; i++)
            {
                // 均勻分布在球面上的方向
                float y = 1f - (i + 0.5f) * 2f / n;
                float r = Mathf.Sqrt(1f - y * y);
                float phi = i * 2.39996323f;
                Vector3 dir = new Vector3(Mathf.Cos(phi) * r, y, Mathf.Sin(phi) * r);
                float best = float.NegativeInfinity; Vector3 bp = Vector3.zero;
                foreach (var v in verts) { float d = Vector3.Dot(v, dir); if (d > best) { best = d; bp = v; } }
                if (!pts.Contains(bp)) pts.Add(bp);
            }
            shapePoints[col] = pts.ToArray();
            return;
        }
        LocalBox(col, out Vector3 c, out Vector3 s);
        var corners = new Vector3[8];
        for (int k = 0; k < 8; k++) corners[k] = Corner(c, s, k);
        shapePoints[col] = corners;
    }

    static Vector3 Corner(Vector3 center, Vector3 size, int k)
    {
        return center + Vector3.Scale(size * 0.5f, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
    }

    static void LocalBox(Collider col, out Vector3 center, out Vector3 size)
    {
        switch (col)
        {
            case BoxCollider b: center = b.center; size = b.size; return;
            case CapsuleCollider c:
            {
                // 物理引擎的膠囊半徑取兩個橫向縮放中較大者，這裡換算回本地尺寸
                center = c.center;
                Vector3 ls = c.transform.lossyScale;
                ls = new Vector3(Mathf.Max(Mathf.Abs(ls.x), 1e-5f), Mathf.Max(Mathf.Abs(ls.y), 1e-5f), Mathf.Max(Mathf.Abs(ls.z), 1e-5f));
                int d = c.direction, a = (d + 1) % 3, b = (d + 2) % 3;
                float rw = c.radius * Mathf.Max(ls[a], ls[b]);
                size = Vector3.zero;
                size[a] = 2f * rw / ls[a];
                size[b] = 2f * rw / ls[b];
                size[d] = Mathf.Max(c.height * ls[d], 2f * rw) / ls[d];
                return;
            }
            case SphereCollider s: center = s.center; size = Vector3.one * s.radius * 2f; return;
            case MeshCollider m when m.sharedMesh != null: center = m.sharedMesh.bounds.center; size = m.sharedMesh.bounds.size; return;
        }
        center = Vector3.zero; size = Vector3.zero;
    }

    static Vector3 Flat(Vector3 v) { v.y = 0; return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward; }

    // ===== UDP =====
    public void OnUDPMessage(string msg)
    {
        string[] parts = msg.Split(',');
        if (parts.Length < 6) return;
        for (int i = 0; i < 6; i++)
        {
            if (float.TryParse(parts[i].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v))
                LastRawValues[i] = v;
        }
    }

    float TrackAxis(float raw, bool invert)
    {
        float a = 0f;
        if (raw > trackForwardStart)
            a = Mathf.Lerp(trackMinSpeedFraction, 1f, Mathf.Clamp01((raw - trackForwardStart) / Mathf.Max(1f, trackForwardFull - trackForwardStart)));
        else if (raw < trackBackwardStart)
            a = -Mathf.Lerp(trackMinSpeedFraction, 1f, Mathf.Clamp01((trackBackwardStart - raw) / Mathf.Max(1f, trackBackwardStart - trackBackwardFull)));
        return invert ? -a : a;
    }

    // 回傳 -1~1，數值越遠離不動區越大
    float ArmAxis(float raw)
    {
        if (raw > armDeadHigh)
        {
            float t = Mathf.Clamp01((raw - armDeadHigh) / Mathf.Max(1f, armFullHigh - armDeadHigh));
            return Mathf.Lerp(armMinSpeedFraction, 1f, t);
        }
        if (raw < armDeadLow)
        {
            float t = Mathf.Clamp01((armDeadLow - raw) / Mathf.Max(1f, armDeadLow - armFullLow));
            return -Mathf.Lerp(armMinSpeedFraction, 1f, t);
        }
        return 0f;
    }

    static float Key(KeyCode pos, KeyCode neg)
    {
        return (Input.GetKey(pos) ? 1f : 0f) - (Input.GetKey(neg) ? 1f : 0f);
    }

    void Update()
    {
        // 測驗答題等不能操作機具的時候，不切換液壓鎖制
        if (keyboardControl && (DriveEnabled || ArmsEnabled) && Input.GetKeyDown(KeyCode.Space)) HydraulicLocked = !HydraulicLocked;
    }

    // 把鍵盤的「動作方向」換算成與搖桿相同意義的指令（-1~1）
    void AddKeyboardArm(Part p, KeyCode positive, KeyCode negative, float angleSign, float scale)
    {
        float k = Key(positive, negative) * scale;
        if (k == 0f) return;
        JointChannel ch = Channel(p);
        float dir = Mathf.Abs(ch.direction) > 1e-4f ? ch.direction : 1f;
        commands[(int)p] = Mathf.Clamp(commands[(int)p] + k * angleSign / dir, -1f, 1f);
    }

    void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;

        // ----- 讀取輸入 -----
        float l = TrackAxis(LastRawValues[0], invertLeftTrack);
        float r = TrackAxis(LastRawValues[1], invertRightTrack);
        commands[(int)Part.Stick] = ArmAxis(LastRawValues[2]);
        commands[(int)Part.Swing] = ArmAxis(LastRawValues[3]);
        commands[(int)Part.Boom] = ArmAxis(LastRawValues[4]);
        commands[(int)Part.Bucket] = ArmAxis(LastRawValues[5]);

        if (keyboardControl)
        {
            float scale = Input.GetKey(KeyCode.LeftShift) ? keyboardSlowScale : 1f;
            // 方向鍵：兩條履帶一起動（前進後退、原地轉向）
            float fwd = Key(KeyCode.UpArrow, KeyCode.DownArrow);
            float turn = Key(KeyCode.RightArrow, KeyCode.LeftArrow);
            // Q/A、E/D：左右履帶分開操作（像真的挖土機兩支行走桿）
            float leftLever = Key(KeyCode.Q, KeyCode.A);
            float rightLever = Key(KeyCode.E, KeyCode.D);
            l = Mathf.Clamp(l + (fwd + turn + leftLever) * scale, -1f, 1f);
            r = Mathf.Clamp(r + (fwd - turn + rightLever) * scale, -1f, 1f);
            AddKeyboardArm(Part.Swing, KeyCode.L, KeyCode.J, keyboardSwingRightSign, scale);
            AddKeyboardArm(Part.Boom, KeyCode.I, KeyCode.K, keyboardBoomUpSign, scale);
            AddKeyboardArm(Part.Stick, KeyCode.U, KeyCode.O, keyboardStickInSign, scale);
            AddKeyboardArm(Part.Bucket, KeyCode.N, KeyCode.M, keyboardBucketCurlSign, scale);
        }

        bool driveOk = DriveEnabled && !HydraulicLocked;
        bool armsOk = ArmsEnabled && !HydraulicLocked;
        if (!driveOk) { l = 0; r = 0; }
        LeftInput = l; RightInput = r;

        // ----- 關節 -----
        foreach (Part p in System.Enum.GetValues(typeof(Part)))
        {
            JointChannel ch = Channel(p);
            if (ch.joint == null) continue;
            float vel;
            if (overrides.TryGetValue(p, out float? ov) && ov.HasValue) vel = ov.Value;
            else vel = armsOk ? commands[(int)p] * ch.direction * ch.maxSpeed : 0f;
            if (kinematicArms) MoveJoint(ch, vel * dt);
            else ch.joint.RotateComponent(vel);
        }
        ArmTouchingTrack = ArmOverlapsTrack();

        // ----- 履帶行走（左右履帶差速） -----
        float targetSpeed = (l + r) * 0.5f * maxTravelSpeed;
        float targetYaw = (l - r) * 0.5f * maxTurnRate;
        float accel = Mathf.Abs(targetSpeed) > Mathf.Abs(currentSpeed) && Mathf.Sign(targetSpeed) == Mathf.Sign(currentSpeed + 1e-4f) ? acceleration : deceleration;
        currentSpeed = Mathf.MoveTowards(currentSpeed, targetSpeed, accel * dt);
        currentYaw = Mathf.MoveTowards(currentYaw, targetYaw, turnAcceleration * dt);

        Vector3 fwdFlat = Flat(transform.forward);
        Vector3 v = rb.velocity;
        rb.velocity = fwdFlat * currentSpeed + Vector3.up * v.y;
        Vector3 av = rb.angularVelocity;
        rb.angularVelocity = new Vector3(av.x, currentYaw * Mathf.Deg2Rad, av.z);

        ForwardSpeed = Vector3.Dot(rb.velocity, fwdFlat);
        YawRate = rb.angularVelocity.y * Mathf.Rad2Deg;

        Vector3 teeth = BucketTeeth;
        BucketVelocity = (teeth - lastTeeth) / dt;
        lastTeeth = teeth;

        // 履帶動畫
        float vl = currentSpeed / maxTravelSpeed + currentYaw / maxTurnRate;
        float vr = currentSpeed / maxTravelSpeed - currentYaw / maxTurnRate;
        if (leftTrack != null) leftTrack.SetFloat("LeftSpeed", Mathf.Clamp(vl, -1f, 1f));
        if (rightTrack != null) rightTrack.SetFloat("RightSpeed", Mathf.Clamp(vr, -1f, 1f));

        UpdateAudio();
    }

    // 程式控制關節：轉動 delta 度；碰到地面或履帶時停住（不會穿過去）
    void MoveJoint(JointChannel ch, float delta)
    {
        if (Mathf.Abs(delta) < 1e-6f) return;
        float target = ch.angle + delta;
        if (ch.useLimits) target = Mathf.Clamp(target, ch.minAngle, ch.maxAngle);
        if (Mathf.Approximately(target, ch.angle)) return;

        float clearBefore = Mathf.Min(Clearance(bucketColliders), Clearance(armColliders));
        bool trackBefore = ArmOverlapsTrack();
        bool includeUpper = ch == swing;
        Collider obstacleBefore = Obstacles.Count > 0 ? OverlappingObstacle(includeUpper) : null;
        float old = ch.angle;
        SetAngle(ch, target);

        float clearAfter = Mathf.Min(Clearance(bucketColliders), Clearance(armColliders));
        bool blockedByGround = clearAfter < -0.01f && clearAfter < clearBefore - 1e-4f;
        bool blockedByTrack = !trackBefore && ArmOverlapsTrack();
        Collider obstacle = (Obstacles.Count > 0 && obstacleBefore == null) ? OverlappingObstacle(includeUpper) : null;
        // 挖斗或小臂在溝底／地面轉動被擋住時：大臂自動微抬讓挖斗沿著地面滑動（實機是挖斗頂住地面、大臂浮起），不會卡死
        if (blockedByGround && !blockedByTrack && obstacle == null && (ch == stick || ch == bucket) && LiftBoomToClear(clearBefore))
            blockedByGround = false;
        if (blockedByGround || blockedByTrack || obstacle != null)
        {
            SetAngle(ch, old);
            LastBlockReason = blockedByGround ? $"{ch.joint.name} 碰到地面（{clearAfter:0.00}）" : blockedByTrack ? $"{ch.joint.name} 碰到履帶" : $"{ch.joint.name} 碰到 {obstacle.name}";
            if (obstacle != null) ObstacleHit?.Invoke(obstacle);
        }
    }

    // 大臂往上抬一點點，直到手臂與挖斗不再陷入地面（最多 3 度）；成功回傳 true
    bool LiftBoomToClear(float clearBefore)
    {
        if (boom == null || boom.joint == null) return false;
        float old = boom.angle, up = Mathf.Sign(keyboardBoomUpSign * boom.direction);
        for (int k = 1; k <= 12; k++)
        {
            float target = old + up * 0.25f * k;
            if (boom.useLimits && (target < boom.minAngle || target > boom.maxAngle)) break;
            SetAngle(boom, target);
            float c = Mathf.Min(Clearance(bucketColliders), Clearance(armColliders));
            if (c >= -0.01f || c >= clearBefore - 1e-4f) return true;
        }
        SetAngle(boom, old);
        return false;
    }

    // 手臂、挖斗（與上機體）是否和障礙物重疊
    Collider OverlappingObstacle(bool includeUpper)
    {
        foreach (var o in Obstacles)
        {
            if (o == null || !o.enabled || !o.gameObject.activeInHierarchy) continue;
            foreach (var list in includeUpper ? new[] { bucketColliders, armColliders, upperColliders } : new[] { bucketColliders, armColliders })
                foreach (var c in list)
                {
                    if (c == null || !c.enabled || !c.gameObject.activeInHierarchy) continue;
                    if (!o.bounds.Intersects(c.bounds)) continue;
                    if (Physics.ComputePenetration(o, o.transform.position, o.transform.rotation, c, c.transform.position, c.transform.rotation, out _, out _))
                        return o;
                }
        }
        return null;
    }

    void SetAngle(JointChannel ch, float a)
    {
        ch.angle = a;
        ch.joint.transform.localRotation = ch.restRotation * Quaternion.AngleAxis(a, ch.axis);
    }

    bool ArmOverlapsTrack()
    {
        foreach (var t in trackColliders)
        {
            if (t == null) continue;
            foreach (var list in new[] { bucketColliders, armColliders })
                foreach (var c in list)
                {
                    if (c == null || !c.enabled || !c.gameObject.activeInHierarchy) continue;
                    // 履帶（膠囊）放第一個，另一個可以是非凸面的 MeshCollider
                    if (Physics.ComputePenetration(t, t.transform.position, t.transform.rotation, c, c.transform.position, c.transform.rotation, out _, out _))
                        return true;
                }
        }
        return false;
    }

    void UpdateAudio()
    {
        if (audioSource == null || !audioSource.isPlaying) return;
        float armActivity = 0f;
        for (int i = 0; i < 4; i++) armActivity = Mathf.Max(armActivity, Mathf.Abs(commands[i]));
        if (!ArmsEnabled || HydraulicLocked) armActivity = 0f;
        float ratio = Mathf.Clamp01(Mathf.Max(Mathf.Abs(currentSpeed) / Mathf.Max(0.01f, maxTravelSpeed), armActivity * 0.7f));
        audioSource.pitch = Mathf.Lerp(minPitch, maxPitch, ratio);
        audioSource.volume = Mathf.Lerp(minVolume, maxVolume, ratio);
    }

    // ===== 給其他系統使用的介面 =====

    // 操作員目前對某個關節的輸入（-1~1，已考慮液壓鎖制）
    public float GetCommand(Part p)
    {
        if (HydraulicLocked || !ArmsEnabled) return 0f;
        return commands[(int)p];
    }

    public Transform GetJointTransform(Part p) => Channel(p).joint != null ? Channel(p).joint.transform : null;
    public float GetMaxSpeed(Part p) => Channel(p).maxSpeed;

    public float GetJointAngle(Part p)
    {
        var ch = Channel(p);
        if (kinematicArms) return ch.angle;
        return ch.hinge != null ? ch.hinge.angle : 0f;
    }

    public bool GetJointLimits(Part p, out float min, out float max)
    {
        var ch = Channel(p);
        if (kinematicArms) { min = ch.minAngle; max = ch.maxAngle; return ch.useLimits; }
        if (ch.hinge != null) { min = ch.hinge.limits.min; max = ch.hinge.limits.max; return ch.hinge.useLimits; }
        min = max = 0f;
        return false;
    }

    // 自動擺姿態前，先把大臂抬到挖斗與手臂離地 targetClearance 以上（靜止姿勢挖斗可能貼地）
    public IEnumerator LiftClear(float targetClearance)
    {
        float Clear() => Mathf.Min(BucketClearance, ArmClearance);
        if (Clear() >= targetClearance || boom.joint == null) yield break;
        float sp = GetMaxSpeed(Part.Boom), dir = 0f;
        foreach (float s in new[] { 1f, -1f })
        {
            float before = Clear();
            SetJointOverride(Part.Boom, s * sp);
            yield return new WaitForSeconds(0.25f);
            SetJointOverride(Part.Boom, 0f);
            yield return new WaitForFixedUpdate();
            if (Clear() > before + 0.02f) { dir = s; break; }
        }
        if (dir == 0f) yield break;
        SetJointOverride(Part.Boom, dir * sp);
        for (float t = 0f; t < 4f && Clear() < targetClearance; t += Time.fixedDeltaTime) yield return new WaitForFixedUpdate();
        SetJointOverride(Part.Boom, 0f);
    }

    // 程式控制關節（null 表示交還給操作員）
    public void SetJointOverride(Part p, float? velocity) { overrides[p] = velocity; }
    public void ClearOverrides() { overrides.Clear(); }

    // 上機體相對履帶的迴旋角度（度），正值為向右、負值為向左
    public float RelativeSwingYaw
    {
        get
        {
            if (swing.joint == null) return 0f;
            Vector3 now = swing.joint.transform.TransformDirection(swingRefLocal);
            return Vector3.SignedAngle(Flat(transform.forward), Flat(now), Vector3.up);
        }
    }

    public Vector3 BucketPin => bucket.joint != null ? bucket.joint.transform.position : transform.position;
    public Vector3 BucketTeeth => bucket.joint != null ? bucket.joint.transform.TransformPoint(teethLocal) : transform.position;
    public Vector3 BoomPivot => boom.joint != null ? boom.joint.transform.position : transform.position;
    public Vector3 StickPivot => stick.joint != null ? stick.joint.transform.position : transform.position;
    public float EyeHeight => eye != null ? eye.position.y : transform.TransformPoint(0, trackTopLocalY + 2f, 0).y;
    public float TrackTopY => transform.TransformPoint(footprintCenterLocal.x, trackTopLocalY, footprintCenterLocal.z).y;
    public float GroundY => transform.TransformPoint(footprintCenterLocal.x, trackBottomLocalY, footprintCenterLocal.z).y;
    public Vector3 FootprintCenter => transform.TransformPoint(footprintCenterLocal);
    public Vector2 FootprintSize
    {
        get
        {
            Vector3 mn = Vector3.Min(trackMin[0], trackMin[1]);
            Vector3 mx = Vector3.Max(trackMax[0], trackMax[1]);
            return new Vector2(mx.x - mn.x, mx.z - mn.z);
        }
    }

    public float BucketLowestY => LowestY(bucketColliders);
    public float ArmLowestY => LowestY(armColliders);
    // 離地高度（依 GroundHeightAt 計算，負值表示陷入地面／土裡）
    public float BucketClearance => Clearance(bucketColliders);
    public float ArmClearance => Clearance(armColliders);

    float GroundAt(Vector3 p) => GroundHeightAt != null ? GroundHeightAt(p) : GroundY;

    float Clearance(List<Collider> cols)
    {
        float flat = GroundY;
        float best = float.PositiveInfinity;
        foreach (var c in cols)
        {
            if (c == null || !c.enabled || !c.gameObject.activeInHierarchy) continue;
            if (!shapePoints.TryGetValue(c, out var pts)) { CacheShapePoints(c); pts = shapePoints[c]; }
            var t = c.transform;
            foreach (var lp in pts)
            {
                Vector3 p = t.TransformPoint(lp);
                float g = GroundHeightAt != null ? GroundHeightAt(p) : flat;
                best = Mathf.Min(best, p.y - g);
            }
        }
        return best;
    }

    // 挖斗的外框（挖斗座標系），給土石料系統計算挖掘範圍
    public Transform BucketTransform => bucket.joint != null ? bucket.joint.transform : null;
    public bool GetBucketLocalBox(out Vector3 center, out Vector3 size)
    {
        center = size = Vector3.zero;
        var bt = BucketTransform;
        if (bt == null) return false;
        Vector3 mn = Vector3.positiveInfinity, mx = Vector3.negativeInfinity;
        bool any = false;
        foreach (var col in bucketColliders)
        {
            if (!(col is BoxCollider) || !col.enabled) continue;
            LocalBox(col, out Vector3 c, out Vector3 s);
            if (s.sqrMagnitude < 1e-6f) continue;
            for (int k = 0; k < 8; k++)
            {
                Vector3 p = bt.InverseTransformPoint(col.transform.TransformPoint(Corner(c, s, k)));
                mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p);
            }
            any = true;
        }
        if (!any) return false;
        center = (mn + mx) * 0.5f;
        size = mx - mn;
        return true;
    }

    // 挖斗外框的實際尺寸（世界單位，已考慮模型縮放）
    public Vector3 BucketWorldSize
    {
        get
        {
            if (!GetBucketLocalBox(out _, out Vector3 s)) return Vector3.zero;
            Vector3 ls = BucketTransform.lossyScale;
            return new Vector3(Mathf.Abs(s.x * ls.x), Mathf.Abs(s.y * ls.y), Mathf.Abs(s.z * ls.z));
        }
    }

    // 取樣大臂、小臂各種角度下的挖斗銷與挖斗齒位置（世界座標），用來估計可到達範圍；只在程式控制關節模式有效
    public void SampleArmPoses(int steps, System.Action<Vector3, Vector3> visit)
    {
        if (!kinematicArms || boom.joint == null || stick.joint == null) return;
        float b0 = boom.angle, s0 = stick.angle;
        float bmin = boom.useLimits ? boom.minAngle : -60f, bmax = boom.useLimits ? boom.maxAngle : 60f;
        float smin = stick.useLimits ? stick.minAngle : -90f, smax = stick.useLimits ? stick.maxAngle : 90f;
        for (int i = 0; i <= steps; i++)
            for (int j = 0; j <= steps; j++)
            {
                SetAngle(boom, Mathf.Lerp(bmin, bmax, i / (float)steps));
                SetAngle(stick, Mathf.Lerp(smin, smax, j / (float)steps));
                visit(BucketPin, BucketTeeth);
            }
        SetAngle(boom, b0);
        SetAngle(stick, s0);
    }

    // 以碰撞體外緣點計算最低點（轉動後立即反映，不必等物理更新）
    static float LowestY(List<Collider> cols)
    {
        float y = float.PositiveInfinity;
        foreach (var c in cols)
        {
            if (c == null || !c.enabled || !c.gameObject.activeInHierarchy) continue;
            if (!shapePoints.TryGetValue(c, out var pts)) { CacheShapePoints(c); pts = shapePoints[c]; }
            var t = c.transform;
            foreach (var p in pts) y = Mathf.Min(y, t.TransformPoint(p).y);
        }
        return y;
    }

    public bool IsOwnCollider(Collider c) => c != null && c.transform.IsChildOf(transform);
    public bool IsBucketCollider(Collider c) => bucketColliders.Contains(c);
    public bool IsTrackCollider(Collider c) => trackColliders.Contains(c);

    // 碰撞部位名稱（給提示訊息用）
    public string DescribePart(Collider c)
    {
        if (trackColliders.Contains(c)) return "履帶";
        if (bucketColliders.Contains(c)) return "挖斗";
        if (armColliders.Contains(c)) return "挖臂";
        return "車身";
    }

    // 履帶四個角（世界座標，依序繞一圈）
    public void GetTrackCorners(int index, Vector3[] corners)
    {
        Vector3 mn = trackMin[index], mx = trackMax[index];
        float y = trackBottomLocalY;
        corners[0] = transform.TransformPoint(new Vector3(mn.x, y, mn.z));
        corners[1] = transform.TransformPoint(new Vector3(mx.x, y, mn.z));
        corners[2] = transform.TransformPoint(new Vector3(mx.x, y, mx.z));
        corners[3] = transform.TransformPoint(new Vector3(mn.x, y, mx.z));
    }

    // 車身傾斜角（度）
    public float TiltAngle => Vector3.Angle(transform.up, Vector3.up);

    // 把整台機具移到指定位置（以履帶中心為準），朝向 yaw
    public void Teleport(Vector3 footprintCenter, float yaw)
    {
        Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
        Vector3 offset = rot * new Vector3(footprintCenterLocal.x, 0f, footprintCenterLocal.z);
        Vector3 pos = new Vector3(footprintCenter.x - offset.x, footprintCenter.y - trackBottomLocalY + 0.05f, footprintCenter.z - offset.z);
        transform.SetPositionAndRotation(pos, rot);
        foreach (var body in GetComponentsInChildren<Rigidbody>())
        {
            if (body.isKinematic) continue;
            body.velocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }
        currentSpeed = 0f; currentYaw = 0f;
        Physics.SyncTransforms();
        lastTeeth = BucketTeeth;
        var reset = GetComponent<Resetposition>();
        if (reset != null) reset.SetHome(pos, rot);
    }
}
