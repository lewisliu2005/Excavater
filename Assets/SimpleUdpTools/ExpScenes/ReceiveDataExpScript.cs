using UnityEngine;
using TMPro; // 使用 TextMeshPro 必須加這個

public class ExpScript : MonoBehaviour
{
    public TextMeshProUGUI textUI; // 在 Inspector 指定 Text (TMP) 元件

    void Start()
    {
        textUI = GetComponent<TextMeshProUGUI>();
        /*自動尋找UDP工具加入事件  預設使用UNITY GUI手動事件設定
        // 找到場景中的 UdpController
        UdpController udp = FindObjectOfType<UdpController>();
        if (udp != null)
        {
            // 訂閱事件
            udp.OnDataReceived.AddListener(OnUDPMessage);
        }
        else
        {
            Debug.LogWarning("UdpController 不存在於場景中！");
        }
        */
    }

    // 接收到 UDP 資料後呼叫
    public void OnUDPMessage(string msg)
    {
        Debug.Log("收到資料: " + msg);
        if (textUI != null)
        {
            textUI.text = msg;
        }
    }
}
