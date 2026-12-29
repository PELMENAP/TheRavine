using System;
using UnityEngine;
using UnityEngine.UIElements;

using TheRavine.EntityControl;

// The body in three answers: is it fed, is it losing energy, can it court. The calculation behind them opens on request.
public sealed class BodyReasonsPanel : WindowPanel
{
    private VisualElement _content;
    private VisualElement _numbers;
    private Button _numbersButton;
    private StatRow _health;
    private StatRow _energy;
    private StatRow _stress;
    private StatRow _age;
    private StatRow _warmth;
    private StatRow _speed;
    private TextRow _colony;
    private AdviceCard _food;
    private AdviceCard _loss;
    private AdviceCard _court;
    private Label _request;
    private readonly ReasonRow[] _rows = new ReasonRow[CreatureReasons.Capacity];
    private readonly bool[] _seen = new bool[CreatureReasons.Capacity];
    private readonly BodyReading _reading = new();

    private BodyReadStatus _status = (BodyReadStatus)byte.MaxValue;
    private int _colonyId = int.MinValue;
    private bool _numbersShown;

    public static event Action Opened;

    protected override HintAction Tab => HintAction.BodyReadings;
    protected override string SheetName => "BodyReasons";
    protected override int RefreshMs => 250;

    public static void ToggleLocal() => Toggle<BodyReasonsPanel>();

    protected override void OnOpened() => Opened?.Invoke();

    protected override void Build(VisualElement body)
    {
        _content = Box("body-content", body);
        _content.RegisterCallback<GeometryChangedEvent>(e =>
            _content.EnableInClassList("body-stacked", e.newRect.width < 820));
        var vitals = Scroll("body-vitals", _content);
        var figure = Box("body-figure", vitals.contentContainer);
        figure.pickingMode = PickingMode.Ignore;
        figure.generateVisualContent += DrawBody;
        _health = new StatRow("body.health", "body-fill--vitality", true);
        _energy = new StatRow("body.energy", "body-fill--energy", true);
        _stress = new StatRow("body.stress", string.Empty, true);
        _age = new StatRow("body.age", string.Empty, true);
        _warmth = new StatRow("body.local_warmth", string.Empty, false);
        _speed = new StatRow("body.walking_speed", string.Empty, false);
        _colony = new TextRow("body.colony");
        vitals.Add(_health.Root);
        vitals.Add(_energy.Root);
        vitals.Add(_stress.Root);
        vitals.Add(_age.Root);
        var facts = Box("body-facts", vitals);
        facts.Add(_warmth.Root);
        facts.Add(_speed.Root);
        facts.Add(_colony.Root);

        var side = Scroll("body-side", _content);
        var answers = Box("body-answers", side.contentContainer);
        var causes = Box("ui-row", answers);
        causes.Add(PressKey("body.nutrition", () => FocusCause(1)));
        causes.Add(PressKey("body.warmth", () => FocusCause(2)));
        causes.Add(PressKey("body.courtship", () => FocusCause(3)));
        _food = new AdviceCard("body.nutrition", answers);
        _loss = new AdviceCard("body.warmth", answers);
        _court = new AdviceCard("body.courtship", answers);
        _request = Sentence(string.Empty, "reading");
        answers.Add(_request);

        _numbersButton = Press("", ToggleNumbers);
        Loc.Watch(_numbersButton, () =>
        {
            _status = (BodyReadStatus)byte.MaxValue;
            _colonyId = int.MinValue;
            UiKit.Set(_numbersButton, Loc.Get(_numbersShown ? "body.hide_calculation" : "body.show_calculation"));
        });
        _numbersButton.AddToClassList("body-numbers-button");
        side.Add(_numbersButton);
        _numbers = Box("body-numbers", side.contentContainer);
        AddRow(_numbers, ReasonKind.Hunger);
        for (int i = (int)ReasonKind.ColdWellFed; i <= (int)ReasonKind.ReliefShelter; i++) AddRow(_numbers, (ReasonKind)i);
        for (int i = (int)ReasonKind.CourtColony; i <= (int)ReasonKind.CourtResidence; i++) AddRow(_numbers, (ReasonKind)i);
        Show(_numbers, false);
    }

    private int _cause;

    private static void DrawBody(MeshGenerationContext context)
    {
        var p = context.painter2D;
        var origin = context.visualElement.contentRect.center;
        p.lineWidth = 3;
        p.strokeColor = SlavicMotifs.Palette.Bone;
        p.BeginPath();
        p.Arc(origin + new UnityEngine.Vector2(0, -36), 8, 0, 360);
        p.Stroke();
        void Line(float x, float y, float toX, float toY)
        {
            p.BeginPath();
            p.MoveTo(origin + new UnityEngine.Vector2(x, y));
            p.LineTo(origin + new UnityEngine.Vector2(toX, toY));
            p.Stroke();
        }
        Line(0, -28, 0, 12);
        for (int i = -1; i <= 1; i += 2)
        {
            Line(0, -22, i * 16, -18);
            Line(i * 16, -18, i * 24, 10);
            Line(0, 12, i * 12, 44);
        }
        p.strokeColor = SlavicMotifs.Palette.Gold;
        Line(-7, -12, 7, -12);
        Line(-5, 2, 5, 2);
    }

    private void FocusCause(int cause)
    {
        _cause = _cause == cause ? 0 : cause;
        if (!_numbersShown) ToggleNumbers();
        else Refresh();
    }

    private void ToggleNumbers()
    {
        _numbersShown = !_numbersShown;
        if (!_numbersShown) _cause = 0;
        _numbersButton.text = _numbersShown ? Loc.Get("body.hide_calculation") : Loc.Get("body.show_calculation");
        Show(_numbers, _numbersShown);
        Refresh();
    }

    private void AddRow(VisualElement section, ReasonKind kind)
    {
        var row = new ReasonRow(kind);
        _rows[(int)kind] = row;
        section.Add(row.Root);
    }

    protected override void Refresh()
    {
        BodyReadStatus status = Player.TryRead(_reading);
        if (status != _status)
        {
            _status = status;
            SetNote(BodyReasonsView.StatusText(status));
            Show(_content, status == BodyReadStatus.Ok);
        }
        if (status != BodyReadStatus.Ok) return;

        _health.Bind(_reading.Health, ReasonQuantity.Fraction);
        _energy.Bind(_reading.Energy, ReasonQuantity.Fraction);
        _stress.Bind(_reading.Stress, ReasonQuantity.Fraction);
        _age.Bind(_reading.AgeFraction, ReasonQuantity.Fraction);
        _warmth.Bind(_reading.Warmth, ReasonQuantity.Warmth);
        _speed.Bind(_reading.SpeedMul, ReasonQuantity.Factor);
        if (_reading.ColonyId != _colonyId)
        {
            _colonyId = _reading.ColonyId;
            _colony.Set(BodyReasonsView.ColonyText(_colonyId));
        }

        _food.Bind(BodyAdvice.Food(_reading));
        _loss.Bind(BodyAdvice.Warmth(_reading));
        _court.Bind(BodyAdvice.Court(_reading, KeyHints.Of(HintAction.Court).Keys));
        Set(_request, BodyAdvice.Request(_reading));
        if (_numbersShown) BindNumbers();
    }

    private void BindNumbers()
    {
        for (int i = 0; i < _seen.Length; i++) _seen[i] = false;
        for (int i = 0; i < _reading.Count; i++)
        {
            ref readonly Reason reason = ref _reading.Rows[i];
            if (!BodyReasonsView.HasRow(reason.Kind)) continue;
            int index = (int)reason.Kind;
            _rows[index].Bind(in reason);
            int group = reason.Kind == ReasonKind.Hunger ? 1 : reason.Kind >= ReasonKind.ColdWellFed && reason.Kind <= ReasonKind.ReliefShelter ? 2 : 3;
            _seen[index] = _cause == 0 || _cause == group;
        }
        for (int i = 0; i < _rows.Length; i++) _rows[i]?.Show(_seen[i]);
    }

    private sealed class AdviceCard
    {
        private readonly VisualElement _root;
        private readonly Label _headline;
        private readonly Label _advice;

        public AdviceCard(string title, VisualElement parent)
        {
            _root = Box("body-answer", parent);
            _root.Add(TextKey(title, "section-title"));
            _headline = Text(string.Empty, "body-answer__headline");
            _advice = Sentence(string.Empty, "reading");
            _root.Add(_headline);
            _root.Add(_advice);
        }

        public void Bind(AdviceLine line)
        {
            Set(_headline, line.Headline);
            Set(_advice, line.Advice);
            _root.EnableInClassList("body-answer--alert", line.Alert);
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
            Root.Add(LocalText(() => BodyReasonsView.Label(kind), "body-row__label"));
            _value = Text(string.Empty, "body-row__value");
            _limit = Text(string.Empty, "body-row__limit");
            _state = Text(string.Empty, "body-row__state");
            Root.Add(_value);
            Root.Add(_limit);
            Root.Add(_state);
            Root.Add(LocalText(() => BodyReasonsView.Source(kind), "body-row__source"));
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
            var line = new VisualElement();
            line.AddToClassList("body-row");
            line.Add(TextKey(label, "body-row__label"));
            _value = Text(string.Empty, "body-row__value");
            line.Add(_value);
            Root.Add(line);
            if (!bar) return;

            Root.AddToClassList("body-stat");
            var track = new VisualElement();
            track.AddToClassList("meter");
            _fill = new VisualElement();
            _fill.AddToClassList("meter__fill");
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
            Root.Add(TextKey(label, "body-row__label"));
            _value = Text(string.Empty, "body-row__value");
            _value.style.width = StyleKeyword.Auto;
            Root.Add(_value);
        }

        public void Set(string text) => _value.text = text;
    }
}
