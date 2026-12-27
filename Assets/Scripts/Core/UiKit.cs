using System;
using UnityEngine;
using UnityEngine.UIElements;

// A scene may still carry serialized components for the old layout. Its controllers
// stay alive for bootstrap and input, but the old drawing and hit testing must stop.
public static class UiKit
{
    public static void Retire(Canvas canvas)
    {
        if (canvas == null) return;
        var group = canvas.GetComponent<CanvasGroup>() ?? canvas.gameObject.AddComponent<CanvasGroup>();
        group.alpha = 0;
        group.interactable = group.blocksRaycasts = false;
        foreach (var child in canvas.GetComponentsInChildren<Canvas>(true)) child.enabled = false;
    }

    public static string Limit(string text, int length = 256)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text.Length <= length ? text : text.Substring(0, length);
    }

    public static void Set(TextElement label, string value, int limit = 256)
    {
        value = Limit(value, limit);
        if (label.text != value) label.text = value;
    }

    public static void Show(VisualElement element, bool visible)
    {
        var display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        if (element.style.display.keyword != StyleKeyword.Undefined || element.style.display.value != display)
            element.style.display = display;
    }

    public static T Add<T>(VisualElement parent, T child, string style) where T : VisualElement
    {
        child.AddToClassList(style);
        parent.Add(child);
        return child;
    }

    public static VisualElement Box(VisualElement parent, string style) => Add(parent, new VisualElement(), style);

    public static Label Text(VisualElement parent, string text, string style = "ui-label") =>
        Add(parent, new Label(Limit(text)) { enableRichText = false, pickingMode = PickingMode.Ignore }, style);

    public static event Action Clicked;

    public static Button Press(VisualElement parent, string text, Action action)
    {
        var button = Add(parent, new Button(action) { text = Limit(text), enableRichText = false }, "button");
        button.clicked += Sound;
        return button;
    }

    private static void Sound() => Clicked?.Invoke();

    public static TextField Input(VisualElement parent, int limit, bool multiline = false)
    {
        var field = Add(parent, new TextField { multiline = multiline, maxLength = limit }, "ui-input");
        field.Query<TextElement>().ForEach(t => t.enableRichText = false);
        return field;
    }

    public static ScrollView Scroll(VisualElement parent)
    {
        return Add(parent, new ScrollView(ScrollViewMode.Vertical)
        {
            verticalScrollerVisibility = ScrollerVisibility.Hidden,
            horizontalScrollerVisibility = ScrollerVisibility.Hidden
        }, "ui-scroll");
    }

    public static VisualElement Window(VisualElement parent, string style)
    {
        var window = Box(parent, style);
        window.AddToClassList("ui-frame");
        Brackets(window);
        return window;
    }

    public static void Brackets(VisualElement frame)
    {
        for (int i = 0; i < 4; i++)
        {
            var corner = Box(frame, "ui-corner");
            corner.pickingMode = PickingMode.Ignore;
            corner.AddToClassList((i & 1) == 0 ? "ui-left" : "ui-right");
            corner.AddToClassList(i < 2 ? "ui-top" : "ui-bottom");
        }
    }

    public static void Place(VisualElement popup, VisualElement root, Vector2 local)
    {
        popup.style.left = Mathf.Clamp(local.x, 0, Mathf.Max(0, root.layout.width - popup.layout.width));
        popup.style.top = Mathf.Clamp(local.y, 0, Mathf.Max(0, root.layout.height - popup.layout.height));
    }
}
