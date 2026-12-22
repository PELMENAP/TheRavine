using UnityEngine;
using UnityEngine.UIElements;

using TheRavine.Base;
using TheRavine.EntityControl;

// A window over the world in the style of the exchange: it takes the input while it is open and is destroyed when it closes.
public abstract class WindowPanel : MonoBehaviour
{
    private const int PanelSortingOrder = 100;
    private const string TokensPath = "UI/DesignTokens";
    private const string StyleSheetPath = "UI/Market";
    private const string BoardSheetPath = "UI/Board";
    private const string BuiltinFont = "LegacyRuntime.ttf";

    [SerializeField] private PanelSettings panelSettings;

    private PanelSettings _fallbackSettings;
    private ThemeStyleSheet _fallbackTheme;
    private ActionMapController _input;

    protected PlayerEntity Player { get; private set; }
    protected Label Note { get; private set; }
    public bool IsOpen { get; private set; }

    protected abstract string Title { get; }
    protected abstract int RefreshMs { get; }
    protected abstract void Build(VisualElement body);
    protected abstract void Refresh();
    protected virtual void OnOpened() { }
    protected virtual void OnClosing() { }

    // Opens the window for the local player, or closes the open one.
    protected static void Toggle<T>() where T : WindowPanel
    {
        var existing = FindAnyObjectByType<T>();
        if (existing != null && existing.IsOpen)
        {
            existing.Close();
            return;
        }
        if (!TryGetLocal(out PlayerEntity player)) return;
        ServiceLocator.Services.TryGet(out ActionMapController input);
        if (input != null && !input.IsGameplayActive) return;

        var created = new GameObject(typeof(T).Name);
        created.SetActive(false);
        created.AddComponent<T>().Open(player, input);
    }

    protected static bool TryGetLocal(out PlayerEntity player)
    {
        player = null;
        if (!WorldAuthority.TryGetLocalClientId(out ulong id) || !ServiceLocator.Players.TryGetPlayerById(id, out AEntity entity) ||
            entity is not PlayerEntity local || local.IsDisposed) return false;
        player = local;
        return true;
    }

    private void Open(PlayerEntity player, ActionMapController input)
    {
        Player = player;
        _input = input;
        var document = gameObject.AddComponent<UIDocument>();
        if (panelSettings == null) panelSettings = _fallbackSettings = CreateFallbackSettings();
        document.panelSettings = panelSettings;
        gameObject.SetActive(true);
        BuildTree(document.rootVisualElement);

        IsOpen = true;
        if (_input != null)
        {
            _input.DisableAll();
            _input.EnableUI();
        }
        OnOpened();
        Tick();
        document.rootVisualElement.schedule.Execute(Tick).Every(RefreshMs).StartingIn(RefreshMs);
    }

    private void Tick()
    {
        if (!IsOpen) return;
        if (Player == null || Player.IsDisposed) Close();
        else Refresh();
    }

    public void Close()
    {
        if (!IsOpen) return;
        Release();
        _input?.SwitchToGameplay();
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    private void Release()
    {
        if (!IsOpen) return;
        IsOpen = false;
        OnClosing();
    }

    private void OnDestroy()
    {
        Release();
        if (_fallbackSettings != null) Destroy(_fallbackSettings);
        if (_fallbackTheme != null) Destroy(_fallbackTheme);
    }

    private PanelSettings CreateFallbackSettings()
    {
        _fallbackTheme = ScriptableObject.CreateInstance<ThemeStyleSheet>();
        var settings = ScriptableObject.CreateInstance<PanelSettings>();
        settings.themeStyleSheet = _fallbackTheme;
        settings.sortingOrder = PanelSortingOrder;
        settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
        settings.referenceResolution = new Vector2Int(1280, 720);
        settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
        settings.match = 0.5f;
        return settings;
    }

    private void BuildTree(VisualElement root)
    {
        AddSheet(root, TokensPath);
        AddSheet(root, StyleSheetPath);
        AddSheet(root, BoardSheetPath);
        var font = Resources.GetBuiltinResource<Font>(BuiltinFont);
        if (font != null) root.style.unityFontDefinition = FontDefinition.FromFont(font);
        root.style.position = Position.Absolute;
        root.style.left = root.style.top = root.style.right = root.style.bottom = 0f;

        var window = Box("market__window", Box("market", root));
        var header = Box("market__header", window);
        header.Add(Text(Title, "market__title"));
        Note = Text(string.Empty, "market__balance");
        header.Add(Note);
        var close = new Button(Close) { text = "Close", enableRichText = false };
        close.AddToClassList("market-button");
        header.Add(close);
        Build(Box("market__body", window));
    }

    private static void AddSheet(VisualElement root, string path)
    {
        var sheet = Resources.Load<StyleSheet>(path);
        if (sheet != null) root.styleSheets.Add(sheet);
    }

    protected static Label Text(string text, string style)
    {
        var label = new Label(text) { enableRichText = false };
        label.AddToClassList(style);
        return label;
    }

    protected static VisualElement Box(string style, VisualElement parent)
    {
        var box = new VisualElement();
        box.AddToClassList(style);
        parent.Add(box);
        return box;
    }

    // Scrolled by the wheel; the fallback theme has no scroller to draw.
    protected static ScrollView Scroll(string style, VisualElement parent)
    {
        var view = new ScrollView(ScrollViewMode.Vertical)
        {
            verticalScrollerVisibility = ScrollerVisibility.Hidden,
            horizontalScrollerVisibility = ScrollerVisibility.Hidden,
        };
        view.AddToClassList(style);
        parent.Add(view);
        return view;
    }

    protected static void Set(Label label, string text)
    {
        if (label.text != text) label.text = text;
    }
}
