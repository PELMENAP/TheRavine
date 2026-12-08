using System;
using UnityEngine;
using UnityEngine.UIElements;

using TheRavine.EntityControl;

public sealed class BodyReasonsPanel : MonoBehaviour
{
    private const int RefreshMs = 250;
    private const int PanelSortingOrder = 100;
    private const string TokensPath = "UI/DesignTokens";
    private const string StyleSheetPath = "UI/BodyReasons";
    private const string BuiltinFont = "LegacyRuntime.ttf";

    [SerializeField] private PanelSettings panelSettings;

    private PanelSettings _fallbackSettings;
    private ThemeStyleSheet _fallbackTheme;
    private UIDocument _document;
    private VisualElement _shell;
    private VisualElement _content;
    private Label _notice;
    private IVisualElementScheduledItem _refresh;

    private StatRow _health;
    private StatRow _energy;
    private StatRow _stress;
    private StatRow _warmth;
    private StatRow _age;
    private StatRow _speed;
    private TextRow _colony;
    private TextRow _request;
    private TextRow _birth;
    private readonly ReasonRow[] _rows = new ReasonRow[CreatureReasons.Capacity];
    private readonly bool[] _seen = new bool[CreatureReasons.Capacity];
    private readonly BodyReading _reading = new();

    private PlayerEntity _player;
    private ActionMapController _input;
    private BodyReadStatus _status = (BodyReadStatus)byte.MaxValue;
    private int _requestCode = -1;
    private int _colonyId = int.MinValue;
    private int _outcomeCode = -1;

    public static event Action Opened;

    public bool IsOpen { get; private set; }

    public static bool TryGetLocalPlayer(out PlayerEntity player)
    {
        player = null;
        var players = ServiceLocator.Players.GetAllPlayers();
        if (players.Count < 1 || players[0] is not PlayerEntity found) return false;

        player = found;
        return true;
    }

    public static void ToggleLocal()
    {
        var existing = FindFirstObjectByType<BodyReasonsPanel>();
        if (existing != null && existing.IsOpen)
        {
            existing.Close();
            return;
        }
        if (!TryGetLocalPlayer(out var player)) return;

        ServiceLocator.Services.TryGet(out ActionMapController input);
        if (input != null && !input.IsGameplayActive) return;
        Obtain().Open(player, input);
    }

    private static BodyReasonsPanel Obtain()
    {
        var found = FindFirstObjectByType<BodyReasonsPanel>();
        if (found != null) return found;
        var created = new GameObject("BodyReasonsPanel");
        created.SetActive(false);
        return created.AddComponent<BodyReasonsPanel>();
    }

    private void Open(PlayerEntity player, ActionMapController input)
    {
        if (IsOpen || player == null) return;
        _player = player;
        _input = input;

        _document = gameObject.AddComponent<UIDocument>();
        if (panelSettings == null) panelSettings = _fallbackSettings = CreateFallbackSettings();
        _document.panelSettings = panelSettings;
        gameObject.SetActive(true);
        BuildTree(_document.rootVisualElement);

        IsOpen = true;
        if (_input != null)
        {
            _input.DisableAll();
            _input.EnableUI();
        }
        Opened?.Invoke();
        Refresh();
        _refresh = _shell.schedule.Execute(Refresh).Every(RefreshMs);
    }

    private void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _refresh?.Pause();
        _input?.SwitchToGameplay();
        gameObject.SetActive(false);
        Destroy(gameObject);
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

        _shell = new VisualElement();
        _shell.AddToClassList("body-backdrop");
        root.Add(_shell);

        var window = new VisualElement();
        window.AddToClassList("body-window");
        _shell.Add(window);

        var header = new VisualElement();
        header.AddToClassList("body-header");
        header.Add(NewLabel("body-title", BodyReasonsView.Title));
        var close = new Button(Close) { text = "Close" };
        close.AddToClassList("body-button");
        header.Add(close);
        window.Add(header);

        _notice = NewLabel("body-notice", string.Empty);
        window.Add(_notice);

        _content = new VisualElement();
        window.Add(_content);

        var vitals = Section("VITALS");
        _health = new StatRow("Health", "body-bar__fill--vitality", true);
        _energy = new StatRow("Energy", "body-bar__fill--energy", true);
        _stress = new StatRow("Stress", string.Empty, true);
        _warmth = new StatRow("Warmth in this cell", "body-value--thermal", false);
        vitals.Add(_health.Root);
        vitals.Add(_energy.Root);
        vitals.Add(_stress.Root);
        vitals.Add(_warmth.Root);
        _age = new StatRow("Age", string.Empty, true);
        _speed = new StatRow("Walking speed factor", string.Empty, false);
        vitals.Add(_age.Root);
        vitals.Add(_speed.Root);
        _colony = new TextRow("Colony");
        vitals.Add(_colony.Root);
        _content.Add(vitals);

        var cold = Section("COLD");
        for (int i = (int)ReasonKind.ColdWellFed; i <= (int)ReasonKind.ReliefShelter; i++) AddRow(cold, (ReasonKind)i);
        _content.Add(cold);

        var hunger = Section("HUNGER");
        AddRow(hunger, ReasonKind.Hunger);
        _content.Add(hunger);

        var court = Section("COURT");
        for (int i = (int)ReasonKind.CourtColony; i <= (int)ReasonKind.CourtResidence; i++) AddRow(court, (ReasonKind)i);
        _request = new TextRow("Last court request");
        _birth = new TextRow("Birth");
        court.Add(_request.Root);
        court.Add(_birth.Root);
        _content.Add(court);
    }

    private void AddRow(VisualElement section, ReasonKind kind)
    {
        var row = new ReasonRow(kind);
        _rows[(int)kind] = row;
        section.Add(row.Root);
    }

    private static VisualElement Section(string title)
    {
        var section = new VisualElement();
        section.AddToClassList("body-section");
        section.Add(NewLabel("body-section__title", title));
        return section;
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
        if (_player == null || _player.IsDisposed)
        {
            Close();
            return;
        }
        BodyReadStatus status = _player.TryRead(_reading);
        if (status != _status)
        {
            _status = status;
            bool ok = status == BodyReadStatus.Ok;
            _notice.text = BodyReasonsView.StatusText(status);
            _notice.style.display = ok ? DisplayStyle.None : DisplayStyle.Flex;
            _content.style.display = ok ? DisplayStyle.Flex : DisplayStyle.None;
        }
        if (status != BodyReadStatus.Ok) return;

        _health.Bind(_reading.Health, ReasonQuantity.Fraction);
        _energy.Bind(_reading.Energy, ReasonQuantity.Fraction);
        _stress.Bind(_reading.Stress, ReasonQuantity.Fraction);
        _warmth.Bind(_reading.Warmth, ReasonQuantity.Warmth);
        _age.Bind(_reading.AgeFraction, ReasonQuantity.Fraction);
        _speed.Bind(_reading.SpeedMul, ReasonQuantity.Factor);
        if (_reading.ColonyId != _colonyId)
        {
            _colonyId = _reading.ColonyId;
            _colony.Set(BodyReasonsView.ColonyText(_colonyId));
        }

        for (int i = 0; i < _seen.Length; i++) _seen[i] = false;
        for (int i = 0; i < _reading.Count; i++)
        {
            ref readonly Reason reason = ref _reading.Rows[i];
            if (!BodyReasonsView.HasRow(reason.Kind)) continue;
            int index = (int)reason.Kind;
            _rows[index].Bind(in reason);
            _seen[index] = true;
        }
        for (int i = 0; i < _rows.Length; i++) _rows[i]?.Show(_seen[i]);

        if (_reading.CourtResult != _requestCode)
        {
            _requestCode = _reading.CourtResult;
            _request.Set(BodyReasonsView.CourtResultText(_reading.CourtResult));
            _outcomeCode = -1;
        }
        if (_reading.CourtOutcome != _outcomeCode)
        {
            _outcomeCode = _reading.CourtOutcome;
            _birth.Set(BodyReasonsView.BirthText(_reading.CourtResult, _reading.CourtOutcome));
        }
    }

    private sealed class ReasonRow
    {
        public readonly VisualElement Root = new();
        private readonly Label _value;
        private readonly Label _limit;
        private readonly Label _state;
        private bool _bound;
        private bool _shown = true;
        private bool _refused;
        private bool _met;
        private int _valueKey;
        private int _limitKey;

        public ReasonRow(ReasonKind kind)
        {
            Root.AddToClassList("body-row");
            Root.Add(NewLabel("body-row__label", BodyReasonsView.Label(kind)));
            _value = NewLabel("body-row__value", string.Empty);
            _limit = NewLabel("body-row__limit", string.Empty);
            _state = NewLabel("body-row__state", string.Empty);
            Root.Add(_value);
            Root.Add(_limit);
            Root.Add(_state);
            Root.Add(NewLabel("body-row__source", BodyReasonsView.Source(kind)));
        }

        public void Bind(in Reason reason)
        {
            ReasonQuantity quantity = BodyReasonsView.QuantityOf(reason.Kind);
            int valueKey = BodyReasonsView.Key(quantity, reason.Value);
            int limitKey = BodyReasonsView.Key(quantity, reason.Threshold);
            if (!_bound || valueKey != _valueKey) _value.text = BodyReasonsView.Value(in reason);
            if (!_bound || limitKey != _limitKey) _limit.text = BodyReasonsView.Limit(in reason);
            if (!_bound || reason.Met != _met)
            {
                _state.text = BodyReasonsView.State(in reason);
                bool refused = BodyReasonsView.Refused(in reason);
                if (refused != _refused || !_bound) Root.EnableInClassList("body-row--refused", refused);
                _refused = refused;
            }
            _bound = true;
            _valueKey = valueKey;
            _limitKey = limitKey;
            _met = reason.Met;
        }

        public void Show(bool shown)
        {
            if (shown == _shown) return;
            _shown = shown;
            Root.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }

    private sealed class StatRow
    {
        public readonly VisualElement Root = new();
        private readonly Label _value;
        private readonly VisualElement _fill;
        private int _key = int.MinValue;

        public StatRow(string label, string tone, bool bar)
        {
            Root.AddToClassList("body-row");
            Root.Add(NewLabel("body-row__label", label));
            _value = NewLabel("body-row__value", string.Empty);
            if (!bar && tone.Length > 0) _value.AddToClassList(tone);
            Root.Add(_value);
            if (!bar) return;

            var track = new VisualElement();
            track.AddToClassList("body-bar");
            _fill = new VisualElement();
            _fill.AddToClassList("body-bar__fill");
            if (tone.Length > 0) _fill.AddToClassList(tone);
            track.Add(_fill);
            Root.Add(track);
        }

        public void Bind(float value, ReasonQuantity quantity)
        {
            int key = BodyReasonsView.Key(quantity, value);
            if (key == _key) return;
            _key = key;
            _value.text = BodyReasonsView.Format(quantity, value);
            if (_fill != null) _fill.style.width = Length.Percent(Mathf.Clamp(key, 0, 100));
        }
    }

    private sealed class TextRow
    {
        public readonly VisualElement Root = new();
        private readonly Label _value;

        public TextRow(string label)
        {
            Root.AddToClassList("body-row");
            Root.Add(NewLabel("body-row__label", label));
            _value = NewLabel("body-row__value", string.Empty);
            _value.style.width = StyleKeyword.Auto;
            Root.Add(_value);
        }

        public void Set(string text) => _value.text = text;
    }
}
