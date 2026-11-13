using System.Collections.Generic;
using UnityEngine;

// 語音提示
//   Android 手機：使用系統內建的文字轉語音（TextToSpeech，中文）
//   Windows    ：使用 Windows 內建語音（SAPI）
//   也可以在 Inspector 指定錄好的音檔（key 對應 Speak 的 key），有音檔時優先播放
public class VoiceGuide : MonoBehaviour
{
    [System.Serializable]
    public class ClipEntry
    {
        public string key;
        public AudioClip clip;
    }

    public static VoiceGuide Instance { get; private set; }

    public bool voiceEnabled = true;
    [Tooltip("同一句話最短重複間隔（秒）")]
    public float repeatInterval = 3f;
    public List<ClipEntry> clips = new List<ClipEntry>();

    AudioSource source;
    readonly Dictionary<string, float> lastSpoken = new Dictionary<string, float>();

#if UNITY_ANDROID && !UNITY_EDITOR
    AndroidJavaObject tts;
    bool ttsReady;

    class InitListener : AndroidJavaProxy
    {
        readonly VoiceGuide owner;
        public InitListener(VoiceGuide owner) : base("android.speech.tts.TextToSpeech$OnInitListener") { this.owner = owner; }
        public void onInit(int status)
        {
            if (status != 0) return;
            var locale = new AndroidJavaObject("java.util.Locale", "zh", "TW");
            owner.tts.Call<int>("setLanguage", locale);
            owner.ttsReady = true;
        }
    }
#endif

    public static VoiceGuide EnsureInstance()
    {
        if (Instance != null) return Instance;
        var go = new GameObject("VoiceGuide");
        return go.AddComponent<VoiceGuide>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            var activity = new AndroidJavaClass("com.unity3d.player.UnityPlayer").GetStatic<AndroidJavaObject>("currentActivity");
            activity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
            {
                tts = new AndroidJavaObject("android.speech.tts.TextToSpeech", activity, new InitListener(this));
            }));
        }
        catch (System.Exception e) { Debug.LogWarning("TTS 初始化失敗：" + e.Message); }
#endif
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
#if UNITY_ANDROID && !UNITY_EDITOR
        try { tts?.Call("shutdown"); } catch { }
#endif
    }

    // key：用來對應音檔、避免同一句話連續重播；interrupt：打斷目前正在說的話
    public void Speak(string key, string text, bool interrupt = false)
    {
        if (!voiceEnabled || string.IsNullOrEmpty(text)) return;
        if (lastSpoken.TryGetValue(key, out float t) && Time.unscaledTime - t < repeatInterval) return;
        lastSpoken[key] = Time.unscaledTime;

        foreach (var c in clips)
        {
            if (c.key == key && c.clip != null)
            {
                if (interrupt) source.Stop();
                source.PlayOneShot(c.clip);
                return;
            }
        }
        SpeakText(text, interrupt);
    }

    void SpeakText(string text, bool interrupt)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (tts == null || !ttsReady) return;
        try
        {
            using (var bundle = new AndroidJavaObject("android.os.Bundle"))
                tts.Call<int>("speak", text, interrupt ? 0 : 1, bundle, "yibi" + Time.frameCount);
        }
        catch (System.Exception e) { Debug.LogWarning("TTS 播放失敗：" + e.Message); }
#elif UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        WindowsSpeech.Speak(text, interrupt);
#else
        Debug.Log("[語音] " + text);
#endif
    }

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
    // 透過 PowerShell 呼叫 Windows 內建語音（不會卡住遊戲）
    static class WindowsSpeech
    {
        static System.Diagnostics.Process current;

        public static void Speak(string text, bool interrupt)
        {
            try
            {
                if (current != null && !current.HasExited)
                {
                    if (!interrupt) return;
                    current.Kill();
                }
                string safe = text.Replace("'", "''");
                string script = "Add-Type -AssemblyName System.Speech; $s = New-Object System.Speech.Synthesis.SpeechSynthesizer; " +
                                "$v = $s.GetInstalledVoices() | Where-Object { $_.VoiceInfo.Culture.Name -like 'zh*' } | Select-Object -First 1; " +
                                "if ($v) { $s.SelectVoice($v.VoiceInfo.Name) }; $s.Speak('" + safe + "')";
                string encoded = System.Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
                var psi = new System.Diagnostics.ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -EncodedCommand " + encoded)
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
                };
                current = System.Diagnostics.Process.Start(psi);
            }
            catch (System.Exception e)
            {
                Debug.Log("[語音] " + text + "（" + e.Message + "）");
            }
        }
    }
#endif
}
