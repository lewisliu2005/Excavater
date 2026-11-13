using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

// 測驗畫面（第二～四站共用）：計時、步驟提示、警告、儀表符號測驗、結算畫面
// 戴 VR（左右眼分割畫面）時，提示文字會在左右眼各顯示一份
public class ExamHud : MonoBehaviour
{
    class InfoPanel
    {
        public Text title, timer, instruction, status, warning;
    }

    readonly List<InfoPanel> panels = new List<InfoPanel>();
    Canvas canvas;
    RectTransform hudRoot;
    Button lockButton;
    float warningUntil;

    // 測驗
    RectTransform quizRoot;
    Image quizImage;
    Text quizHeader, quizTimer;
    System.Action<int> onAnswer;

    // 準備中 / 結果
    RectTransform overlayRoot;
    Text overlayText;
    RectTransform resultRoot;
    Text resultText;
    ScrollRect resultScroll;

    public void Build(bool stereo, UnityAction onBack, UnityAction onResetView, UnityAction onToggleLock, UnityAction onRetry, string[] optionLabels, string helpText = null)
    {
        canvas = UiFactory.CreateCanvas("Station2 HUD", 10);
        canvas.transform.SetParent(transform, false);

        // ===== 行駛中提示 =====
        hudRoot = UiFactory.CreateRect("HUD", canvas.transform).Anchor(Vector2.zero, Vector2.one);
        if (stereo)
        {
            panels.Add(CreateInfoPanel(hudRoot, new Vector2(0f, 0f), new Vector2(0.5f, 1f), 0.8f));
            panels.Add(CreateInfoPanel(hudRoot, new Vector2(0.5f, 0f), new Vector2(1f, 1f), 0.8f));
        }
        else
        {
            panels.Add(CreateInfoPanel(hudRoot, new Vector2(0.15f, 0f), new Vector2(0.85f, 1f), 1f));
        }

        // 按鈕（只顯示一份）
        var back = UiFactory.CreateButton("Back", hudRoot, "返回選擇模式", 30, onBack);
        ((RectTransform)back.transform).Anchor(new Vector2(0, 1), new Vector2(0, 1), new Vector2(20, -90), new Vector2(240, -20));
        var reset = UiFactory.CreateButton("ResetView", hudRoot, "重設視角", 30, onResetView, new Color(0.75f, 0.85f, 1f));
        ((RectTransform)reset.transform).Anchor(new Vector2(0, 1), new Vector2(0, 1), new Vector2(260, -90), new Vector2(460, -20));
        lockButton = UiFactory.CreateButton("HydraulicLock", hudRoot, "液壓鎖制：關", 30, onToggleLock, new Color(0.8f, 0.8f, 0.8f));
        ((RectTransform)lockButton.transform).Anchor(new Vector2(1, 1), new Vector2(1, 1), new Vector2(-300, -90), new Vector2(-20, -20));

        // ===== 儀表符號辨識 =====
        quizRoot = UiFactory.CreatePanel("Quiz", canvas.transform, UiFactory.PanelColor).rectTransform.Anchor(Vector2.zero, Vector2.one);
        quizHeader = UiFactory.CreateText("Header", quizRoot, "", 44, TextAnchor.UpperLeft);
        quizHeader.rectTransform.Anchor(new Vector2(0, 1), new Vector2(1, 1), new Vector2(60, -140), new Vector2(-60, -30));
        quizTimer = UiFactory.CreateText("Timer", quizRoot, "", 56, TextAnchor.UpperRight, new Color(1f, 0.85f, 0.3f));
        quizTimer.rectTransform.Anchor(new Vector2(0, 1), new Vector2(1, 1), new Vector2(60, -140), new Vector2(-60, -30));
        var imgBg = UiFactory.CreatePanel("SymbolBg", quizRoot, Color.white);
        imgBg.rectTransform.Anchor(new Vector2(0.04f, 0.12f), new Vector2(0.36f, 0.82f));
        quizImage = UiFactory.CreatePanel("Symbol", imgBg.transform, Color.white);
        quizImage.preserveAspect = true;
        quizImage.rectTransform.Anchor(Vector2.zero, Vector2.one, new Vector2(30, 30), new Vector2(-30, -30));
        var grid = UiFactory.CreateRect("Options", quizRoot).Anchor(new Vector2(0.4f, 0.08f), new Vector2(0.97f, 0.84f));
        int cols = 3, rows = Mathf.CeilToInt(optionLabels.Length / (float)cols);
        for (int i = 0; i < optionLabels.Length; i++)
        {
            int index = i;
            int c = i % cols, r = i / cols;
            var b = UiFactory.CreateButton("Option" + i, grid, optionLabels[i], 34, () => onAnswer?.Invoke(index), new Color(0.93f, 0.93f, 0.93f));
            ((RectTransform)b.transform).Anchor(new Vector2(c / (float)cols, 1f - (r + 1) / (float)rows), new Vector2((c + 1) / (float)cols, 1f - r / (float)rows), new Vector2(8, 8), new Vector2(-8, -8));
        }
        quizRoot.gameObject.SetActive(false);

        // ===== 準備中 =====
        overlayRoot = UiFactory.CreatePanel("Overlay", canvas.transform, new Color(0, 0, 0, 0.75f)).rectTransform.Anchor(Vector2.zero, Vector2.one);
        overlayText = UiFactory.CreateText("Text", overlayRoot, "", 48);
        overlayText.rectTransform.Anchor(Vector2.zero, Vector2.one, new Vector2(80, 80), new Vector2(-80, -80));
        overlayRoot.gameObject.SetActive(false);

        // ===== 結果 =====
        resultRoot = UiFactory.CreatePanel("Result", canvas.transform, new Color(0.05f, 0.07f, 0.09f, 0.97f)).rectTransform.Anchor(Vector2.zero, Vector2.one);
        var viewport = UiFactory.CreatePanel("Viewport", resultRoot, new Color(1, 1, 1, 0.02f));
        viewport.rectTransform.Anchor(Vector2.zero, Vector2.one, new Vector2(60, 140), new Vector2(-60, -30));
        viewport.gameObject.AddComponent<RectMask2D>();
        resultText = UiFactory.CreateText("Text", viewport.transform, "", 34, TextAnchor.UpperLeft);
        resultText.supportRichText = true;
        var rt = resultText.rectTransform;
        rt.anchorMin = new Vector2(0, 1); rt.anchorMax = new Vector2(1, 1); rt.pivot = new Vector2(0.5f, 1f);
        rt.offsetMin = new Vector2(20, 0); rt.offsetMax = new Vector2(-20, 0);
        var fitter = resultText.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        resultScroll = viewport.gameObject.AddComponent<ScrollRect>();
        resultScroll.content = rt;
        resultScroll.horizontal = false;
        resultScroll.viewport = viewport.rectTransform;
        resultScroll.scrollSensitivity = 40f;
        var retry = UiFactory.CreateButton("Retry", resultRoot, "再測一次", 36, onRetry);
        ((RectTransform)retry.transform).Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(-420, 30), new Vector2(-20, 120));
        var menu = UiFactory.CreateButton("Menu", resultRoot, "返回選擇模式", 36, onBack, new Color(0.75f, 0.85f, 1f));
        ((RectTransform)menu.transform).Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(20, 30), new Vector2(420, 120));
        resultRoot.gameObject.SetActive(false);

        // ===== 鍵盤按鍵說明（H） =====
        KeyboardHelp.CreateHint(canvas.transform);
        helpPanel = KeyboardHelp.Create(canvas.transform, helpText ?? (KeyboardHelp.Driving + KeyboardHelp.Station2Extra));
    }

    GameObject helpPanel;

    public void ToggleHelp()
    {
        if (helpPanel == null) return;
        helpPanel.SetActive(!helpPanel.activeSelf);
        helpPanel.transform.SetAsLastSibling();
    }

    InfoPanel CreateInfoPanel(RectTransform parent, Vector2 min, Vector2 max, float scale)
    {
        var area = UiFactory.CreateRect("Info", parent).Anchor(min, max);
        var p = new InfoPanel();
        int big = Mathf.RoundToInt(40 * scale);
        var bar = UiFactory.CreatePanel("Bar", area, new Color(0, 0, 0, 0.45f));
        bar.raycastTarget = false;
        bar.rectTransform.Anchor(new Vector2(0.12f, 1f), new Vector2(0.88f, 1f), new Vector2(0, -330 * scale), new Vector2(0, -105 * scale));
        p.title = UiFactory.CreateText("Title", bar.transform, "", Mathf.RoundToInt(28 * scale), TextAnchor.UpperLeft, new Color(0.8f, 0.9f, 1f));
        p.title.rectTransform.Anchor(Vector2.zero, Vector2.one, new Vector2(18, 10), new Vector2(-18, -8));
        p.timer = UiFactory.CreateText("Timer", bar.transform, "", Mathf.RoundToInt(48 * scale), TextAnchor.UpperRight, new Color(1f, 0.85f, 0.3f));
        p.timer.rectTransform.Anchor(Vector2.zero, Vector2.one, new Vector2(18, 10), new Vector2(-18, -4));
        p.instruction = UiFactory.CreateText("Instruction", bar.transform, "", big, TextAnchor.MiddleCenter, new Color(1f, 0.95f, 0.5f));
        p.instruction.rectTransform.Anchor(Vector2.zero, Vector2.one, new Vector2(18, 50 * scale), new Vector2(-18, -60 * scale));
        p.status = UiFactory.CreateText("Status", bar.transform, "", Mathf.RoundToInt(28 * scale), TextAnchor.LowerCenter);
        p.status.supportRichText = true;
        p.status.rectTransform.Anchor(Vector2.zero, Vector2.one, new Vector2(18, 8), new Vector2(-18, -8));
        p.warning = UiFactory.CreateText("Warning", area, "", Mathf.RoundToInt(56 * scale), TextAnchor.MiddleCenter, UiFactory.FailColor);
        p.warning.rectTransform.Anchor(new Vector2(0.05f, 0.25f), new Vector2(0.95f, 0.45f));
        return p;
    }

    void Update()
    {
        if (panels.Count == 0) return;
        float a = Mathf.Clamp01((warningUntil - Time.unscaledTime) / 0.5f);
        foreach (var p in panels)
        {
            var c = p.warning.color; c.a = a; p.warning.color = c;
        }
    }

    public void SetHudVisible(bool visible) => hudRoot.gameObject.SetActive(visible);
    public void SetTitle(string s) { foreach (var p in panels) p.title.text = s; }
    public void SetTimer(string s) { foreach (var p in panels) p.timer.text = s; }
    public void SetInstruction(string s) { foreach (var p in panels) p.instruction.text = s; }
    public void SetStatus(string s) { foreach (var p in panels) p.status.text = s; }

    public void ShowWarning(string s, float seconds = 2.5f)
    {
        foreach (var p in panels) p.warning.text = s;
        warningUntil = Time.unscaledTime + seconds;
    }

    public void SetLockState(bool locked)
    {
        lockButton.SetLabel(locked ? "液壓鎖制：開" : "液壓鎖制：關");
        lockButton.GetComponent<Image>().color = locked ? UiFactory.PassColor : new Color(0.8f, 0.8f, 0.8f);
    }

    public void ShowOverlay(string text)
    {
        overlayRoot.gameObject.SetActive(!string.IsNullOrEmpty(text));
        overlayText.text = text;
    }

    public void ShowQuiz(bool show, System.Action<int> answerCallback = null)
    {
        quizRoot.gameObject.SetActive(show);
        onAnswer = answerCallback;
    }

    public void SetQuizQuestion(Sprite sprite, string header)
    {
        quizImage.sprite = sprite;
        quizImage.color = sprite != null ? Color.white : new Color(0.8f, 0.8f, 0.8f);
        quizHeader.text = header;
    }

    public void SetQuizTimer(string s) => quizTimer.text = s;

    public void ShowResult(string richText)
    {
        hudRoot.gameObject.SetActive(false);
        quizRoot.gameObject.SetActive(false);
        overlayRoot.gameObject.SetActive(false);
        resultRoot.gameObject.SetActive(true);
        resultText.text = richText;
        Canvas.ForceUpdateCanvases();
        resultScroll.verticalNormalizedPosition = 1f;
    }
}
