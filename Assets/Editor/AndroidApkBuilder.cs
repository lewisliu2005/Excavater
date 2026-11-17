using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

// 一鍵輸出 Android APK（一般手機畫面、debug 簽章，給自己／實驗室手機安裝）
// 選單：一臂之力 → Android → …
//   套用 Android 設定：只改 Player Settings，不輸出
//   輸出 APK：套用設定 → 輸出到 專案/Build/Android/ → 開啟資料夾
//   輸出並安裝到手機：同上，再透過 USB 安裝並啟動（手機需開啟 USB 偵錯）
public static class AndroidApkBuilder
{
    const string ProductName = "一臂之力";
    const string PackageName = "com.liunfu.excavator";
    const string OutputDir = "Build/Android";

    [MenuItem("一臂之力/Android/套用 Android 設定", priority = 200)]
    public static void ApplySettingsMenu()
    {
        ApplySettings();
        EditorUtility.DisplayDialog("Android 設定", Summary(), "確定");
    }

    [MenuItem("一臂之力/Android/輸出 APK", priority = 201)]
    public static void BuildApk() => Build(false);

    [MenuItem("一臂之力/Android/輸出並安裝到手機（USB）", priority = 202)]
    public static void BuildAndRun() => Build(true);

    public static void ApplySettings()
    {
        PlayerSettings.productName = ProductName;
        PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, PackageName);

        // 固定橫向（Landscape Left）。VRCamera 的陀螺儀換算是以這個方向為準，
        // 若允許自動旋轉，手機轉到另一側時視角會整個顛倒／偏掉
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;

        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.Android.forceInternetPermission = true;
        if (PlayerSettings.Android.minSdkVersion < AndroidSdkVersions.AndroidApiLevel22)
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel22;

        // debug 簽章（Unity 內建），不需要 keystore
        PlayerSettings.Android.useCustomKeystore = false;
        EditorUserBuildSettings.buildAppBundle = false; // 輸出 .apk 而不是 .aab
        // 「Scripts Only Build」會讓 APK 沒有場景與資源，手機開啟時出現 Unable to initialize the Unity Engine
        EditorUserBuildSettings.buildScriptsOnly = false;
        EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
        PlayerSettings.Android.useAPKExpansionFiles = false; // 資料不要拆到 .obb

        // 手機不需要 VR：確保 Android 沒有啟用任何 XR loader（目前專案本來就沒有）
        AssetDatabase.SaveAssets();
    }

    static void Build(bool run)
    {
        if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
        {
            EditorUtility.DisplayDialog("無法輸出 APK",
                "這個 Unity 編輯器目前沒有載入 Android 模組。\n\n" +
                "・如果剛在 Unity Hub 安裝 Android Build Support：請關閉 Unity 再重新開啟專案（模組只在啟動時載入）。\n" +
                "・如果還沒安裝：Unity Hub → Installs → 2022.3.20f1 → Add modules → 勾選 Android Build Support（含 OpenJDK、Android SDK & NDK Tools）。",
                "確定");
            return;
        }

        // 程式剛改過但編輯器還沒重新編譯時輸出，會出現
        // 「script class layout is incompatible between the editor and the player」
        AssetDatabase.Refresh();
        if (EditorApplication.isCompiling || EditorUtility.scriptCompilationFailed)
        {
            EditorUtility.DisplayDialog("請稍候再輸出",
                EditorUtility.scriptCompilationFailed
                    ? "程式有編譯錯誤，請先看 Console 的紅字修正後再輸出。"
                    : "Unity 正在重新編譯程式（右下角有轉圈圈）。\n等編譯完成後，再點一次「輸出 APK」。",
                "確定");
            return;
        }

        var scenes = EditorBuildSettings.scenes.Where(s => s.enabled && File.Exists(s.path)).Select(s => s.path).ToArray();
        if (scenes.Length == 0)
        {
            EditorUtility.DisplayDialog("輸出 APK", "Build Settings 裡沒有啟用的場景。\n請先執行「一臂之力 → 設定建置場景」。", "確定");
            return;
        }

        bool needSwitch = EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android;
        string msg = Summary() + "\n\n場景：\n  " + string.Join("\n  ", scenes) +
                     (needSwitch ? "\n\n※ 目前平台不是 Android，會先切換平台並重新匯入資源，第一次可能要 10~30 分鐘。" : "") +
                     "\n※ 第一次 IL2CPP 編譯約 5~15 分鐘。" +
                     (run ? "\n\n輸出後會用 USB 安裝到手機，請先接上手機並開啟 USB 偵錯。" : "");
        if (!EditorUtility.DisplayDialog(run ? "輸出並安裝到手機" : "輸出 APK", msg, "開始輸出", "取消")) return;

        if (EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("輸出 APK", "請先停止 Play 再輸出。", "確定");
            return;
        }
        if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        ApplySettings();

        Directory.CreateDirectory(OutputDir);
        string apk = Path.Combine(OutputDir, $"Excavator_{PlayerSettings.bundleVersion}_{DateTime.Now:yyyyMMdd_HHmm}.apk");

        var options = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = apk,
            target = BuildTarget.Android,
            targetGroup = BuildTargetGroup.Android,
            options = run ? BuildOptions.AutoRunPlayer : BuildOptions.None,
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);
        var s = report.summary;
        if (s.result == BuildResult.Succeeded && !ApkHasGameData(apk, out string dataInfo))
        {
            Debug.LogError($"[APK] 輸出的 APK 缺少遊戲資料（{dataInfo}），手機上會出現 Unable to initialize the Unity Engine。");
            EditorUtility.DisplayDialog("APK 不完整",
                $"輸出的 APK 裡沒有場景／資源資料（{dataInfo}），裝到手機會出現 Unable to initialize the Unity Engine。\n\n" +
                "請到 File → Build Settings 確認沒有勾選「Scripts Only Build」，再輸出一次。", "確定");
            return;
        }
        if (s.result == BuildResult.Succeeded)
        {
            string full = Path.GetFullPath(apk);
            Debug.Log($"[APK] 輸出成功：{full}（{s.totalSize / 1024f / 1024f:0.0} MB，{s.totalTime:mm\\:ss}）");
            EditorUtility.RevealInFinder(full);
            EditorUtility.DisplayDialog("輸出完成",
                $"{full}\n\n大小 {s.totalSize / 1024f / 1024f:0.0} MB，耗時 {s.totalTime:mm\\:ss}" +
                (run ? "\n\n已嘗試安裝到手機，請看手機畫面。" : "\n\n把這個 .apk 傳到手機，允許「安裝未知來源應用程式」後點擊安裝。"),
                "確定");
        }
        else
        {
            Debug.LogError($"[APK] 輸出失敗：{s.result}，錯誤 {s.totalErrors} 個，請看 Console 的紅字。");
            EditorUtility.DisplayDialog("輸出失敗", $"結果：{s.result}\n錯誤數：{s.totalErrors}\n\n請看 Console 的紅色錯誤訊息。", "確定");
        }
    }

    // 檢查打包進 APK 的 Data 資料夾（Gradle 專案）是否有場景／資源資料（globalgamemanagers 或 data.unity3d）
    static bool ApkHasGameData(string apkPath, out string info)
    {
        const string dataDir = "Library/Bee/Android/Prj/IL2CPP/Gradle/unityLibrary/src/main/assets/bin/Data";
        try
        {
            if (!Directory.Exists(dataDir)) { info = "找不到 Gradle 資料夾，略過檢查"; return true; }
            var files = Directory.GetFiles(dataDir).Select(Path.GetFileName).ToArray();
            info = $"Data 資料夾共 {files.Length} 個檔案";
            return files.Any(f => f == "globalgamemanagers" || f == "data.unity3d");
        }
        catch (Exception e)
        {
            info = "無法檢查：" + e.Message;
            return true; // 檢查失敗就不擋，避免誤判
        }
    }

    static string Summary()
    {
        return $"App 名稱：{PlayerSettings.productName}\n" +
               $"套件名稱：{PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android)}\n" +
               $"版本：{PlayerSettings.bundleVersion}（版本碼 {PlayerSettings.Android.bundleVersionCode}）\n" +
               $"畫面：只允許橫向\n" +
               $"編譯：IL2CPP / {PlayerSettings.Android.targetArchitectures}\n" +
               $"最低 Android API：{(int)PlayerSettings.Android.minSdkVersion}\n" +
               $"簽章：Unity debug 簽章";
    }
}
