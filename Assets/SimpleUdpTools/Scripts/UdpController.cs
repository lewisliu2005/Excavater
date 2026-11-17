using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using System.Net;
using System.Net.Sockets;
using System.Threading;

[System.Serializable]
public class StringEvent : UnityEvent<string> { }

// UDP 接收器（全域唯一，切換場景時保留）
// ESP32 以廣播方式送出搖桿資料，這裡在背景執行緒接收，再於主執行緒觸發事件
public class UdpController : MonoBehaviour
{
    public short port = 1234;

    // 可以在 Inspector 綁定的方法（string 參數）
    public StringEvent OnDataReceived;
    // 程式碼訂閱用（跨場景物件請用這個，不要綁 Inspector）
    public static event Action<string> MessageReceived;

    [Tooltip("超過這個秒數沒收到資料就視為斷線")]
    public float connectionTimeout = 1f;

    private IPEndPoint ipTargetPoint;
    private IPEndPoint ipEndPoint;
    private UdpClient udpClient;
    private Thread receiveThread;
    private string localIP;
    private Queue<string> receivedMessages = new Queue<string>();
    private object queueLock = new object();
    private volatile bool running;
#if UNITY_ANDROID && !UNITY_EDITOR
    // Android 預設會丟掉 Wi-Fi 廣播封包（省電），要取得 MulticastLock 才收得到 ESP32 的廣播
    // 需要 CHANGE_WIFI_MULTICAST_STATE 權限（已寫在 Assets/Plugins/Android/AndroidManifest.xml）
    private AndroidJavaObject multicastLock;
#endif

    public static UdpController ins;
    public static UdpController Instance => ins;

    public float LastReceiveTime { get; private set; } = -999f;
    public string LastMessage { get; private set; } = "";
    public bool IsConnected => Time.unscaledTime - LastReceiveTime < connectionTimeout;

    // 場景中沒有 UdpController 時自動建立一個（例如直接從關卡場景按 Play）
    public static UdpController EnsureInstance()
    {
        if (ins != null) return ins;
        var found = FindObjectOfType<UdpController>();
        if (found != null) return found;
        var go = new GameObject("UdpController");
        return go.AddComponent<UdpController>();
    }

    void Awake()
    {
        if (ins != null && ins != this)
        {
            Destroy(gameObject);
            return;
        }
        ins = this;
        if (transform.parent == null) DontDestroyOnLoad(gameObject);
    }

    void Start()
    {
        if (ins != this) return;
        AcquireMulticastLock();
        try
        {
            ipTargetPoint = new IPEndPoint(IPAddress.Broadcast, port);
            ipEndPoint = new IPEndPoint(IPAddress.Any, port);
            udpClient = new UdpClient(ipEndPoint.Port);
            udpClient.EnableBroadcast = true;
            localIP = GetLocalIPAddress();
            running = true;
            receiveThread = new Thread(ReceiveData);
            receiveThread.IsBackground = true;
            receiveThread.Start();
            Debug.Log($"UDP 開啟成功！監聽於 {localIP}:{port}");
        }
        catch (Exception e)
        {
            Debug.LogError($"UDP 開啟失敗（port {port}）：{e.Message}");
        }
    }

    void Update()
    {
        // 在主執行緒觸發事件
        lock (queueLock)
        {
            while (receivedMessages.Count > 0)
            {
                string msg = receivedMessages.Dequeue();
                LastReceiveTime = Time.unscaledTime;
                LastMessage = msg;
                OnDataReceived?.Invoke(msg);
                MessageReceived?.Invoke(msg);
            }
        }
    }

    void ReceiveData()
    {
        while (running)
        {
            try
            {
                IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                byte[] receiveByte = udpClient.Receive(ref remote);
                string receiveData = System.Text.Encoding.UTF8.GetString(receiveByte);
                string senderIP = remote.Address.ToString();
                if (localIP == senderIP) continue; //不處存自己的資料
                // 把資料存到佇列，等 Update() 再觸發
                lock (queueLock)
                {
                    // 只保留最新的幾筆，避免卡頓時堆積延遲
                    while (receivedMessages.Count > 8) receivedMessages.Dequeue();
                    receivedMessages.Enqueue(receiveData);
                }
            }
            catch (SocketException)
            {
                if (!running) return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
        }
    }

    public void SendUDPData(string tempData)
    {
        if (udpClient == null) return;
        byte[] sendByte = System.Text.Encoding.UTF8.GetBytes(tempData);
        udpClient.Send(sendByte, sendByte.Length, ipTargetPoint);
    }

    void CloseSocket()
    {
        running = false;
        udpClient?.Close();
        udpClient = null;
        ReleaseMulticastLock();
    }

    void AcquireMulticastLock()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var context = activity.Call<AndroidJavaObject>("getApplicationContext"))
            using (var wifi = context.Call<AndroidJavaObject>("getSystemService", "wifi"))
            {
                multicastLock = wifi.Call<AndroidJavaObject>("createMulticastLock", "UdpController");
                multicastLock.Call("setReferenceCounted", false);
                multicastLock.Call("acquire");
            }
            Debug.Log("UDP：已取得 Android MulticastLock，可接收廣播封包");
        }
        catch (Exception e)
        {
            Debug.LogWarning($"UDP：取得 MulticastLock 失敗，可能收不到廣播封包：{e.Message}");
        }
#endif
    }

    void ReleaseMulticastLock()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            if (multicastLock != null && multicastLock.Call<bool>("isHeld")) multicastLock.Call("release");
        }
        catch (Exception) { }
        multicastLock?.Dispose();
        multicastLock = null;
#endif
    }

    private void OnDestroy()
    {
        if (ins == this)
        {
            CloseSocket();
            ins = null;
        }
    }

    private void OnApplicationQuit()
    {
        CloseSocket();
    }

    private string GetLocalIPAddress()
    {
        try
        {
            var host = Dns.GetHostEntry(Dns.GetHostName());
            foreach (var ip in host.AddressList)
            {
                if (ip.AddressFamily == AddressFamily.InterNetwork)
                    return ip.ToString();
            }
            return "127.0.0.1";
        }
        catch
        {
            return "127.0.0.1";
        }
    }
}
