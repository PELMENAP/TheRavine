using System;
using UnityEngine;
using UnityEngine.UIElements;

using TheRavine.Base;
using TheRavine.EntityControl;

public sealed class BodyStackPanel : MonoBehaviour
{
    private const int RefreshMs = 250;
    private const int StaminaRefreshMs = 100;
    private const int PanelSortingOrder = 10;
    private const float FadeSeconds = 0.12f;

    public static string HealthName => Loc.Get("body.health");
    public static string EnergyName => Loc.Get("body.energy");
    public static string ThermalName => Loc.Get("body.cold");
    public static string StaminaName => Loc.Get("hints.run");

    [SerializeField] private PanelSettings panelSettings;

    private PanelSettings _fallbackSettings;
    private ThemeStyleSheet _fallbackTheme;
    private UIDocument _document;
    private VisualElement _stack;
    private readonly StackRow[] _rows = new StackRow[BodyStackOutput.RowCount];
    private StackRow _staminaRow;
    private IVisualElementScheduledItem _refresh;
    private IVisualElementScheduledItem _staminaRefresh;

    private readonly BodyReading _reading = new();
    private BodyStackState _state;
    private BodyScalarState _staminaState;
    private BodyStackSettings _settings;
    private PlayerEntity _player;
    private int _stackShown = -1;
    private int _revision = -1;
    private int _staminaRevision = -1;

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
        if (panelSettings == null) panelSettings = _fallbackSettings = UiStyle.CreateSettings(PanelSortingOrder, out _fallbackTheme);
        _document.panelSettings = panelSettings;
        gameObject.SetActive(true);
        BuildTree(_document.rootVisualElement);

        IsOpen = true;
        Refresh();
        RefreshStamina();
        _refresh = _stack.schedule.Execute(Refresh).Every(RefreshMs);
        _staminaRefresh = _stack.schedule.Execute(RefreshStamina).Every(StaminaRefreshMs);
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _refresh?.Pause();
        _staminaRefresh?.Pause();
        for (int i = 0; i < _rows.Length; i++) _rows[i]?.Cancel();
        _staminaRow?.Cancel();
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (_fallbackSettings != null) Destroy(_fallbackSettings);
        if (_fallbackTheme != null) Destroy(_fallbackTheme);
    }

    private void BuildTree(VisualElement root)
    {
        UiFocus.GameplayOnly(root);
        UiStyle.Apply(root, "BodyStack");
        root.pickingMode = PickingMode.Ignore;

        _stack = NewBox("stack");
        _stack.style.display = DisplayStyle.None;
        root.Add(_stack);

        _rows[(int)BodyStackRow.Health] = new StackRow("body.health", "stack-fill--vitality", ReasonQuantity.Fraction, OnRowGone);
        _rows[(int)BodyStackRow.Energy] = new StackRow("body.energy", "stack-fill--energy", ReasonQuantity.Fraction, OnRowGone);
        _rows[(int)BodyStackRow.Thermal] = new StackRow("body.cold", "stack-fill--thermal", ReasonQuantity.Factor, OnRowGone);
        for (int i = 0; i < _rows.Length; i++) _stack.Add(_rows[i].Root);
        _staminaRow = new StackRow("hints.run", "stack-fill--stamina", ReasonQuantity.Fraction, OnRowGone);
        _stack.Add(_staminaRow.Root);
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
        UiElementState state = UiElements.State;
        bool changed = _revision != state.Revision;
        _revision = state.Revision;
        for (int i = 0; i < _rows.Length; i++)
        {
            var row = (BodyStackRow)i;
            UiElement element = ElementOf(row);
            if (changed) _rows[i].SetLook(state.Look(element));
            _rows[i].Apply(output.Has(row) && state.IsOn(element), output.Line(row), output.Number(row));
        }
        ApplyStack();
    }

    private void RefreshStamina()
    {
        if (_player == null || _player.IsDisposed || _staminaRow == null) return;

        UiElementState state = UiElements.State;
        if (_staminaRevision != state.Revision)
        {
            _staminaRevision = state.Revision;
            _staminaRow.SetLook(state.Look(UiElement.SprintStamina));
        }
        bool shown = false;
        float value = 0f;
        if (_reading.Status == BodyReadStatus.Ok)
            shown = BodyStackRule.EvaluateScalar(_player.StaminaRatio, _settings.StaminaBelow, ref _staminaState, Time.unscaledTimeAsDouble, in _settings, out value);
        else
            _staminaState = default;

        _staminaRow.Apply(shown && state.IsOn(UiElement.SprintStamina), value, value);
        ApplyStack();
    }

    private static UiElement ElementOf(BodyStackRow row) => row switch
    {
        BodyStackRow.Health => UiElement.HealthLine,
        BodyStackRow.Energy => UiElement.EnergyLine,
        _ => UiElement.ColdLine,
    };

    private void OnRowGone() => ApplyStack();

    private void ApplyStack()
    {
        int shown = _staminaRow != null && _staminaRow.IsPresent ? 1 : 0;
        for (int i = 0; i < _rows.Length && shown == 0; i++)
        {
            if (!_rows[i].IsPresent) continue;
            shown = 1;
        }
        if (shown == _stackShown) return;
        _stackShown = shown;
        _stack.style.display = shown == 1 ? DisplayStyle.Flex : DisplayStyle.None;
    }

    private sealed class StackRow
    {
        // As in BodyStack.uss, before the size chosen by the player.
        private const float Width = 200f, Height = 20f;

        public readonly VisualElement Root;
        private readonly VisualElement _fill;
        private readonly Label _number;
        private readonly ReasonQuantity _quantity;
        private readonly Action _gone;
        private readonly Action _complete;
        private TweenHandle _handle;
        private bool _wanted;
        private float _opacity;
        private float _strength = 1f;
        private int _lineKey = -1;
        private int _numberKey = int.MinValue;

        public bool IsPresent { get; private set; }

        public StackRow(string name, string tone, ReasonQuantity quantity, Action gone)
        {
            _quantity = quantity;
            _gone = gone;
            _complete = Finish;

            Root = NewBox("stack-row");
            Root.style.display = DisplayStyle.None;
            Root.style.opacity = 0f;
            var caption = NewLabel("stack-name", "");
            Loc.Bind(caption, name);
            Root.Add(caption);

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

        public void SetLook(UiLook look)
        {
            _strength = look.Opacity;
            UiStyle.Resize(Root, look.Scale, Width, Height, 100f);
            SetOpacity(_opacity);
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
            var motion = RavineTween.Create(_opacity, target, FadeSeconds)
                .WithEase(TweenEase.OutCubic)
                .IgnoreTimeScale();
            _handle = target > 0f
                ? motion.Bind(this, static (v, row) => row.SetOpacity(v))
                : motion.WithOnComplete(_complete).Bind(this, static (v, row) => row.SetOpacity(v));
        }

        private void SetOpacity(float value)
        {
            _opacity = value;
            Root.style.opacity = value * _strength;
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
