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

    protected override string Title => "CHRONICLE";
    // A watch request over the server's budget is dropped; it is sent again until the first answer.
    protected override int RefreshMs => 1000;

    public static void ToggleLocal() => Toggle<ChroniclePanel>();

    protected override void OnOpened()
    {
        _bus = Player.GetEntityComponent<EventBusComponent>().EventBus;
        _bus.Subscribe<ChronicleEvent>(OnChronicle);
        Set(Note, ChronicleView.Unknown);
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
        _stake = Text(string.Empty, "chronicle-stake");
        _advice = Text(string.Empty, "chronicle-row__way");
        list.Add(_stake);
        list.Add(_advice);
        for (int i = 0; i < _rows.Length; i++)
        {
            ref readonly var deed = ref ChronicleView.Of((Deed)i);
            var row = _rows[i] = Box("chronicle-row", list.contentContainer);
            row.AddToClassList(OpenDeedClass);
            row.Add(Text(deed.Name, "chronicle-row__name"));
            row.Add(Text(deed.Way, "chronicle-row__way"));
        }
    }

    private void OnChronicle(AEntity entity, ChronicleEvent e)
    {
        _answered = true;
        Set(Note, ChronicleView.Summary(in e));
        Set(_stake, ChronicleView.Stake(in e));
        Set(_advice, ChronicleView.Advice(in e));
        for (int i = 0; i < _rows.Length; i++) _rows[i].EnableInClassList(OpenDeedClass, !LineChronicle.Has(e.Deeds, (Deed)i));
    }
}
