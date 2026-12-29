using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// What every panel shares: settings without an asset, the tokens sheet and the two fonts of docs/UI_STYLE.md section 6.
public static class UiStyle
{
    private const string SheetFolder = "UI/";
    private const string TokensSheet = "DesignTokens";
    private const string MonoPath = "UI/Fonts/SourceCodePro-Regular";
    private const string ReadingPath = "UI/Fonts/Inter";
    private const string BuiltinFont = "LegacyRuntime.ttf";

    private static readonly HashSet<VisualElement> Roots = new();

    // Input System reports coordinates from the bottom left, UI Toolkit from the top left.
    public static bool IsOverUi(Vector2 position)
    {
        position.y = Screen.height - position.y;
        foreach (var root in Roots)
        {
            var panel = root.panel;
            if (panel == null) continue;
            var hit = panel.Pick(RuntimePanelUtils.ScreenToPanel(panel, position));
            if (hit != null && hit != root && root.Contains(hit)) return true;
        }
        return false;
    }

    private static void RevealFocus(FocusInEvent evt)
    {
        if (evt.target is not Button button) return;
        var scroll = button.GetFirstAncestorOfType<ScrollView>();
        if (scroll != null && scroll.contentContainer.Contains(button)) scroll.ScrollTo(button);
    }

    private static void Attach(AttachToPanelEvent evt) => Roots.Add((VisualElement)evt.currentTarget);
    private static void Detach(DetachFromPanelEvent evt) => Roots.Remove((VisualElement)evt.currentTarget);

    // The caller owns both objects and destroys them with the panel.
    public static PanelSettings CreateSettings(int sortingOrder, out ThemeStyleSheet theme)
    {
        theme = ScriptableObject.CreateInstance<ThemeStyleSheet>();
        var settings = ScriptableObject.CreateInstance<PanelSettings>();
        settings.themeStyleSheet = theme;
        settings.sortingOrder = sortingOrder;
        settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
        settings.referenceResolution = new Vector2Int(1280, 720);
        settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
        settings.match = 0.5f;
        return settings;
    }

    // Stretches the root over the screen; the sheets are added after the tokens, in order.
    public static void Apply(VisualElement root, params string[] sheets)
    {
        root.RegisterCallback<FocusInEvent>(RevealFocus);
        root.RegisterCallback<AttachToPanelEvent>(Attach);
        root.RegisterCallback<DetachFromPanelEvent>(Detach);
        if (root.panel != null) Roots.Add(root);
        AddSheet(root, TokensSheet);
        for (int i = 0; i < sheets.Length; i++) AddSheet(root, sheets[i]);
        SetFont(root, MonoPath);
        root.style.position = Position.Absolute;
        root.style.left = root.style.top = root.style.right = root.style.bottom = 0f;
    }

    // Sentences are set in the reading font; labels and numbers keep the monospaced one of the root.
    public static T Reading<T>(T element) where T : VisualElement
    {
        SetFont(element, ReadingPath);
        return element;
    }

    // Scales an element of a fixed size from its lower edge and moves its neighbours by the difference; `originX` is in percent.
    public static void Resize(VisualElement element, float scale, float width, float height, float originX, float gap = 0f)
    {
        float wider = width * (scale - 1f);
        element.style.transformOrigin = new TransformOrigin(Length.Percent(originX), Length.Percent(100f));
        element.style.scale = new Scale(new Vector3(scale, scale, 1f));
        element.style.marginTop = height * (scale - 1f);
        element.style.marginLeft = gap + wider * originX * 0.01f;
        element.style.marginRight = gap + wider * (1f - originX * 0.01f);
    }

    private static void SetFont(VisualElement element, string path)
    {
        var font = Resources.Load<Font>(path);
        if (font == null) font = Resources.GetBuiltinResource<Font>(BuiltinFont);
        if (font != null) element.style.unityFontDefinition = FontDefinition.FromFont(font);
    }

    private static void AddSheet(VisualElement root, string name)
    {
        var sheet = Resources.Load<StyleSheet>(SheetFolder + name);
        if (sheet != null) root.styleSheets.Add(sheet);
    }
}
