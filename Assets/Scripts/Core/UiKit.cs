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

    public static Label TextKey(VisualElement parent, string key, string style = "ui-label")
    {
        var label = Text(parent, "", style);
        Loc.Bind(label, key);
        return label;
    }

    public static Button PressKey(VisualElement parent, string key, Action action)
    {
        var button = Press(parent, "", action);
        Loc.Bind(button, key);
        return button;
    }

    public static event Action Clicked;

    public static Button Press(VisualElement parent, string text, Action action)
    {
        var button = Add(parent, new Button(action) { text = Limit(text), enableRichText = false }, "button");
        button.focusable = true;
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
        if (mode != ScrollViewMode.Horizontal) AddScrollIndicator(view);
        return Add(parent, view, style);
    }

    private static void AddScrollIndicator(ScrollView view)
    {
        var viewport = view.contentViewport;
        var content = view.contentContainer;
        // A sibling of the moving content, unaffected by scrolling or view.Clear().
        var thumb = Box(viewport, "ui-scroll-indicator");
        thumb.pickingMode = PickingMode.Ignore;
        Show(thumb, false);
        float travel = 0f, overflow = 0f;

        void Move(float offset)
        {
            if (overflow > 0f)
                thumb.style.translate = new Translate(0f, travel * Mathf.Clamp01(offset / overflow));
        }

        void Resize(GeometryChangedEvent evt)
        {
            float height = viewport.layout.height;
            float total = content.layout.height;
            bool visible = height > 0f && total > height;
            Show(thumb, visible);
            overflow = visible ? total - height : 0f;
            if (!visible) return;
            float size = Mathf.Min(height, Mathf.Max(12f, height * height / total));
            thumb.style.height = size;
            travel = height - size;
            Move(view.verticalScroller.value);
        }

        viewport.RegisterCallback<GeometryChangedEvent>(Resize);
        content.RegisterCallback<GeometryChangedEvent>(Resize);
        view.verticalScroller.valueChanged += Move;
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

    // A single year above the window. Pop-up actions use only the frame corners.
    public static void Ornament(VisualElement frame)
    {
        if (frame.ClassListContains("inventory-popup")) return;
        var year = Emblem(frame, "ui-year", SlavicMotifs.DrawYear);
        int season = SlavicMotifs.CurrentSeason;
        var watch = year.schedule.Execute(() =>
        {
            int next = SlavicMotifs.CurrentSeason;
            if (next == season) return;
            season = next;
            year.MarkDirtyRepaint();
        }).Every(1000);
        watch.Pause();
        year.RegisterCallback<GeometryChangedEvent>(evt =>
        {
            if (evt.newRect.width > 0f && SlavicMotifs.CurrentSeason >= 0) watch.Resume();
            else watch.Pause();
        });
    }

    public static void MarkAction(Button button)
    {
        button.AddToClassList("button--primary");
        Box(button, "button-seed").pickingMode = PickingMode.Ignore;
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
