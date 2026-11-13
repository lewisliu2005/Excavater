using UnityEngine;
using UnityEngine.UI;

// 鍵盤測試用的按鍵說明（按 H 顯示／隱藏）
public static class KeyboardHelp
{
    public const string Driving =
        "<b>【行駛】</b>\n" +
        "↑ / ↓　兩側履帶前進 / 後退\n" +
        "← / →　原地轉向\n" +
        "Q / A　左履帶前進 / 後退\n" +
        "E / D　右履帶前進 / 後退\n" +
        "\n<b>【手臂】</b>\n" +
        "J / L　上機體向左 / 向右迴旋\n" +
        "I / K　大臂上升 / 下降\n" +
        "U / O　小臂收回 / 伸出\n" +
        "N / M　挖斗收回（挖） / 張開（卸）\n" +
        "\n按住左 Shift：慢速微調\n" +
        "空白鍵：液壓鎖制 開 / 關\n" +
        "R：重設視角　Esc：返回選擇模式\n" +
        "H：顯示 / 隱藏本說明";

    public const string Station2Extra =
        "\n\n<b>【第二站】</b>\n" +
        "儀表符號測驗：按 A～O 選答案，Tab 略過測驗\n" +
        "結算畫面：Enter 再測一次，Esc 返回選擇模式";

    public const string CommonExtra =
        "\n\n結算畫面：Enter 再測一次，Esc 返回選擇模式";

    public const string Hint = "H：按鍵說明";

    // 在畫面右下角建立說明面板，回傳面板物件（預設隱藏）
    public static GameObject Create(Transform canvas, string text)
    {
        var panel = UiFactory.CreatePanel("KeyboardHelp", canvas, new Color(0f, 0f, 0f, 0.8f));
        panel.raycastTarget = false;
        panel.rectTransform.Anchor(new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-700f, 20f), new Vector2(-20f, 760f));
        var t = UiFactory.CreateText("Text", panel.transform, text, 28, TextAnchor.UpperLeft);
        t.supportRichText = true;
        t.rectTransform.Anchor(Vector2.zero, Vector2.one, new Vector2(24f, 16f), new Vector2(-16f, -16f));
        panel.gameObject.SetActive(false);
        return panel.gameObject;
    }

    // 畫面左下角的小提示「H：按鍵說明」
    public static void CreateHint(Transform canvas)
    {
        var t = UiFactory.CreateText("KeyboardHint", canvas, Hint, 24, TextAnchor.LowerLeft, new Color(1f, 1f, 1f, 0.7f));
        t.rectTransform.Anchor(Vector2.zero, Vector2.zero, new Vector2(20f, 12f), new Vector2(400f, 50f));
    }
}
