using UnityEngine;

// 交通錐：偵測是否被挖土機碰撞或撞倒
public class TrafficCone : MonoBehaviour
{
    public static event System.Action<TrafficCone, string> Hit;

    public bool WasHit { get; private set; }
    public bool IsKnockedOver => Vector3.Angle(transform.up, Vector3.up) > 35f;

    void OnCollisionEnter(Collision collision)
    {
        var body = collision.rigidbody;
        if (body == null) return;
        var excavator = body.GetComponentInParent<ExcavatorController>();
        if (excavator == null) return;
        WasHit = true;
        string part = excavator.DescribePart(collision.collider);
        Hit?.Invoke(this, part);
    }
}
