using UnityEngine.SceneManagement;

// 場景流程：Menu（主選單）→ Select Mode（選擇測驗）→ 關卡操作畫面
// 從關卡返回時直接回到 Select Mode，不必再按一次 Select Mode
public static class SceneFlow
{
    public const string MenuScene = "Menu";

    // Menu 場景載入後是否直接顯示 Select Mode
    public static bool OpenSelectModeOnMenu { get; set; }

    public static void BackToSelectMode()
    {
        OpenSelectModeOnMenu = true;
        SceneManager.LoadScene(MenuScene);
    }

    public static void BackToMainMenu()
    {
        OpenSelectModeOnMenu = false;
        SceneManager.LoadScene(MenuScene);
    }

    public static void Reload() => SceneManager.LoadScene(SceneManager.GetActiveScene().name);
}
