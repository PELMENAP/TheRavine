using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

// The event log: every line of the journal with its age, the urgent ones in the signal colour.
public sealed class EventLogPanel : WindowPanel
{
    private const string UrgentClass = "log-row--urgent";

    public static event Action Opened;

    private readonly List<VisualElement> _rows = new();
    private readonly List<Label> _ages = new();
    private readonly List<Label> _texts = new();
    private ScrollView _list;
    private int _revision = -1;

    protected override HintAction Tab => HintAction.EventLog;
    protected override string SheetName => "Board";
    protected override int RefreshMs => 1000;

    public static void ToggleLocal() => Toggle<EventLogPanel>();

    protected override void OnOpened() => Opened?.Invoke();

    private string _filter = "";

    protected override void Build(VisualElement body)
    {
        body.style.flexDirection = FlexDirection.Column;
        var tools = Box("ui-row", body);
        tools.Add(TextKey("ui.find", "section-title"));
        UiKit.Input(tools, 128).RegisterValueChangedCallback(e =>
        {
            _filter = e.newValue.Trim();
            _revision = -1;
            Refresh();
        });
        _list = Scroll("log-list", body);
    }

    protected override void Refresh()
    {
        double now = SimulationClock.TimeD;
        int count = EventJournal.Count;
        while (_rows.Count < count) AddRow();
        for (int i = 0; i < count; i++) Set(_ages[i], EventJournal.Age(now - EventJournal.At(i).Time));
        if (_revision == EventJournal.Revision) return;

        _revision = EventJournal.Revision;
        SetNote(count == 0 ? Loc.Get("events.no_events_yet") : Loc.Get("events.newest_first"));
        for (int i = 0; i < _rows.Count; i++)
        {
            _rows[i].style.display = i < count ? DisplayStyle.Flex : DisplayStyle.None;
            if (i >= count) continue;
            ref readonly var entry = ref EventJournal.At(i);
            Set(_texts[i], EventJournal.Line(in entry));
            Show(_rows[i], _texts[i].text.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0);
            _texts[i].EnableInClassList(UrgentClass, entry.Urgent);
        }
    }

    private void AddRow()
    {
        var row = Box("log-row", _list.contentContainer);
        var age = Text(string.Empty, "log-row__age");
        var text = Sentence(string.Empty, "log-row__text");
        row.Add(age);
        row.Add(text);
        _rows.Add(row);
        _ages.Add(age);
        _texts.Add(text);
    }
}
