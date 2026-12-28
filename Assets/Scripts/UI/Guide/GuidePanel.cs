using LitMotion;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

using TheRavine.EntityControl;

// One lesson at a time at the top of the screen; nothing is drawn while the moment asks for none.
public sealed class GuidePanel : MonoBehaviour
{
    private const int RefreshMs = 250;
    private const int PanelSortingOrder = 15;
    private const float FadeSeconds = 0.12f;
    private const string InventoryMap = "Inventory";
    private const string TokensPath = "UI/DesignTokens";
    private const string StyleSheetPath = "UI/Guide";
    private const string BuiltinFont = "LegacyRuntime.ttf";

    [SerializeField] private PanelSettings panelSettings;

    private PanelSettings _fallbackSettings;
    private ThemeStyleSheet _fallbackTheme;
    private UIDocument _document;
    private VisualElement _box;
    private Label _reason;
    private Label _act;
    private IVisualElementScheduledItem _refresh;
    private MotionHandle _handle;

    private readonly GuideReader _reader = new();
    private GuideState _state;
    private GuideSettings _settings;
    private PlayerEntity _player;
    private ActionMapController _input;
    private InputAction _move;
    private double _start;
    private double _last;
    private double _moved;
    private long _key = -1;
    private long _announcedKey = -1;
    private bool _wanted;
    private float _opacity;

    public bool IsOpen { get; private set; }

    public static GuidePanel Create()
    {
        var created = new GameObject("GuidePanel");
        created.SetActive(false);
        return created.AddComponent<GuidePanel>();
    }

    public void Open(GuideState state, PlayerEntity player, in GuideSettings settings)
    {
        if (IsOpen || state == null || player == null) return;
        _state = state;
        _player = player;
        _settings = settings;
        if (ServiceLocator.Services.TryGet(out _input))
            _move = _input.GetActionFrom(KeyHints.GameplayMap, KeyHints.Of(HintAction.Move).MapAction);

        _document = gameObject.AddComponent<UIDocument>();
        if (panelSettings == null) panelSettings = _fallbackSettings = CreateFallbackSettings();
        _document.panelSettings = panelSettings;
        gameObject.SetActive(true);
        BuildTree(_document.rootVisualElement);

        IsOpen = true;
        _start = _last = Time.unscaledTimeAsDouble;
        _refresh = _document.rootVisualElement.schedule.Execute(Refresh).Every(RefreshMs);
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _refresh?.Pause();
        _handle.TryCancel();
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        _handle.TryCancel();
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
        var tokens = Resources.Load<StyleSheet>(TokensPath);
        if (tokens != null) root.styleSheets.Add(tokens);
        var sheet = Resources.Load<StyleSheet>(StyleSheetPath);
        if (sheet != null) root.styleSheets.Add(sheet);
        var font = Resources.GetBuiltinResource<Font>(BuiltinFont);
        if (font != null) root.style.unityFontDefinition = FontDefinition.FromFont(font);

        root.style.position = Position.Absolute;
        root.style.left = root.style.top = root.style.right = root.style.bottom = 0f;
        root.pickingMode = PickingMode.Ignore;

        var row = new VisualElement { pickingMode = PickingMode.Ignore };
        row.AddToClassList("guide-row");
        root.Add(row);

        _box = new VisualElement { pickingMode = PickingMode.Ignore };
        _box.AddToClassList("guide");
        _box.style.display = DisplayStyle.None;
        _box.style.opacity = 0f;
        row.Add(_box);

        _reason = NewLabel("guide__reason", string.Empty);
        _act = NewLabel("guide__act", string.Empty);
        _box.Add(_reason);
        _box.Add(_act);
        Loc.Watch(_box, () => _key = -1);
    }

    private static Label NewLabel(string className, string text)
    {
        var label = new Label(text) { enableRichText = false, pickingMode = PickingMode.Ignore };
        label.AddToClassList(className);
        return label;
    }

    private void Refresh()
    {
        double now = Time.unscaledTimeAsDouble;
        double passed = now - _last;
        _last = now;
        if (_player == null || _player.IsDisposed || !_state.Enabled || _state.Finished)
        {
            SetWanted(false);
            return;
        }
        if (_move != null && _move.IsPressed() && !_state.IsLearned(GuideTopic.Move) && (_moved += passed) >= _settings.MoveSeconds)
            _state.Learn(GuideTopic.Move);

        // The bag stays with the guide: eating is taught inside it. Any other window hides the lesson and stops its time.
        bool free = _input == null || _input.IsGameplayActive || _input.IsActive(InventoryMap);
        if (!free || now - _start < _settings.StartSeconds)
        {
            SetWanted(false);
            return;
        }

        GuideFacts facts = _reader.Read(_player, _state, in _settings);
        GuideLesson lesson = _state.Step(in facts, now, in _settings);
        if (lesson != GuideLesson.None) SetText(lesson, in facts);
        else _announcedKey = -1;
        SetWanted(lesson != GuideLesson.None);
    }

    private void SetText(GuideLesson lesson, in GuideFacts facts)
    {
        long key = GuideView.TextKey(lesson, in facts);
        if (key == _key) return;
        _key = key;
        string reason = GuideView.Reason(lesson, in facts);
        if (_reason.text != reason) _reason.text = reason;
        _act.text = GuideView.Act(lesson, in facts);
        if (key != _announcedKey)
        {
            _announcedKey = key;
            UISoundSystem.Instance?.PlayNotification();
        }
    }

    private void SetWanted(bool wanted)
    {
        if (wanted == _wanted) return;
        _wanted = wanted;
        _handle.TryCancel();
        if (wanted) _box.style.display = DisplayStyle.Flex;

        var motion = LMotion.Create(_opacity, wanted ? 1f : 0f, FadeSeconds)
            .WithEase(Ease.OutCubic)
            .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale);
        _handle = wanted
            ? motion.Bind(this, static (v, panel) => panel.SetOpacity(v))
            : motion.WithOnComplete(HideBox).Bind(this, static (v, panel) => panel.SetOpacity(v));
    }

    private void SetOpacity(float value)
    {
        _opacity = value;
        _box.style.opacity = value;
    }

    private void HideBox()
    {
        if (_wanted) return;
        _box.style.display = DisplayStyle.None;
        _key = -1;
    }
}
