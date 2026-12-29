using System;
using UnityEngine.UIElements;

using TheRavine.EntityControl;
using TheRavine.Events;

// The chronicle of the line: what a death would cost now, and the deeds done and still open. It shows what the server sends while it is open.
public sealed class ChroniclePanel : WindowPanel
{
    private const string OpenDeedClass = "chronicle-row--open";

    public static event Action Opened;

    private readonly VisualElement[] _rows = new VisualElement[ChronicleView.Count];
    private Label _stake;
    private Label _advice;
    private EventBus _bus;
    private bool _answered;
    private ChronicleEvent _latest;

    protected override HintAction Tab => HintAction.Chronicle;
    protected override string SheetName => "Board";
    // A watch request over the server's budget is dropped; it is sent again until the first answer.
    protected override int RefreshMs => 1000;

    public static void ToggleLocal() => Toggle<ChroniclePanel>();

    protected override void OnOpened()
    {
        _bus = Player.GetEntityComponent<EventBusComponent>().EventBus;
        _bus.Subscribe<ChronicleEvent>(OnChronicle);
        SetNote(ChronicleView.Unknown);
        Opened?.Invoke();
    }

    protected override void OnClosing()
    {
        _bus?.Unsubscribe<ChronicleEvent>(OnChronicle);
        if (Player != null && !Player.IsDisposed) Player.RequestChronicleWatch(false);
    }

    protected override void Refresh()
    {
        if (!_answered) Player.RequestChronicleWatch(true);
    }

    protected override void Build(VisualElement body)
    {
        var list = Scroll("chronicle-list", body);
        list.Add(TextKey("chronicle.lineage", "section-title"));
        _stake = Sentence(string.Empty, "chronicle-stake");
        _advice = Sentence(string.Empty, "reading");
        list.Add(_stake);
        list.Add(_advice);
        var deedsTitle = TextKey("chronicle.deeds", "section-title");
        deedsTitle.AddToClassList("chronicle-title");
        list.Add(deedsTitle);
        var deeds = Box("chronicle-deeds", list.contentContainer);
        for (int i = 0; i < _rows.Length; i++)
        {
            var deed = (Deed)i;
            var row = _rows[i] = Box("chronicle-row", deeds);
            row.AddToClassList(OpenDeedClass);
            UiKit.Emblem(row, "chronicle-row__icon", static context =>
                SlavicMotifs.DrawRune(context, context.visualElement.contentRect,
                    SlavicMotifs.RuneKind.WorldTree, SlavicMotifs.Palette.Gold));
            var description = Box("chronicle-row__description", row);
            description.Add(LocalText(() => ChronicleView.Of(deed).Name, "chronicle-row__name"));
            description.Add(UiStyle.Reading(LocalText(() => ChronicleView.Of(deed).Way, "chronicle-row__way")));
        }
        Loc.Watch(body, () =>
        {
            if (_answered) ShowChronicle(_latest);
            else SetNote(ChronicleView.Unknown);
        });
    }

    private void OnChronicle(AEntity entity, ChronicleEvent e)
    {
        _answered = true;
        _latest = e;
        ShowChronicle(e);
    }

    private void ShowChronicle(ChronicleEvent e)
    {
        SetNote(ChronicleView.Summary(in e));
        Set(_stake, ChronicleView.Stake(in e));
        Set(_advice, ChronicleView.Advice(in e));
        for (int i = 0; i < _rows.Length; i++) _rows[i].EnableInClassList(OpenDeedClass, !LineChronicle.Has(e.Deeds, (Deed)i));
    }
}
