using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

using TheRavine.EntityControl;

public sealed class ControlHintsPanel : MonoBehaviour
{
    private const int RefreshMs = 250;
    private const int PanelSortingOrder = 20;
    private const string TokensPath = "UI/DesignTokens";
    private const string StyleSheetPath = "UI/ControlHints";
    private const string BuiltinFont = "LegacyRuntime.ttf";

    [SerializeField] private PanelSettings panelSettings;
    [SerializeField, Min(0f)] private float firstWindowSeconds = 60f;
    [SerializeField, Range(0f, 1f)] private float dimOpacity = 0.6f;
    [SerializeField, Range(0f, 1f)] private float hurtBelow = 0.35f;

    private PanelSettings _fallbackSettings;
    private ThemeStyleSheet _fallbackTheme;
    private UIDocument _document;
    private VisualElement _strip;
    private VisualElement _cueRow;
    private VisualElement _list;
    private Label _cueText;
    private readonly VisualElement[] _rows = new VisualElement[KeyHints.Count];
    private readonly Label[] _keys = new Label[KeyHints.Count];
    private IVisualElementScheduledItem _refresh;

    private readonly BodyReading _reading = new();
    private ControlHintsState _state;
    private PlayerEntity _player;
    private ActionMapController _input;
    private double _start;
    private int _mask = -1;
    private int _dim = -1;
    private int _stripShown = -1;
    private AmbientCues _cues = (AmbientCues)byte.MaxValue;

    public bool IsOpen { get; private set; }

    public static ControlHintsPanel Create()
    {
        var created = new GameObject("ControlHintsPanel");
        created.SetActive(false);
        return created.AddComponent<ControlHintsPanel>();
    }

    public void Open(ControlHintsState state, PlayerEntity player, string[] keyTexts)
    {
        if (IsOpen || state == null || player == null) return;
        _state = state;
        _player = player;
        ServiceLocator.Services.TryGet(out _input);

        _document = gameObject.AddComponent<UIDocument>();
        if (panelSettings == null) panelSettings = _fallbackSettings = CreateFallbackSettings();
        _document.panelSettings = panelSettings;
        gameObject.SetActive(true);
        BuildTree(_document.rootVisualElement);
        SetKeyTexts(keyTexts);

        IsOpen = true;
        _start = Time.unscaledTimeAsDouble;
        Refresh();
        _refresh = _strip.schedule.Execute(Refresh).Every(RefreshMs);
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _refresh?.Pause();
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    public void Apply()
    {
        if (!IsOpen) return;
        ApplyHints(Time.unscaledTimeAsDouble - _start);
        ApplyStrip();
    }

    public void SetKeyTexts(string[] keyTexts)
    {
        for (int i = 0; i < _keys.Length; i++)
        {
            string resolved = keyTexts != null && i < keyTexts.Length ? keyTexts[i] : null;
            string text = ControlHintsView.KeyText(in KeyHints.All[i], resolved);
            if (_keys[i].text != text) _keys[i].text = text;
        }
    }

    private void OnDestroy()
    {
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

        _strip = NewBox("hints-strip");
        root.Add(_strip);

        _cueRow = NewBox("hints-cue");
        _cueText = NewLabel("hints-cue__text", string.Empty);
        _cueRow.Add(_cueText);
        _cueRow.Add(NewLabel("hints-cue__suffix", AmbientCue.Suffix(KeyHints.Of(HintAction.BodyReadings).Keys)));
        _strip.Add(_cueRow);

        _list = NewBox("hints-list");
        for (int i = 0; i < KeyHints.Count; i++)
        {
            _rows[i] = NewBox("hints-row");
            _keys[i] = NewLabel("hints-key", string.Empty);
            _rows[i].Add(_keys[i]);
            _rows[i].Add(NewLabel("hints-label", ControlHintsView.LabelText(in KeyHints.All[i])));
            _list.Add(_rows[i]);
        }
        _strip.Add(_list);
    }

    private static VisualElement NewBox(string className)
    {
        var box = new VisualElement();
        box.AddToClassList(className);
        box.pickingMode = PickingMode.Ignore;
        return box;
    }

    private static Label NewLabel(string className, string text)
    {
        var label = new Label(text);
        label.AddToClassList(className);
        label.enableRichText = false;
        label.pickingMode = PickingMode.Ignore;
        return label;
    }

    private void Refresh()
    {
        if (_player == null || _player.IsDisposed) return;

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.rightCtrlKey.isPressed && (_input == null || _input.IsGameplayActive))
            _state.Mark(HintAction.Sprint);

        ApplyHints(Time.unscaledTimeAsDouble - _start);

        _player.TryRead(_reading);
        AmbientCues cues = AmbientCue.Select(in _reading, hurtBelow);
        if (cues != _cues)
        {
            _cues = cues;
            _cueText.text = AmbientCue.Text(cues);
            _cueRow.style.display = cues != AmbientCues.None ? DisplayStyle.Flex : DisplayStyle.None;
        }
        ApplyStrip();
    }

    private void ApplyHints(double elapsed)
    {
        int mask = _state.VisibleMask(elapsed, firstWindowSeconds);
        if (mask != _mask)
        {
            _mask = mask;
            for (int i = 0; i < _rows.Length; i++)
                _rows[i].style.display = (mask & (1 << i)) != 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _list.style.display = mask != 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        int dim = ControlHintsView.InFirstWindow(elapsed, firstWindowSeconds) ? 0 : 1;
        if (dim != _dim)
        {
            _dim = dim;
            _list.EnableInClassList("hints-list--dim", dim == 1);
            _list.style.opacity = dim == 1 ? dimOpacity : 1f;
        }
    }

    private void ApplyStrip()
    {
        int shown = _mask != 0 || _cues != AmbientCues.None ? 1 : 0;
        if (shown == _stripShown) return;
        _stripShown = shown;
        _strip.style.display = shown == 1 ? DisplayStyle.Flex : DisplayStyle.None;
    }
}
