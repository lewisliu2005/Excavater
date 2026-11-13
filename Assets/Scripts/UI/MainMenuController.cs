using UnityEngine;
using UnityEngine.SceneManagement;

// 主選單（Menu 場景）：Menu 面板 → Select Mode 面板 → 載入關卡場景
public class MainMenuController : MonoBehaviour
{
    [Header("面板")]
    public GameObject menuPanel;
    public GameObject selectPanel;

    [Header("Wi-Fi 連線圖示（ESP32 有資料時顯示 wifiOk）")]
    public GameObject wifiOk;
    public GameObject wifiNOk;

    [Header("關卡場景名稱")]
    public string station2Scene = "SampleScene2";
    public string station3Scene = "SampleScene3";
    public string station4Scene = "SampleScene4";

    UdpController udp;

    void Start()
    {
        udp = UdpController.EnsureInstance();
        // 從關卡返回時直接顯示 Select Mode
        if (SceneFlow.OpenSelectModeOnMenu)
        {
            SceneFlow.OpenSelectModeOnMenu = false;
            ShowSelectMode();
        }
        else ShowMenu();
    }

    void Update()
    {
        HandleShortcuts();
        bool ok = udp != null && udp.IsConnected;
        if (wifiOk != null && wifiOk.activeSelf != ok) wifiOk.SetActive(ok);
        if (wifiNOk != null && wifiNOk.activeSelf == ok) wifiNOk.SetActive(!ok);
    }

    // 鍵盤快捷鍵（電腦測試用）：1 / Enter 第二站、2 第三站、3 第四站、Esc 返回或離開
    void HandleShortcuts()
    {
        bool selecting = selectPanel != null && selectPanel.activeSelf;
        if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1)) { LoadStation2(); return; }
        if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2)) { LoadStation3(); return; }
        if (Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3)) { LoadStation4(); return; }
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
        {
            if (selecting) LoadStation2(); else ShowSelectMode();
        }
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (selecting) ShowMenu(); else QuitGame();
        }
    }

    public void ShowMenu()
    {
        if (menuPanel != null) menuPanel.SetActive(true);
        if (selectPanel != null) selectPanel.SetActive(false);
    }

    public void ShowSelectMode()
    {
        if (menuPanel != null) menuPanel.SetActive(false);
        if (selectPanel != null) selectPanel.SetActive(true);
    }

    public void LoadStation2() => SceneManager.LoadScene(station2Scene);
    public void LoadStation3() => SceneManager.LoadScene(station3Scene);
    public void LoadStation4() => SceneManager.LoadScene(station4Scene);

    public void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
