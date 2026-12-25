using Unity.Mathematics;

// Texts of the guide: the reason first, then the act with its key. A key comes from KeyHints, never from here.
public static class GuideView
{
    public const int MaxText = 96;
    public const int MaxName = 24;

    private static readonly string[] Directions =
    {
        "ahead", "ahead on the right", "on the right", "behind on the right", "behind", "behind on the left", "on the left", "ahead on the left",
    };

    public static string Direction(int sector) => Directions[(sector % 8 + 8) % 8];

    public static string Reason(GuideLesson lesson, in GuideFacts f) => lesson switch
    {
        GuideLesson.Move => "This body is yours to move",
        GuideLesson.PickUp => "Things on the ground can be taken",
        GuideLesson.Eat or GuideLesson.FindFood => "The body is hungry",
        GuideLesson.FindNest => "Creatures live in colonies, and you can join one",
        GuideLesson.JoinNest => "The colony is getting used to you",
        GuideLesson.GetFood => "Your colony is short of food",
        GuideLesson.GetFuel or GuideLesson.SelectItem or GuideLesson.CarryHome or GuideLesson.Deposit =>
            lesson == GuideLesson.GetFuel || f.TaskKind == TaskKind.BringFuel ? "Your nest needs fuel to stay warm" : "Your colony is short of food",
        GuideLesson.Build or GuideLesson.BuildNoMaterial => "Your colony is building a shelter",
        GuideLesson.Rest => "The body is hurt",
        GuideLesson.Board => "The board shows what your colony needs",
        GuideLesson.Court => "After death you go on as your descendant",
        GuideLesson.Skills => "The body gets better at what it does",
        GuideLesson.Chronicle => "Deeds of your line outlive the body",
        GuideLesson.Strike => "Something is striking you",
        GuideLesson.Guard => "A blow can be met",
        GuideLesson.Terminal => "This terminal trades far from every colony",
        GuideLesson.SlotMachine => "A slot machine of rock, branches and resin",
        _ => string.Empty,
    };

    public static string Act(GuideLesson lesson, in GuideFacts f) => Cap(lesson switch
    {
        GuideLesson.Move => string.Concat(Key(HintAction.Move), " to walk, drag with the left button to look around"),
        GuideLesson.PickUp => string.Concat(Key(HintAction.PickUp), " takes what lies near you"),
        GuideLesson.Eat => string.Concat(Key(HintAction.Inventory), " opens the bag, right click on ", Name(f.FoodName, "food"), ", then Use"),
        GuideLesson.FindFood => string.Concat("Food is ", Where(f.FoodDistance, f.FoodSector), ", ", Key(HintAction.Eat), " eats it on the spot"),
        GuideLesson.FindNest => string.Concat("A nest is ", Where(f.NestDistance, f.NestSector), ". Go there and stay"),
        GuideLesson.JoinNest => string.Concat("Stay in the nest for ", Whole(f.JoinSecondsLeft).ToString(), " s more"),
        GuideLesson.GetFood => string.Concat("Find ", Name(f.TaskItemName, "food"), ", ", Key(HintAction.PickUp), " takes it"),
        GuideLesson.GetFuel => f.FuelSeen
            ? string.Concat("Fuel is ", Where(f.FuelDistance, f.FuelSector), ", ", Key(HintAction.PickUp), " takes it")
            : string.Concat("Look for ", Name(f.FuelSourceName, "dry wood"), " on the ground among trees, ", Key(HintAction.PickUp), " takes it"),
        GuideLesson.SelectItem => string.Concat("Put ", Name(f.TaskItemName, "it"), " in the bottom row and choose it with 1-9"),
        GuideLesson.CarryHome => string.Concat("Carry it to the nest, ", Where(f.NestDistance, f.NestSector)),
        GuideLesson.Deposit => string.Concat(Key(HintAction.Deposit), " gives what you hold to the nest"),
        GuideLesson.Build => string.Concat("Go to the marked cell, ", Where(f.SiteDistance, f.SiteSector), ". ", Key(HintAction.Build), " lays a block"),
        GuideLesson.BuildNoMaterial => string.Concat("Bring ", Name(f.MaterialName, "blocks"), ", then ", Key(HintAction.Build), " at the marked cell"),
        GuideLesson.Rest => string.Concat(Key(HintAction.Rest), " to rest and heal, best in your own nest"),
        GuideLesson.Board => string.Concat("Stand at the board in the middle of the nest and press ", Key(HintAction.Board)),
        GuideLesson.Court => string.Concat(Key(HintAction.Court), " near others of your colony to have a child"),
        GuideLesson.Skills => string.Concat(Key(HintAction.Skills), " shows its skills"),
        GuideLesson.Chronicle => string.Concat(Key(HintAction.Chronicle), " shows them and what a death would cost now"),
        GuideLesson.Strike => f.Touch
            ? "Tap at it to strike, twice to dash. Hold and let go at the peak for a stronger blow"
            : string.Concat(Key(HintAction.Strike), " strikes, ", Key(HintAction.Lunge), " dashes. Hold and let go at the peak: a stronger blow"),
        GuideLesson.Guard => f.Touch
            ? "Block takes half of a blow, Dodge avoids it or makes it worse"
            : string.Concat(Key(HintAction.Guard), " blocks half, ", Key(HintAction.Dodge), " avoids it or makes it worse"),
        GuideLesson.Terminal => string.Concat("Stay beside it, ", Key(HintAction.Market), " opens the exchange"),
        GuideLesson.SlotMachine => string.Concat(Key(HintAction.Slot), " plays against the colony here or the vault. It returns less than it takes"),
        _ => string.Empty,
    });

    // Two moments with one key read alike, so the text is built again only when the key changes.
    public static long TextKey(GuideLesson lesson, in GuideFacts f)
    {
        int sector = lesson switch
        {
            GuideLesson.FindFood => f.FoodSector,
            GuideLesson.FindNest or GuideLesson.CarryHome => f.NestSector,
            GuideLesson.Build => f.SiteSector,
            GuideLesson.GetFuel => f.FuelSector,
            _ => 0,
        };
        return ((long)lesson << 32) | ((long)(byte)f.TaskKind << 24) | ((long)(sector & 7) << 20) | (long)(uint)Whole(GuideRule.Remaining(lesson, in f))
            | (lesson == GuideLesson.GetFuel && f.FuelSeen ? 1L << 23 : 0L);
    }

    private static string Where(float distance, int sector) => string.Concat(Whole(distance).ToString(), " m ", Direction(sector));

    private static string Key(HintAction action) => KeyHints.Of(action).Keys;

    private static string Name(string name, string fallback)
        => string.IsNullOrWhiteSpace(name) ? fallback : name.Length <= MaxName ? name : name.Substring(0, MaxName);

    private static string Cap(string text) => text.Length <= MaxText ? text : text.Substring(0, MaxText);

    private static int Whole(float value) => math.isfinite(value) ? (int)math.round(math.clamp(value, 0f, 99999f)) : 0;
}
