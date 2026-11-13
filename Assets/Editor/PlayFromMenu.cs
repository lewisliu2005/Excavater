using UnityEditor;
using UnityEditor.SceneManagement;

// 在 Unity 編輯器按 Play 時，不論目前開的是哪個場景，都從 Menu 開始（和手機上的流程相同）
// 上方選單「一臂之力 → 按 Play 從 Menu 開始」可以開關
[InitializeOnLoad]
public static class PlayFromMenu
{
    const string PrefKey = "YiBi.PlayFromMenu";
    const string MenuPath = "一臂之力/按 Play 從 Menu 開始";
    const string MenuScenePath = "Assets/Scenes/Menu.unity";

    static PlayFromMenu()
    {
        EditorApplication.delayCall += Apply;
    }

    static bool Enabled
    {
        get => EditorPrefs.GetBool(PrefKey, true);
        set => EditorPrefs.SetBool(PrefKey, value);
    }

    static void Apply()
    {
        EditorSceneManager.playModeStartScene = Enabled ? AssetDatabase.LoadAssetAtPath<SceneAsset>(MenuScenePath) : null;
    }

    [MenuItem(MenuPath)]
    static void Toggle()
    {
        Enabled = !Enabled;
        Apply();
    }

    [MenuItem(MenuPath, true)]
    static bool ToggleValidate()
    {
        Menu.SetChecked(MenuPath, Enabled);
        return true;
    }
}
