using UnityEngine;

// 機具掉出地圖時，回到起始位置
public class Resetposition : MonoBehaviour
{
    Vector3 InitPosition;
    Quaternion InitRotation;
    public float OutMapHeight = -5;

    void Start()
    {
        InitPosition = this.transform.position;
        InitRotation = this.transform.rotation;
    }

    // 關卡把機具移到起點後，更新回復位置
    public void SetHome(Vector3 position, Quaternion rotation)
    {
        InitPosition = position;
        InitRotation = rotation;
    }

    void Update()
    {
        if(transform.position.y < OutMapHeight)
        {
            transform.position = InitPosition;
            transform.rotation = InitRotation;
            foreach (var body in GetComponentsInChildren<Rigidbody>())
            {
                body.velocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }
    }

}
