using System;
using UnityEngine;
using UnityEngine.UIElements;

public static class UiKit
{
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

    public static ScrollView Scroll(VisualElement parent, string style = "ui-scroll", ScrollViewMode mode = ScrollViewMode.Vertical)
    {
        var view = new ScrollView(mode)
        {
            verticalScrollerVisibility = ScrollerVisibility.Hidden,
            horizontalScrollerVisibility = ScrollerVisibility.Hidden
        };
        // Our runtime theme is empty. The viewport must clip and the content must retain its natural height.
        view.AddToClassList("ui-clip");
        view.contentViewport.AddToClassList("ui-viewport");
        if (view.contentViewport.parent != view) view.contentViewport.parent.AddToClassList("ui-scroll-body");
        view.contentContainer.AddToClassList("ui-scroll-content");
        return Add(parent, view, style);
    }

    public static VisualElement Window(VisualElement parent, string style)
    {
        var window = Box(parent, style);
        window.AddToClassList("ui-frame");
        Brackets(window);
        Ornament(window);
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

    // Adds repeating Slavic cross-stitch border friezes and stepped crimson corner seals to a window frame.
    public static void Ornament(VisualElement frame)
    {
        Band(frame, "ui-band-top", true);
        Band(frame, "ui-band-bottom", true);
        for (int i = 0; i < 4; i++)
        {
            var seal = Box(frame, "ui-corner-seal");
            seal.pickingMode = PickingMode.Ignore;
            seal.AddToClassList((i & 1) == 0 ? "ui-left" : "ui-right");
            seal.AddToClassList(i < 2 ? "ui-top" : "ui-bottom");
        }
    }

    public static VisualElement Band(VisualElement parent, string style, bool horizontal, int scale = 1)
    {
        var tex = horizontal ? SlavicMotifs.HorizontalBand : SlavicMotifs.VerticalBand;
        var band = Box(parent, style);
        band.pickingMode = PickingMode.Ignore;
        band.style.backgroundImage = new StyleBackground(tex);
        band.style.backgroundRepeat = horizontal
            ? new BackgroundRepeat(Repeat.Repeat, Repeat.NoRepeat)
            : new BackgroundRepeat(Repeat.NoRepeat, Repeat.Repeat);
        band.style.backgroundSize = new BackgroundSize(
            new Length(tex.width * scale, LengthUnit.Pixel),
            new Length(tex.height * scale, LengthUnit.Pixel));
        return band;
    }

    public static VisualElement Emblem(VisualElement parent, string style, Action<MeshGenerationContext> draw)
    {
        var element = Box(parent, style);
        element.pickingMode = PickingMode.Ignore;
        element.generateVisualContent += draw;
        return element;
    }

    public static void Place(VisualElement popup, VisualElement root, Vector2 local)
    {
        popup.style.left = Mathf.Clamp(local.x, 0, Mathf.Max(0, root.layout.width - popup.layout.width));
        popup.style.top = Mathf.Clamp(local.y, 0, Mathf.Max(0, root.layout.height - popup.layout.height));
    }
}
