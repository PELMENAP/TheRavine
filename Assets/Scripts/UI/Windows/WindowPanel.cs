using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

using TheRavine.Base;
using TheRavine.EntityControl;

// A window over the world: one shell and one row of tabs for all of them. It takes the input while it is open and is destroyed when it closes.
public abstract class WindowPanel : MonoBehaviour
{
    private const int PanelSortingOrder = 100;
    private const string StyleSheetName = "Window";
    protected const string SelectedClass = "button--selected";

    private static WindowPanel _current;

    [SerializeField] private PanelSettings panelSettings;

    private PanelSettings _fallbackSettings;
    private ThemeStyleSheet _fallbackTheme;
    private ActionMapController _input;
    private InputAction _escape;
    private Label _note;
    private readonly VisualElement[] _tabs = new VisualElement[WindowTab.All.Length];
    private int _tabsRevision = -1;

    protected PlayerEntity Player { get; private set; }
    public bool IsOpen { get; private set; }

    public static bool AnyOpen => _current != null && _current.IsOpen;

    protected abstract HintAction Tab { get; }
    protected abstract string SheetName { get; }
    protected abstract int RefreshMs { get; }
    protected abstract void Build(VisualElement body);
    protected abstract void Refresh();
    protected virtual void OnOpened() { }
    protected virtual void OnClosing() { }
    protected virtual bool AllowExit() => true;
    private VisualElement _root;

    private bool EditingText()
    {
        var focused = _root?.panel?.focusController?.focusedElement as VisualElement;
        return focused is TextField || focused?.GetFirstAncestorOfType<TextField>() != null;
    }

    // Opens the window for the local player in place of any other, or closes it when it is the open one.
    // A forced window opens whatever map holds the input, as the terminal needs.
    protected static void Toggle<T>(bool forced = false) where T : WindowPanel
    {
        WindowPanel open = AnyOpen ? _current : null;
        if (SceneLoader.IsLoading || open == null && !UiFocus.CanOpenWindow(forced)) return;
        if (open != null && (!UiFocus.Owns(open) || open.EditingText() || open.DismissChild() || !open.AllowExit())) return;
        if (open is T)
        {
            open.Close();
            return;
        }
        if (!TryGetLocal(out PlayerEntity player)) return;
        ServiceLocator.Services.TryGet(out ActionMapController input);
        if (open == null && !forced && input != null && !input.IsGameplayActive) return;

        var created = new GameObject(typeof(T).Name);
        created.SetActive(false);
        T window = created.AddComponent<T>();
        if (!WindowTab.IsOnFor(window.Tab))
        {
            Destroy(created);
            return;
        }
        if (open != null) open.Close(true);
        window.Open(player, input);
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
        _current = this;
        if (player.ControlMode == PlayerControlMode.Active) player.SetControlMode(PlayerControlMode.Dialogue);
        var document = gameObject.AddComponent<UIDocument>();
        if (panelSettings == null) panelSettings = _fallbackSettings = UiStyle.CreateSettings(PanelSortingOrder, out _fallbackTheme);
        document.panelSettings = panelSettings;
        gameObject.SetActive(true);
        _root = document.rootVisualElement;
        BuildTree(_root);

        IsOpen = true;
        UiFocus.Set(this, true);
        UiFocus.DismissRequested += ForceClose;
        if (_input != null)
        {
            _input.DisableAll();
            _input.EnableUI();
        }
        // On release: the gameplay map comes back with the key already up, so the same press never opens the pause menu.
        _escape = new InputAction("CloseWindow", InputActionType.Button, "<Keyboard>/escape", "press(behavior=1)");
        _escape.performed += OnEscape;
        _escape.Enable();
        OnOpened();
        Tick();
        // The first refresh may find nothing to show.
        if (!IsOpen) return;
        UISoundSystem.Instance?.PlayOpen();
        document.rootVisualElement.schedule.Execute(Tick).Every(RefreshMs).StartingIn(RefreshMs);
    }

    private void Tick()
    {
        if (!IsOpen) return;
        if (Player == null || Player.IsDisposed || !WindowTab.IsOnFor(Tab))
        {
            ForceClose();
            return;
        }
        ShowTabs();
        Refresh();
    }

    protected virtual bool DismissChild() => false;

    private void OnEscape(InputAction.CallbackContext context)
    {
        if (UiFocus.ClaimEscape(this, Time.frameCount)) Close();
    }

    public void Close() { if (IsOpen && !DismissChild() && AllowExit()) Close(false); }

    private void ForceClose() => Close(false);

    private void Close(bool silent)
    {
        if (!IsOpen) return;
        Release();
        if (!silent) UISoundSystem.Instance?.PlayClose();
        if (!silent && UiFocus.Free) _input?.SwitchToGameplay();
        if (!silent && UiFocus.Free && Player != null && !Player.IsDisposed && Player.ControlMode == PlayerControlMode.Dialogue)
            Player.SetControlMode(PlayerControlMode.Active);
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    private void Release()
    {
        if (!IsOpen) return;
        IsOpen = false;
        UiFocus.DismissRequested -= ForceClose;
        UiFocus.Set(this, false);
        if (_current == this) _current = null;
        _escape.performed -= OnEscape;
        _escape.Disable();
        OnClosing();
    }

    private void OnDestroy()
    {
        Release();
        _escape?.Dispose();
        if (_fallbackSettings != null) Destroy(_fallbackSettings);
        if (_fallbackTheme != null) Destroy(_fallbackTheme);
    }

    private void BuildTree(VisualElement root)
    {
        UiStyle.Apply(root, StyleSheetName, SheetName);

        var window = Box("window", Box("window-backdrop", root));
        UiKit.Brackets(window);
        UiKit.Ornament(window);
        var header = Box("window__header", window);
        var previous = new Button { text = "‹" };
        previous.AddToClassList("button");
        header.Add(previous);
        var strip = UiKit.Scroll(header, "window-strip", ScrollViewMode.Horizontal);
        strip.contentContainer.style.flexDirection = FlexDirection.Row;
        strip.contentContainer.style.alignItems = Align.Stretch;
        previous.clicked += () => strip.scrollOffset -= Vector2.right * strip.contentViewport.layout.width * 0.75f;
        var next = Press("›", () => strip.scrollOffset += Vector2.right * strip.contentViewport.layout.width * 0.75f);
        header.Add(next);
        VisualElement active = null;
        void Arrows()
        {
            bool overflow = strip.contentContainer.layout.width > strip.contentViewport.layout.width + 1;
            Show(previous, overflow);
            Show(next, overflow);
            if (overflow && active?.panel != null) strip.ScrollTo(active);
        }
        strip.contentContainer.RegisterCallback<GeometryChangedEvent>(_ => Arrows());
        strip.contentViewport.RegisterCallback<GeometryChangedEvent>(_ => Arrows());
        strip.style.flexGrow = 1;
        strip.style.flexBasis = 0;
        strip.style.minWidth = 0;
        for (int i = 0; i < _tabs.Length; i++)
        {
            ref readonly WindowTab tab = ref WindowTab.All[i];
            if (tab.Action == Tab || tab.Exists == null || tab.Exists()) _tabs[i] = AddTab(strip.contentContainer, in tab);
            if (tab.Action == Tab) active = _tabs[i];
        }
        active?.RegisterCallback<GeometryChangedEvent>(_ => Arrows());
        root.schedule.Execute(() =>
        {
            if (!IsOpen) return;
            foreach (var tab in _tabs)
                if (tab != null && tab.ClassListContains("window__tab--own")) { tab.Focus(); strip.ScrollTo(tab); return; }
            root.Q<Button>("hud-first")?.Focus();
        });
        var close = Press("", Close);
        Loc.Bind(close, "window.close");
        header.Add(close);

        _note = Text(string.Empty, "window__note");
        window.Add(_note);
        Show(_note, false);
        Build(Box("window__body", window));
    }

    // One line under the tabs; without a text it takes no room.
    protected void SetNote(string text)
    {
        Set(_note, text);
        Show(_note, text.Length > 0);
    }

    private void ShowTabs()
    {
        int revision = UiElements.State.Revision;
        if (_tabsRevision == revision) return;
        _tabsRevision = revision;
        for (int i = 0; i < _tabs.Length; i++)
            if (_tabs[i] != null) Show(_tabs[i], WindowTab.All[i].IsOn);
    }

    private Button AddTab(VisualElement header, in WindowTab tab)
    {
        bool own = tab.Action == Tab;
        var toggle = tab.Toggle;
        var button = new Button(() =>
        {
            if (own) return;
            UISoundSystem.Instance?.PlayClick();
            toggle();
        }) { enableRichText = false };
        button.AddToClassList("window__tab");
        button.EnableInClassList("window__tab--own", own);
        if (own)
        {
            var seed = UiKit.Box(button, "window__tab-mark");
            seed.pickingMode = PickingMode.Ignore;
        }
        var action = tab.Action;
        var name = Text(tab.Name, "window__tab-name");
        Loc.Watch(name, () =>
        {
            foreach (var item in WindowTab.All)
                if (item.Action == action) Set(name, item.Name);
        });
        var key = Text(KeyHints.Of(tab.Action).Keys, "window__tab-key");
        name.pickingMode = key.pickingMode = PickingMode.Ignore;
        button.Add(name);
        button.Add(key);
        header.Add(button);
        return button;
    }

    protected static Button PressKey(string key, System.Action action)
    {
        var button = Press("", action);
        Loc.Bind(button, key);
        return button;
    }

    protected static Label TextKey(string key, string style)
    {
        var label = Text("", style);
        Loc.Bind(label, key);
        return label;
    }

    protected static Label LocalText(System.Func<string> read, string style)
    {
        var label = Text("", style);
        Loc.Watch(label, () => UiKit.Set(label, read()));
        return label;
    }

    protected static Button Press(string text, System.Action action)
    {
        var button = new Button(action) { text = text, enableRichText = false };
        button.AddToClassList("button");
        return button;
    }

    protected static Label Text(string text, string style)
    {
        var label = new Label(text) { enableRichText = false };
        label.AddToClassList(style);
        return label;
    }

    // A sentence, in the reading font.
    protected static Label Sentence(string text, string style) => UiStyle.Reading(Text(text, style));

    protected static VisualElement Box(string style, VisualElement parent)
    {
        var box = new VisualElement();
        box.AddToClassList(style);
        parent.Add(box);
        return box;
    }

    protected static ScrollView Scroll(string style, VisualElement parent) => UiKit.Scroll(parent, style);

    protected static void Set(Label label, string text)
    {
        if (label.text != text) label.text = text;
    }

    protected static void Show(VisualElement element, bool shown) => element.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
}
