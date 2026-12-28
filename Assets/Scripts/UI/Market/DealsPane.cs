using System;
using UnityEngine.UIElements;

// The deals tab of the market panel: open deals and own ones, the terms of the chosen one and its confirmation.
public sealed class DealsPane
{
    private const string SelectedClass = "button--selected";

    private readonly Func<DealRequest, bool> _send;
    private readonly DealVerb[] _actions = new DealVerb[DealPanelView.MaxActions];
    private readonly Button[] _confirm = new Button[DealPanelView.MaxActions];
    private readonly ScrollView _list;
    private readonly Label _terms;
    private readonly Label _status;
    private readonly VisualElement _choiceRow;
    private readonly Label _choiceName;
    private readonly Label _choiceValue;

    private DealPacket _packet;
    private DealRow _selected;
    private bool _hasSelected;
    private long _choice, _min, _max;

    public VisualElement Root { get; }

    public DealsPane(Func<DealRequest, bool> send)
    {
        _send = send;
        Root = Box("market__columns", null);
        // The fallback theme has no scroller to draw.
        _list = new ScrollView(ScrollViewMode.Vertical)
        {
            verticalScrollerVisibility = ScrollerVisibility.Hidden,
            horizontalScrollerVisibility = ScrollerVisibility.Hidden,
        };
        _list.AddToClassList("market-deals__list");
        Root.Add(_list);

        var side = Box("market-deals__side", Root);
        _terms = UiStyle.Reading(Text(string.Empty, "market-deals__terms"));
        side.Add(_terms);
        _choiceRow = Box("market-form__row", side);
        _choiceName = Text(string.Empty, "market-form__name");
        _choiceRow.Add(_choiceName);
        _choiceRow.Add(Step("-", -1));
        _choiceValue = Text(string.Empty, "market-form__value");
        _choiceRow.Add(_choiceValue);
        _choiceRow.Add(Step("+", 1));
        for (int i = 0; i < _confirm.Length; i++)
        {
            int action = i;
            _confirm[i] = new Button(() => Confirm(action)) { enableRichText = false };
            _confirm[i].AddToClassList("button");
            _confirm[i].AddToClassList("market-deals__confirm");
            side.Add(_confirm[i]);
        }
        _status = Text(string.Empty, "market__note");
        side.Add(_status);
        ShowTerms();
    }

    public bool HasPacket => _packet != null;

    public void Clear()
    {
        _packet = null;
        _hasSelected = false;
        _status.text = string.Empty;
        _list.Clear();
        ShowTerms();
    }

    public void Show(DealPacket packet)
    {
        _packet = packet;
        bool kept = false;
        _list.Clear();
        for (int own = 0; own < 2; own++)
        {
            _list.Add(Text(own == 0 ? Loc.Get("market.open_deals") : Loc.Get("market.your_deals"), "section-title"));
            int shown = 0;
            for (int i = 0; i < packet.Count; i++)
            {
                DealRow row = packet.Rows[i];
                if (DealPanelView.IsOwn(in row) != (own == 1)) continue;
                var button = new Button(() => Select(row)) { text = DealPanelView.Title(in row), enableRichText = false };
                button.AddToClassList("button");
                button.AddToClassList("market-deals__row");
                if (_hasSelected && DealPanelView.Same(in row, in _selected))
                {
                    _selected = row;
                    kept = true;
                    button.AddToClassList(SelectedClass);
                }
                _list.Add(button);
                shown++;
            }
            if (shown == 0) _list.Add(Text(DealPanelView.Empty(own == 1), "market__note"));
        }
        _hasSelected = kept;
        ShowTerms();
    }

    // Returns the text of a refusal, or null when the deal went through.
    public string Answer(DealResult result)
    {
        string text = DealPanelView.Answer(result);
        _status.text = text;
        return result == DealResult.Ok ? null : text;
    }

    private void Select(DealRow row)
    {
        _selected = row;
        _hasSelected = true;
        if (DealPanelView.TryChoice(in row, out _, out _min, out _max, out long start)) _choice = start;
        _status.text = string.Empty;
        if (_packet != null) Show(_packet);
    }

    private void ShowTerms()
    {
        int actions = 0;
        bool choice = false;
        if (_hasSelected)
        {
            _terms.text = DealPanelView.Title(in _selected) + "\n\n" + DealPanelView.Terms(in _selected);
            actions = DealPanelView.Actions(in _selected, _actions);
            choice = DealPanelView.TryChoice(in _selected, out string name, out _min, out _max, out _);
            if (choice)
            {
                _choice = Math.Clamp(_choice, _min, Math.Max(_min, _max));
                _choiceName.text = name;
                _choiceValue.text = _choice.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        else _terms.text = Loc.Get("market.select_a_deal_to_see_its");

        _choiceRow.style.display = choice ? DisplayStyle.Flex : DisplayStyle.None;
        for (int i = 0; i < _confirm.Length; i++)
        {
            _confirm[i].style.display = i < actions ? DisplayStyle.Flex : DisplayStyle.None;
            if (i < actions) _confirm[i].text = DealPanelView.ActionName(_actions[i]);
        }
    }

    private void Confirm(int action)
    {
        if (!_hasSelected || action >= DealPanelView.Actions(in _selected, _actions)) return;
        if (!_send(DealPanelView.Request(_actions[action], in _selected, _choice))) _status.text = DealPanelView.Answer(DealResult.NotReady);
    }

    // A held Shift takes the coarse step.
    private Button Step(string text, int direction)
    {
        var button = new Button { text = text, enableRichText = false };
        button.AddToClassList("button");
        button.AddToClassList("market-form__step");
        button.clickable.clickedWithEventInfo += e =>
        {
            _choice = MarketView.Step(_choice, direction, e is IPointerEvent pointer && pointer.shiftKey, _min, Math.Max(_min, _max));
            _choiceValue.text = _choice.ToString(System.Globalization.CultureInfo.InvariantCulture);
        };
        return button;
    }

    private static Label Text(string text, string style)
    {
        var label = new Label(text) { enableRichText = false };
        label.AddToClassList(style);
        return label;
    }

    private static VisualElement Box(string style, VisualElement parent)
    {
        var box = new VisualElement();
        box.AddToClassList(style);
        parent?.Add(box);
        return box;
    }
}
