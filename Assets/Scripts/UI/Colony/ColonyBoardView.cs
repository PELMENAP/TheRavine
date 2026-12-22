using Unity.Mathematics;

// Texts of the colony board and the scale of its map. Nothing here reads more than the packet.
public static class ColonyBoardView
{
    public const float MinExtent = 24f;
    public const string Legend = "Diamond: task   Square: site   Circle: food place   Cross: danger   Arrow: you";

    public static string StateText(BoardState state) => state switch
    {
        BoardState.Open => string.Empty,
        BoardState.Dead => "The body is dead",
        BoardState.NoColony => "The body has no colony",
        BoardState.Away => "Stand at the board of your colony",
        _ => "The board is not ready",
    };

    public static string Summary(ColonyBoardPacket p)
        => string.Concat("Colony ", ColonyPhenotype.Code(p.ColonyId), "   ", Count(p.Members, "member"), p.Juveniles > 0 ? $" ({p.Juveniles} young)" : string.Empty,
            $"   storage {Whole(p.Storage)} ({Percent(p.StorageShare)}% of the norm)   hunger {Percent(p.Hunger)}%   alarm {Percent(p.Alarm)}%");

    public static string TaskText(in BoardTask task, float2 self, float2 forward, float2 right)
        => string.Concat(ColonyNeedsView.KindCode(task.Kind), "  ", Where(task.Position, self, forward, right),
            $"  {Percent(task.Budget)}% left, {Whole(task.SecondsLeft)}s", task.Funded ? "  paid" : string.Empty);

    public static string SiteText(in BoardSite site, float2 self, float2 forward, float2 right)
        => string.Concat("SITE  ", Where(site.Position, self, forward, right),
            site.Missing > 0 ? $"  {site.Missing} missing" : "  complete", $", {Percent(site.Enclosure)}% closed");

    public static string PoiText(in BoardPoi poi, float2 self, float2 forward, float2 right)
        => string.Concat(IsDanger(in poi) ? "DANGER  " : "FOOD  ", Where(poi.Position, self, forward, right),
            $"  energy {Whole(poi.Energy)}", poi.Danger > 0f ? $", danger {Percent(poi.Danger)}%" : string.Empty);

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
        => string.Concat(Whole(math.distance(at, self)).ToString(), "m ", ColonyNeedsView.Glyph(ColonyNeedsView.Sector(at - self, forward, right)));

    private static string Count(int n, string one) => n == 1 ? "1 " + one : n + " " + one + "s";

    private static int Whole(float value) => (int)math.round(math.clamp(value, 0f, 999999f));

    private static int Percent(float value) => (int)math.round(math.saturate(value) * 100f);
}
