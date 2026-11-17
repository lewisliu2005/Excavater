


////////能動
// using System.Collections;
// using System.Collections.Generic;
// using UnityEngine;

// public class VRCamera : MonoBehaviour {

//     void OnValidate() {
//         ipd = Mathf.Clamp(ipd, 0, 1000); // my face when I have an IPD of a meter
//         fov = Mathf.Clamp(fov, 0, 180);

//         /*
//          * Note that eyes are automatically found and positioned by the script.
//          * For this to work, make sure the VRCamera has two camera objects as its children.
//         */
//         Component[] eyes = GetComponentsInChildren<Camera>();

//         eyes[0].transform.localPosition = new Vector3(-ipd / 2000f, 0f, 0f); // left eye
//         eyes[1].transform.localPosition = new Vector3(ipd / 2000f, 0f, 0f); // right eye

//         ((Camera) eyes[0]).fieldOfView = fov;
//         ((Camera) eyes[1]).fieldOfView = fov;
//     }

//     [Header("Eyes")]
//     [Tooltip("Interpupilliary distance, measured in millimeters (recommended: 50mm-75mm; Varies from person to person).")]
//     public int ipd = 63;
//     [Tooltip("Field of view of each eye, measured in degrees (recommended: 89°-98°).")]
//     public int fov = 98;

//     [Header("Mouse Input")]
//     [SerializeField] private float dragSpeed = 5f;
//     private Vector3 dragOrigin;

//     void Start() {
//         if (SystemInfo.supportsGyroscope) {
//             Input.gyro.enabled = false;
//             Input.gyro.enabled = true;
//         } else {
//             Debug.LogWarning("This device does not support gyroscope. Mouse input will be used.");
//         }
//     }

//     void FixedUpdate() {

//         RaycastHit hit;
//         if (Physics.Raycast(transform.position, transform.forward, out hit, Mathf.Infinity)) {
            
//         } else {
            
//         }

//     }

//     void LateUpdate() {
        
//         if (SystemInfo.supportsGyroscope) {
//             Quaternion parentRotation = transform.parent != null ? transform.parent.rotation : Quaternion.identity;
//             transform.localRotation =  initialGyroOffset * GetGyro(); // or local?
//         } else {

//             if (Input.GetMouseButtonDown(0)) {
//                 dragOrigin = Input.mousePosition;
//                 return;
//             }
    
//             if (!Input.GetMouseButton(0)) return;
    
//             Vector3 pos = Camera.main.ScreenToViewportPoint(Input.mousePosition - dragOrigin);
//             dragOrigin = Input.mousePosition;
    
//             transform.rotation = Quaternion.LookRotation(Quaternion.LookRotation(-pos * dragSpeed + Vector3.forward) * transform.forward);

//         }

//     }

//     // Get and correct gyroscope
//     private static Quaternion CORRECTION_QUATERNION = Quaternion.Euler(90f, 0f, 0f);

//     private static Quaternion GetGyro() {
//         Quaternion gyroQuaternion = GyroToUnity(Input.gyro.attitude);

//         // Rotate coordinate system 90 degrees. Correction Quaternion has to come first
//         return CORRECTION_QUATERNION * gyroQuaternion;
//     }
    
//     // Gyroscope is right-handed, but Unity is left
//     private static Quaternion GyroToUnity(Quaternion q) {
//         return new Quaternion(q.x, q.y, -q.z, -q.w);
//     }
//     private Quaternion initialGyroOffset = Quaternion.identity;
//     public void InitializeForward()
//     {
//         if (SystemInfo.supportsGyroscope)
//         {
//             // Get the current gyro orientation and set it as the reference "forward"
//             Quaternion parentRotation = transform.parent != null ? transform.parent.rotation : Quaternion.identity;
//             Quaternion currentGyro =  GetGyro();
//             initialGyroOffset =  GetGyro();
//             Debug.Log($"InitializeForward (Gyro): Current Gyro = {currentGyro.eulerAngles}, parentRotation = {parentRotation.eulerAngles}, Initial Offset = {initialGyroOffset.eulerAngles}");
//         }
//         else
//         {
//             // For mouse input, reset the camera to face forward (along world Z-axis)
//             transform.rotation = Quaternion.identity;
//         }
//     }

// }

using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class VRCamera : MonoBehaviour {

    void OnValidate() {
        ipd = Mathf.Clamp(ipd, 0, 1000); // my face when I have an IPD of a meter
        fov = Mathf.Clamp(fov, 0, 180);

        /*
         * Note that eyes are automatically found and positioned by the script.
         * For this to work, make sure the VRCamera has two camera objects as its children.
        */
        Component[] eyes = GetComponentsInChildren<Camera>();

        eyes[0].transform.localPosition = new Vector3(-ipd / 2000f, 0f, 0f); // left eye
        eyes[1].transform.localPosition = new Vector3(ipd / 2000f, 0f, 0f); // right eye

        ((Camera) eyes[0]).fieldOfView = fov;
        ((Camera) eyes[1]).fieldOfView = fov;
    }

    [Header("Eyes")]
    [Tooltip("Interpupilliary distance, measured in millimeters (recommended: 50mm-75mm; Varies from person to person).")]
    public int ipd = 63;
    [Tooltip("Field of view of each eye, measured in degrees (recommended: 89°-98°).")]
    public int fov = 98;

    [Header("Mouse Input")]
    [SerializeField] private float dragSpeed = 5f;
    private Vector3 dragOrigin;
    private bool dragging;

    [Header("陀螺儀（手機）")]
    [Tooltip("使用手機陀螺儀轉動視角")]
    public bool useGyro = true;
    [Tooltip("開始後至少等幾秒才自動校正正前方")]
    public float calibrateDelay = 0.6f;
    [Tooltip("手機要「舉正」（鏡頭方向與水平的夾角在這個角度內）才會校正；剛點完按鈕、手機還平拿時不會校正")]
    [Range(10f, 80f)] public float uprightMaxPitch = 35f;
    [Tooltip("手機舉正後要保持不動幾秒才校正")]
    public float stillSeconds = 0.8f;
    [Tooltip("轉動速度低於這個值（度/秒）才算不動")]
    public float stillMaxRate = 25f;
    [Tooltip("等太久（秒）仍沒舉正，就直接以目前方向校正")]
    public float maxCalibrateWait = 10f;
    [Tooltip("校正前在畫面中央顯示提示")]
    public bool showCalibratePrompt = true;
    [Tooltip("校正時只歸零水平方向（建議開啟）：上下、左右傾斜維持真實重力方向，地平線不會歪")]
    public bool yawOnlyRecenter = true;
    [Tooltip("視角平滑（0 = 不平滑，反應最快；0.5 左右可減少抖動，但會稍微延遲）")]
    [Range(0f, 0.9f)] public float smoothing = 0.3f;

    // Rig 在 prefab 裡本來的本地旋轉（CAT323D 模型是 Z 軸朝上匯入，Model 轉了 -90°X，
    // Rig 用 +90°X 補回來才會看向正前方）。陀螺儀／滑鼠的旋轉都要疊在這個基準上，不能直接覆蓋
    Quaternion baseRotation = Quaternion.identity;
    bool baseCaptured;
    Quaternion mouseLook = Quaternion.identity;
    bool calibrated;
    bool calibrating;
    float stillTimer;
    Coroutine calibrateRoutine;
    GUIStyle promptStyle;
    bool GyroActive => useGyro && SystemInfo.supportsGyroscope;

    void Awake() {
        CaptureBase();
    }

    void CaptureBase() {
        if (baseCaptured) return;
        baseRotation = transform.localRotation;
        baseCaptured = true;
    }

    void Start() {
        CaptureBase();
        if (GyroActive) {
            Input.gyro.enabled = false;
            Input.gyro.enabled = true;
            Input.gyro.updateInterval = 1f / 60f;
            transform.localRotation = baseRotation;
            calibrateRoutine = StartCoroutine(CalibrateWhenReady(calibrateDelay));
        } else {
            Debug.LogWarning("This device does not support gyroscope. Mouse input will be used.");
        }
    }

    // 自動校正：
    //   1. 等陀螺儀有資料（剛開啟時 attitude 是預設值）
    //   2. 等手機「舉正」（鏡頭朝向接近水平）且保持不動一小段時間
    //   剛在選單點完按鈕時，手機通常是平拿、看著螢幕，這時候校正會把正前方抓成天花板或後方
    IEnumerator CalibrateWhenReady(float minDelay) {
        calibrating = true;
        stillTimer = 0f;
        float t = 0f;
        while (t < 2f && Quaternion.Angle(Input.gyro.attitude, Quaternion.identity) < 0.01f) {
            t += Time.unscaledDeltaTime;
            yield return null;
        }
        float waited = 0f;
        while (true) {
            float dt = Time.unscaledDeltaTime;
            waited += dt;
            Vector3 f = GetGyro() * Vector3.forward;
            float pitch = Mathf.Asin(Mathf.Clamp(f.y, -1f, 1f)) * Mathf.Rad2Deg;
            float rate = Input.gyro.rotationRateUnbiased.magnitude * Mathf.Rad2Deg;
            bool ok = Mathf.Abs(pitch) <= uprightMaxPitch && rate <= stillMaxRate;
            stillTimer = ok ? stillTimer + dt : 0f;
            if (waited >= minDelay && (stillTimer >= stillSeconds || waited >= maxCalibrateWait)) break;
            yield return null;
        }
        calibrating = false;
        calibrateRoutine = null;
        RecenterNow();
    }

    void OnGUI() {
        if (!showCalibratePrompt || !GyroActive || !calibrating) return;
        if (promptStyle == null) {
            promptStyle = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            promptStyle.normal.textColor = Color.white;
        }
        promptStyle.fontSize = Mathf.Max(18, Screen.height / 22);
        float w = Screen.width * 0.6f, h = Screen.height * 0.18f;
        string msg = stillTimer > 0f ? "校正視角中…請保持不動" : "請把手機舉正、看向正前方並保持不動";
        GUI.Box(new Rect((Screen.width - w) / 2f, Screen.height * 0.62f, w, h), msg, promptStyle);
    }

    void FixedUpdate() {

        RaycastHit hit;
        if (Physics.Raycast(transform.position, transform.forward, out hit, Mathf.Infinity)) {
            
        } else {
            
        }

    }

    void LateUpdate() {
        
        if (GyroActive) {
            if (!calibrated) return; // 校正前維持看正前方
            Quaternion target = baseRotation * Quaternion.Inverse(initialGyroOffset) * GetGyro();
            transform.localRotation = smoothing > 0f
                ? Quaternion.Slerp(transform.localRotation, target, 1f - Mathf.Pow(smoothing, Time.unscaledDeltaTime * 60f))
                : target;

        } else {

            if (Input.GetMouseButtonDown(0)) {
                // 點在 UI 按鈕上時不要轉動視角
                dragging = UnityEngine.EventSystems.EventSystem.current == null || !UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject();
                dragOrigin = Input.mousePosition;
                return;
            }

            if (!Input.GetMouseButton(0) || !dragging) return;

            Camera cam = Camera.main != null ? Camera.main : GetComponentInChildren<Camera>();
            if (cam == null) return;
            Vector3 pos = cam.ScreenToViewportPoint(Input.mousePosition - dragOrigin);
            dragOrigin = Input.mousePosition;
    
            mouseLook = Quaternion.LookRotation(Quaternion.LookRotation(-pos * dragSpeed + Vector3.forward) * (mouseLook * Vector3.forward));
            transform.localRotation = baseRotation * mouseLook;

        }

    }

    // Get and correct gyroscope
    private static Quaternion CORRECTION_QUATERNION = Quaternion.Euler(90f, 0f, 0f);

    private static Quaternion GetGyro() {
        Quaternion gyroQuaternion = GyroToUnity(Input.gyro.attitude);

        // Rotate coordinate system 90 degrees. Correction Quaternion has to come first
        return CORRECTION_QUATERNION * gyroQuaternion;
    }

    // Gyroscope is right-handed, but Unity is left
    private static Quaternion GyroToUnity(Quaternion q) {
        return new Quaternion(q.x, q.y, -q.z, -q.w);
    }
    private Quaternion initialGyroOffset = Quaternion.identity;
    // 重設視角（按鈕／R 鍵）：手機版會等手機舉正、不動後才校正，避免按按鈕時手機還在低頭
    public void InitializeForward()
    {
        if (GyroActive && isActiveAndEnabled)
        {
            if (calibrateRoutine != null) StopCoroutine(calibrateRoutine);
            calibrateRoutine = StartCoroutine(CalibrateWhenReady(0f));
        }
        else
            RecenterNow();
    }

    // 立刻把「手機目前朝向」設為駕駛座正前方
    public void RecenterNow()
    {
        if (GyroActive)
        {
            Quaternion g = GetGyro();
            if (yawOnlyRecenter)
            {
                // 只取水平朝向（yaw）：手機拿得有點低頭或歪，地平線仍然是平的
                Vector3 f = g * Vector3.forward;
                f.y = 0f;
                if (f.sqrMagnitude < 1e-4f) { f = g * Vector3.up; f.y = 0f; } // 幾乎正對天空／地面時改用上方向
                float yaw = f.sqrMagnitude > 1e-6f ? Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg : 0f;
                initialGyroOffset = Quaternion.Euler(0f, yaw, 0f);
            }
            else
            {
                initialGyroOffset = g;
            }
            calibrated = true;
            transform.localRotation = baseRotation * Quaternion.Inverse(initialGyroOffset) * g;
        }
        else
        {
            CaptureBase();
            mouseLook = Quaternion.identity;
            transform.localRotation = baseRotation; // 沒有陀螺儀時，視角回到駕駛座正前方
        }
    }
}