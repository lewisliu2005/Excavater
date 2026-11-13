using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// 用程式建立 UI（使用 Unity 內建字型，手機與電腦都會自動以系統中文字型顯示）
public static class UiFactory
{
    static Font font;
    public static Font DefaultFont
    {
        get
        {
            if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            return font;
        }
    }

    public static readonly Color PanelColor = new Color(0.08f, 0.1f, 0.13f, 0.92f);
    public static readonly Color ButtonColor = new Color(0.95f, 0.65f, 0.1f, 1f);
    public static readonly Color PassColor = new Color(0.3f, 0.85f, 0.4f);
    public static readonly Color FailColor = new Color(1f, 0.35f, 0.3f);

    public static Canvas CreateCanvas(string name, int sortingOrder)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;
        var scaler = go.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        go.AddComponent<GraphicRaycaster>();
        EnsureEventSystem();
        return canvas;
    }

    public static void EnsureEventSystem()
    {
        if (Object.FindObjectOfType<EventSystem>() != null) return;
        var es = new GameObject("EventSystem");
        es.AddComponent<EventSystem>();
        es.AddComponent<StandaloneInputModule>();
    }

    public static RectTransform CreateRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        return rt;
    }

    public static RectTransform Anchor(this RectTransform rt, Vector2 min, Vector2 max, Vector2 offsetMin = default, Vector2 offsetMax = default)
    {
        rt.anchorMin = min; rt.anchorMax = max;
        rt.offsetMin = offsetMin; rt.offsetMax = offsetMax;
        return rt;
    }

    public static Image CreatePanel(string name, Transform parent, Color color)
    {
        var rt = CreateRect(name, parent);
        var img = rt.gameObject.AddComponent<Image>();
        img.color = color;
        return img;
    }

    public static Text CreateText(string name, Transform parent, string text, int size, TextAnchor align = TextAnchor.MiddleCenter, Color? color = null)
    {
        var rt = CreateRect(name, parent);
        var t = rt.gameObject.AddComponent<Text>();
        t.font = DefaultFont;
        t.text = text;
        t.fontSize = size;
        t.alignment = align;
        t.color = color ?? Color.white;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        var outline = rt.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(0, 0, 0, 0.6f);
        outline.effectDistance = new Vector2(1.5f, -1.5f);
        return t;
    }

    public static Button CreateButton(string name, Transform parent, string label, int fontSize, UnityAction onClick, Color? color = null)
    {
        var img = CreatePanel(name, parent, color ?? ButtonColor);
        var btn = img.gameObject.AddComponent<Button>();
        var colors = btn.colors;
        colors.highlightedColor = new Color(1f, 1f, 1f, 0.9f);
        colors.pressedColor = new Color(0.7f, 0.7f, 0.7f, 1f);
        btn.colors = colors;
        if (onClick != null) btn.onClick.AddListener(onClick);
        var t = CreateText("Label", img.transform, label, fontSize, TextAnchor.MiddleCenter, new Color(0.1f, 0.1f, 0.1f));
        Object.Destroy(t.GetComponent<Outline>());
        t.rectTransform.Anchor(Vector2.zero, Vector2.one);
        return btn;
    }

    public static void SetLabel(this Button b, string label)
    {
        var t = b.GetComponentInChildren<Text>();
        if (t != null) t.text = label;
    }

    public static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);

    public static string Colored(string s, Color c) => $"<color=#{Hex(c)}>{s}</color>";

    public static string FormatTime(float seconds)
    {
        if (seconds < 0) seconds = 0;
        int m = Mathf.FloorToInt(seconds / 60f);
        int s = Mathf.FloorToInt(seconds % 60f);
        return $"{m:00}:{s:00}";
    }
}
