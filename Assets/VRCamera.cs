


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

    void Start() {
        if (SystemInfo.supportsGyroscope) {
            Input.gyro.enabled = false;
            Input.gyro.enabled = true;
            InitializeForward();
        } else {
            Debug.LogWarning("This device does not support gyroscope. Mouse input will be used.");
        }
    }

    void FixedUpdate() {

        RaycastHit hit;
        if (Physics.Raycast(transform.position, transform.forward, out hit, Mathf.Infinity)) {
            
        } else {
            
        }

    }

    void LateUpdate() {
        
        if (SystemInfo.supportsGyroscope) {
            transform.localRotation = Quaternion.Inverse(initialGyroOffset) * GetGyro(); // or local?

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
    
            transform.localRotation = Quaternion.LookRotation(Quaternion.LookRotation(-pos * dragSpeed + Vector3.forward) * transform.forward);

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
    public void InitializeForward()
    {
        if (SystemInfo.supportsGyroscope)
            initialGyroOffset =  GetGyro();
        else
            transform.localRotation = Quaternion.identity; // 沒有陀螺儀時，視角回到駕駛座正前方
    }
}