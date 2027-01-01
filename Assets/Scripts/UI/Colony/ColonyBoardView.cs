using Unity.Mathematics;

// Texts of the colony board and the scale of its map. Nothing here reads more than the packet.
public static class ColonyBoardView
{
    public const float MinExtent = 24f;
    public static string Legend => Loc.Get("colony.diamond_task_square_building_circle_food");

    public static string StateText(BoardState state) => state switch
    {
        BoardState.Open => string.Empty,
        BoardState.Dead => Loc.Get("colony.body_dead"),
        BoardState.NoColony => Loc.Get("body.not_in_a_colony"),
        BoardState.Away => Loc.Get("colony.approach_your_colony_board"),
        _ => Loc.Get("colony.board_unavailable"),
    };

    public static string Summary(ColonyBoardPacket p)
        => string.Concat(Loc.Get("colony.colony"), ColonyPhenotype.Code(p.ColonyId), "   ", Loc.Format("colony.residents", p.Members), p.Juveniles > 0 ? Loc.Format("colony.young", p.Juveniles) : string.Empty,
            Loc.Format("colony.stores_of_target_hunger_alarm", Whole(p.Storage), Percent(p.StorageShare), Percent(p.Hunger), Percent(p.Alarm)));

    public static string TaskText(in BoardTask task, float2 self, float2 forward, float2 right)
        => string.Concat(ColonyNeedsView.TaskName(task.Kind), "  ", Where(task.Position, self, forward, right),
            Loc.Format("colony.remaining_s", Percent(task.Budget), Whole(task.SecondsLeft)), task.Funded ? Loc.Get("colony.paid") : string.Empty);

    public static string SiteText(in BoardSite site, float2 self, float2 forward, float2 right)
        => string.Concat(Loc.Get("colony.construction"), Where(site.Position, self, forward, right),
            site.Missing > 0 ? Loc.Format("colony.cells_left", site.Missing) : Loc.Get("colony.complete"));

    public static string PoiText(in BoardPoi poi, float2 self, float2 forward, float2 right)
        => string.Concat(IsDanger(in poi) ? Loc.Get("colony.danger_2") : Loc.Get("colony.food"), Where(poi.Position, self, forward, right),
            Loc.Format("colony.energy", Whole(poi.Energy)), poi.Danger > 0f ? Loc.Format("colony.danger", Percent(poi.Danger)) : string.Empty);

    public static bool IsDanger(in BoardPoi poi) => poi.Danger > 0f && !(poi.Energy > 0f);

    // Half the side of the ground the map shows: everything on the board and the reader fit.
    public static float Extent(ColonyBoardPacket p)
    {
        float extent = math.max(MinExtent, p.Radius * 1.25f);
        extent = math.max(extent, Away(p.Self, p.Nest));
        foreach (BoardTask task in p.Tasks) extent = math.max(extent, Away(task.Position, p.Nest));
        foreach (BoardSite site in p.Sites) extent = math.max(extent, Away(site.Position, p.Nest));
        foreach (BoardPoi poi in p.Pois) extent = math.max(extent, Away(poi.Position, p.Nest));
        return extent;
    }

    // From -1 to 1 on both axes, the nest in the middle, up is where the camera looks.
    public static float2 Project(float2 position, float2 nest, float2 forward, float2 right, float extent)
    {
        float2 d = position - nest;
        return new float2(math.dot(d, right), -math.dot(d, forward)) / math.max(extent, 1e-3f);
    }

    private static float Away(float2 a, float2 b) => math.distance(a, b);

    private static string Where(float2 at, float2 self, float2 forward, float2 right)
        => string.Concat(Whole(math.distance(at, self)).ToString(System.Globalization.CultureInfo.InvariantCulture), Loc.Get("colony.m"), ColonyNeedsView.Glyph(ColonyNeedsView.Sector(at - self, forward, right)));

    private static int Whole(float value) => (int)math.round(math.clamp(value, 0f, 999999f));

    private static int Percent(float value) => (int)math.round(math.saturate(value) * 100f);
}
