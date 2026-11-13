using UnityEngine;

public class jointcontrol : MonoBehaviour
{
    private HingeJoint hinge;      // 3D 鉸鏈關節
    private JointMotor motor;      // 馬達設定
    private JointLimits limits;    // 限制設定
    [SerializeField] private float minRotate = -20f;          // 最小角度
    [SerializeField] private float maxRotate = 70f;           // 最大角度
    [SerializeField] private float rotateSpeed = 50f;         // 手動旋轉速度 (度/秒)
    [SerializeField] private float motorForce = 2000f;        // 馬達最大扭力

    void Start()
    {
        Init();
    }

    void Init()
    {
        if (hinge != null) return;
        // 取得 HingeJoint 組件
        hinge = GetComponent<HingeJoint>();

        // 若物件上沒有 HingeJoint，自動加上以避免錯誤
        if (hinge == null)
        {
            hinge = gameObject.AddComponent<HingeJoint>();
        }

        // 🔧 設定馬達屬性
        motor = hinge.motor;
        motor.force = motorForce;   // 馬達最大扭力
        motor.targetVelocity = 0;  // 馬達轉速 (角速度)
        //motor.freeSpin = false;    // 不允許自由旋轉

        // ✅ 啟用馬達
        hinge.useMotor = true;

        // 🔒 設定旋轉角度限制
        limits = hinge.limits;
        limits.min = minRotate;  // 最小角度
        limits.max = maxRotate;   // 最大角度
        hinge.limits = limits;
        //hinge.useLimits = true;  // 啟用角度限制

        // 寫回馬達設定（必要）
        hinge.motor = motor;
    }
    // 調整馬達扭力（扭力越大，關節越不會被外力推動）
    public void SetMotorForce(float force)
    {
        motorForce = force;
        if (hinge == null) return;
        motor.force = force;
        hinge.motor = motor;
    }

    public void RotateComponent(float playerInputValue)
    {
        Init();
        motor.targetVelocity = playerInputValue;  // 負值 = 向左
        hinge.motor = motor;
    }
    // void Update()
    // {
    //     // A 鍵：逆時針旋轉
    //     if (Input.GetKey(KeyCode.A))
    //     {
    //         motor.targetVelocity = -100;  // 負值 = 向左
    //         hinge.motor = motor;
    //     }
    //     // D 鍵：順時針旋轉
    //     else if (Input.GetKey(KeyCode.D))
    //     {
    //         motor.targetVelocity = 100;   // 正值 = 向右
    //         hinge.motor = motor;
    //     }
    //     else
    //     {
    //         // 沒按鍵時停止
    //         motor.targetVelocity = 0;
    //         hinge.motor = motor;
    //     }
    // }
}
