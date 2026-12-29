using System;
using UnityEngine.UIElements;

using TheRavine.EntityControl;
using TheRavine.Events;
using TheRavine.ViewControl;

// The window of the colony board. It shows what the server sends while it is open.
public sealed class ColonyBoardPanel : WindowPanel
{
    public static event Action Opened;

    private ColonyBoardPacket _packet;
    private ColonyBoardMap _map;
    private VisualElement _tasks;
    private VisualElement _sites;
    private VisualElement _pois;
    private EventBus _bus;

    protected override HintAction Tab => HintAction.Board;
    protected override string SheetName => "Board";
    // A watch request over the server's budget is dropped; it is sent again until the first answer.
    protected override int RefreshMs => 1000;

    public static void ToggleLocal() => Toggle<ColonyBoardPanel>();

    protected override void OnOpened()
    {
        _bus = Player.GetEntityComponent<EventBusComponent>().EventBus;
        _bus.Subscribe<ColonyBoardEvent>(OnBoard);
        Opened?.Invoke();
    }

    protected override void OnClosing()
    {
        _bus?.Unsubscribe<ColonyBoardEvent>(OnBoard);
        if (Player != null && !Player.IsDisposed) Player.RequestBoardWatch(false);
    }

    protected override void Refresh()
    {
        if (_packet == null) Player.RequestBoardWatch(true);
    }

    protected override void Build(VisualElement body)
    {
        body.RegisterCallback<GeometryChangedEvent>(e => body.EnableInClassList("board-stacked", e.newRect.width < 680));
        var middle = Box("board-main", body);
        _map = new ColonyBoardMap();
        middle.Add(_map);
        middle.Add(Text(ColonyBoardView.Legend, "board-legend"));

        var side = Scroll("board-side", body);
        _tasks = Section("colony.tasks", side);
        _sites = Section("colony.buildings", side);
        _pois = Section("colony.known_places", side);
    }

    private static VisualElement Section(string name, ScrollView side)
    {
        bool expanded = name == "colony.tasks";
        var rows = new VisualElement();
        rows.AddToClassList("board-rows");
        var toggle = PressKey(name, () => Show(rows, expanded = !expanded));
        side.Add(toggle);
        side.Add(rows);
        Show(rows, expanded);
        return rows;
    }

    private void OnBoard(AEntity entity, ColonyBoardEvent e)
    {
        ColonyBoardPacket packet = e.Packet;
        if (packet == null) return;
        _packet = packet;
        bool open = packet.State == BoardState.Open;
        var forward = ViewOrientation.Forward;
        var right = ViewOrientation.Right;
        SetNote(open ? ColonyBoardView.Summary(packet) : ColonyBoardView.StateText(packet.State));
        _map.Show(open ? packet : null, forward, right);

        Begin(_tasks, packet.Tasks.Length, Loc.Get("colony.no_tasks_yet"));
        for (int i = 0; i < packet.Tasks.Length; i++) Row(_tasks, i, ColonyBoardView.TaskText(in packet.Tasks[i], packet.Self, forward, right));
        Begin(_sites, packet.Sites.Length, Loc.Get("colony.no_construction_yet"));
        for (int i = 0; i < packet.Sites.Length; i++) Row(_sites, i, ColonyBoardView.SiteText(in packet.Sites[i], packet.Self, forward, right));
        Begin(_pois, packet.Pois.Length, Loc.Get("colony.no_reports_yet"));
        for (int i = 0; i < packet.Pois.Length; i++) Row(_pois, i, ColonyBoardView.PoiText(in packet.Pois[i], packet.Self, forward, right));
    }

    private static void Begin(VisualElement rows, int count, string empty)
    {
        int shown = Math.Max(count, 1);
        while (rows.childCount < shown) rows.Add(Text(string.Empty, "board-row"));
        for (int i = 0; i < rows.childCount; i++) rows[i].style.display = i < shown ? DisplayStyle.Flex : DisplayStyle.None;
        if (count == 0) Row(rows, 0, empty);
    }

    private static void Row(VisualElement rows, int i, string text) => Set((Label)rows[i], text);
}
