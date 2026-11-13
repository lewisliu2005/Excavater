using UnityEngine;

public class SendDataExpScript : MonoBehaviour
{
    public GameObject UdpObject; // 拖 UdpController 所在的物件進來
    private UdpController udp;
    private int count = 0;
    private float timer = 0f;

    void Start()
    {
        /*自動尋找UDP工具加入事件  預設使用UNITY GUI手動事件設定
        if (UdpObject != null)
        {
            udp = UdpObject.GetComponent<UdpController>();
        }

        if (udp == null)
        {
            Debug.LogWarning("UdpController 沒有找到！");
        }
        */
        udp = UdpObject.GetComponent<UdpController>();
    }

    void Update()
    {
        timer += Time.deltaTime;
        if (timer >= 0.5f) // 半秒傳一次
        {
            timer = 0f;
            count++;
            string message = $"Count: {count}";
            //Debug.Log("發送資料：" + message);
            udp.SendUDPData(message);
        }
    }
}
