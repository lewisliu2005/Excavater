using UnityEngine;

// 卡車零件：挖土機車身撞到時通知（手臂碰撞由 ExcavatorController.ObstacleHit 處理）
public class TruckPart : MonoBehaviour
{
    public static event System.Action<TruckPart> Hit;

    void OnCollisionEnter(Collision collision)
    {
        if (collision.rigidbody == null) return;
        if (collision.rigidbody.GetComponentInParent<ExcavatorController>() == null) return;
        Hit?.Invoke(this);
    }
}
