using UnityEngine;

// UDP / 搖桿除錯畫面：Play 時按 F2 開關
// 顯示 Unity 實際收到的原始字串、6 個數值、換算後的履帶輸入與行駛狀態，
// 用來判斷「Unity 沒收到數值」還是「收到了但被擋掉（不動區、液壓鎖制、行駛停用…）」。
public class UdpDebugOverlay : MonoBehaviour
{
    public KeyCode toggleKey = KeyCode.F2;
    public bool visible = false;

    string lastMsg = "(尚未收到)";
    int msgCount, msgCountWindow;
    float rate, rateTimer;
    ExcavatorController ex;
    GUIStyle style;

    static readonly string[] Labels = { "L 左履帶", "R 右履帶", "小臂", "迴旋", "大臂", "挖斗" };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (FindObjectOfType<UdpDebugOverlay>() != null) return;
        var go = new GameObject("UdpDebugOverlay");
        DontDestroyOnLoad(go);
        go.AddComponent<UdpDebugOverlay>();
    }

    void OnEnable() { UdpController.MessageReceived += OnMsg; }
    void OnDisable() { UdpController.MessageReceived -= OnMsg; }

    void OnMsg(string msg)
    {
        lastMsg = msg;
        msgCount++;
        msgCountWindow++;
    }

    void Update()
    {
        if (Input.GetKeyDown(toggleKey)) visible = !visible;
        rateTimer += Time.unscaledDeltaTime;
        if (rateTimer >= 1f)
        {
            rate = msgCountWindow / rateTimer;
            msgCountWindow = 0;
            rateTimer = 0f;
        }
        if (ex == null) ex = FindObjectOfType<ExcavatorController>();
    }

    void OnGUI()
    {
        if (!visible) return;
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 16, richText = true, wordWrap = false };
            style.normal.textColor = Color.white;
        }

        var sb = new System.Text.StringBuilder();
        var udp = UdpController.Instance;
        sb.AppendLine("<b>UDP 除錯（F2 關閉）</b>");
        sb.AppendLine(udp == null ? "<color=red>UdpController 不存在</color>"
            : $"Port {udp.port}  連線：{(udp.IsConnected ? "<color=lime>已連線</color>" : "<color=red>未連線</color>")}  {rate:0} 筆/秒  共 {msgCount} 筆");

        string shown = lastMsg.Length > 80 ? lastMsg.Substring(0, 80) + "…" : lastMsg;
        sb.AppendLine($"原始字串：[{Escape(shown)}]");
        string[] parts = lastMsg.Split(',');
        sb.AppendLine($"欄位數：{parts.Length}{(parts.Length < 6 ? "  <color=red>少於 6 個，整筆會被忽略</color>" : "")}");

        if (ex != null)
        {
            for (int i = 0; i < 6; i++)
            {
                string field = i < parts.Length ? parts[i].Trim() : "(無)";
                bool ok = i < parts.Length && float.TryParse(field, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _);
                string note = ok ? "" : "  <color=red>無法解析，維持舊值</color>";
                if (i < 2)
                {
                    float v = ex.LastRawValues[i];
                    if (ok && v >= ex.trackBackwardStart && v <= ex.trackForwardStart)
                        note += $"  <color=yellow>不動區（{ex.trackBackwardStart:0}~{ex.trackForwardStart:0}）</color>";
                }
                else if (ok && ex.LastRawValues[i] >= ex.armDeadLow && ex.LastRawValues[i] <= ex.armDeadHigh)
                {
                    note += "  <color=grey>不動區</color>";
                }
                sb.AppendLine($"[{i}] {Labels[i],-6} 欄位={field,-8} 使用值={ex.LastRawValues[i]:0}{note}");
            }
            sb.AppendLine($"履帶輸入 L={ex.LeftInput:0.00}  R={ex.RightInput:0.00}   （-1~1，0 = 不動）");
            sb.AppendLine($"行駛允許：{YesNo(ex.DriveEnabled)}   手臂允許：{YesNo(ex.ArmsEnabled)}   液壓鎖制：{(ex.HydraulicLocked ? "<color=red>鎖住</color>" : "解除")}");
            sb.AppendLine($"前進速度 {ex.ForwardSpeed:0.00}   轉向 {ex.YawRate:0.0} 度/秒   Rigidbody 運動學：{(ex.Body != null && ex.Body.isKinematic ? "<color=red>是（不會移動）</color>" : "否")}");
            sb.AppendLine($"挖土機物件：{ex.name}");
        }
        else
        {
            sb.AppendLine("<color=yellow>這個場景沒有 ExcavatorController</color>");
        }

        var content = new GUIContent(sb.ToString());
        Vector2 size = style.CalcSize(content);
        GUI.Box(new Rect(10, 10, size.x + 10, size.y + 10), content, style);
    }

    static string YesNo(bool b) => b ? "<color=lime>是</color>" : "<color=red>否</color>";

    static string Escape(string s)
    {
        return s.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t").Replace("<", "‹");
    }
}
