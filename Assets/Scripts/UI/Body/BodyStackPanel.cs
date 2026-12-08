using System;
using LitMotion;
using UnityEngine;
using UnityEngine.UIElements;

using TheRavine.EntityControl;

public sealed class BodyStackPanel : MonoBehaviour
{
    private const int RefreshMs = 250;
    private const int PanelSortingOrder = 10;
    private const float FadeSeconds = 0.12f;
    private const string TokensPath = "UI/DesignTokens";
    private const string StyleSheetPath = "UI/BodyStack";
    private const string BuiltinFont = "LegacyRuntime.ttf";

    public const string HealthCode = "HP";
    public const string EnergyCode = "EN";
    public const string ThermalCode = "TH";

    [SerializeField] private PanelSettings panelSettings;

    private PanelSettings _fallbackSettings;
    private ThemeStyleSheet _fallbackTheme;
    private UIDocument _document;
    private VisualElement _stack;
    private readonly StackRow[] _rows = new StackRow[BodyStackOutput.RowCount];
    private IVisualElementScheduledItem _refresh;

    private readonly BodyReading _reading = new();
    private BodyStackState _state;
    private BodyStackSettings _settings;
    private PlayerEntity _player;
    private int _stackShown = -1;

    public bool IsOpen { get; private set; }

    public static BodyStackPanel Create()
    {
        var created = new GameObject("BodyStackPanel");
        created.SetActive(false);
        return created.AddComponent<BodyStackPanel>();
    }

    public void Open(PlayerEntity player, in BodyStackSettings settings)
    {
        if (IsOpen || player == null) return;
        _player = player;
        _settings = settings;

        _document = gameObject.AddComponent<UIDocument>();
        if (panelSettings == null) panelSettings = _fallbackSettings = CreateFallbackSettings();
        _document.panelSettings = panelSettings;
        gameObject.SetActive(true);
        BuildTree(_document.rootVisualElement);

        IsOpen = true;
        Refresh();
        _refresh = _stack.schedule.Execute(Refresh).Every(RefreshMs);
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _refresh?.Pause();
        for (int i = 0; i < _rows.Length; i++) _rows[i]?.Cancel();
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
        root.pickingMode = PickingMode.Ignore;

        _stack = NewBox("stack");
        _stack.style.display = DisplayStyle.None;
        root.Add(_stack);

        _rows[(int)BodyStackRow.Health] = new StackRow(HealthCode, "stack-fill--vitality", ReasonQuantity.Fraction, OnRowGone);
        _rows[(int)BodyStackRow.Energy] = new StackRow(EnergyCode, "stack-fill--energy", ReasonQuantity.Fraction, OnRowGone);
        _rows[(int)BodyStackRow.Thermal] = new StackRow(ThermalCode, "stack-fill--thermal", ReasonQuantity.Factor, OnRowGone);
        for (int i = 0; i < _rows.Length; i++) _stack.Add(_rows[i].Root);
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

        _player.TryRead(_reading);
        BodyStackOutput output = BodyStackRule.Evaluate(in _reading, ref _state, Time.unscaledTimeAsDouble, in _settings);
        for (int i = 0; i < _rows.Length; i++)
        {
            var row = (BodyStackRow)i;
            _rows[i].Apply(output.Has(row), output.Line(row), output.Number(row));
        }
        ApplyStack();
    }

    private void OnRowGone() => ApplyStack();

    private void ApplyStack()
    {
        int shown = 0;
        for (int i = 0; i < _rows.Length; i++)
        {
            if (!_rows[i].IsPresent) continue;
            shown = 1;
            break;
        }
        if (shown == _stackShown) return;
        _stackShown = shown;
        _stack.style.display = shown == 1 ? DisplayStyle.Flex : DisplayStyle.None;
    }

    private sealed class StackRow
    {
        public readonly VisualElement Root;
        private readonly VisualElement _fill;
        private readonly Label _number;
        private readonly ReasonQuantity _quantity;
        private readonly Action _gone;
        private readonly Action _complete;
        private MotionHandle _handle;
        private bool _wanted;
        private float _opacity;
        private int _lineKey = -1;
        private int _numberKey = int.MinValue;

        public bool IsPresent { get; private set; }

        public StackRow(string code, string tone, ReasonQuantity quantity, Action gone)
        {
            _quantity = quantity;
            _gone = gone;
            _complete = Finish;

            Root = NewBox("stack-row");
            Root.style.display = DisplayStyle.None;
            Root.style.opacity = 0f;
            Root.Add(NewLabel("stack-code", code));

            var track = NewBox("stack-track");
            _fill = NewBox("stack-fill");
            _fill.AddToClassList(tone);
            track.Add(_fill);
            Root.Add(track);

            _number = NewLabel("stack-number", string.Empty);
            Root.Add(_number);
        }

        public void Apply(bool wanted, float line, float number)
        {
            if (wanted)
            {
                int lineKey = (int)Mathf.Round(Mathf.Clamp01(line) * 100f);
                if (lineKey != _lineKey)
                {
                    _lineKey = lineKey;
                    _fill.style.width = Length.Percent(lineKey);
                }
                int numberKey = BodyReasonsView.Key(_quantity, number);
                if (numberKey != _numberKey)
                {
                    _numberKey = numberKey;
                    _number.text = BodyReasonsView.Format(_quantity, number);
                }
            }
            if (wanted == _wanted) return;
            _wanted = wanted;
            Fade(wanted ? 1f : 0f);
        }

        public void Cancel()
        {
            _handle.TryCancel();
            _handle = default;
        }

        private void Fade(float target)
        {
            _handle.TryCancel();
            if (target > 0f)
            {
                IsPresent = true;
                Root.style.display = DisplayStyle.Flex;
            }
            var motion = LMotion.Create(_opacity, target, FadeSeconds)
                .WithEase(Ease.OutCubic)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale);
            _handle = target > 0f
                ? motion.Bind(this, static (v, row) => row.SetOpacity(v))
                : motion.WithOnComplete(_complete).Bind(this, static (v, row) => row.SetOpacity(v));
        }

        private void SetOpacity(float value)
        {
            _opacity = value;
            Root.style.opacity = value;
        }

        private void Finish()
        {
            if (_wanted) return;
            IsPresent = false;
            Root.style.display = DisplayStyle.None;
            _lineKey = -1;
            _numberKey = int.MinValue;
            _gone();
        }
    }
}
