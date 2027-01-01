using Unity.Mathematics;

// Texts of the guide: the reason first, then the act with its key. A key comes from KeyHints, never from here.
public static class GuideView
{
    public const int MaxText = 96;
    public const int MaxName = 24;

    private static string[] Directions => DirectionsCache.Value;
    private static readonly Loc.Cache<string[]> DirectionsCache = new(() => new string[] {
        Loc.Get("guide.ahead"), Loc.Get("guide.ahead_right"), Loc.Get("guide.right"), Loc.Get("guide.behind_right"), Loc.Get("guide.behind"), Loc.Get("guide.behind_left"), Loc.Get("guide.left"), Loc.Get("guide.ahead_left"),
    });

    public static string Direction(int sector) => Directions[(sector % 8 + 8) % 8];

    public static string Reason(GuideLesson lesson, in GuideFacts f) => lesson switch
    {
        GuideLesson.Move => Loc.Get("guide.you_control_this_body"),
        GuideLesson.PickUp => Loc.Get("guide.items_on_the_ground_can_be"),
        GuideLesson.Eat or GuideLesson.FindFood => Loc.Get("guide.you_are_hungry"),
        GuideLesson.FindNest => Loc.Get("guide.you_can_join_a_colony_of"),
        GuideLesson.JoinNest => Loc.Get("guide.the_colony_is_getting_used_to"),
        GuideLesson.GetFood => Loc.Get("guide.colony_food_is_low"),
        GuideLesson.GetFuel or GuideLesson.SelectItem or GuideLesson.CarryHome or GuideLesson.Deposit =>
            lesson == GuideLesson.GetFuel || f.TaskKind == TaskKind.BringFuel ? Loc.Get("guide.the_nest_needs_fuel_for_warmth") : Loc.Get("guide.colony_food_is_low"),
        GuideLesson.Build or GuideLesson.BuildNoMaterial => Loc.Get("guide.the_colony_is_building_shelter"),
        GuideLesson.Rest => Loc.Get("guide.you_are_wounded"),
        GuideLesson.Board => Loc.Get("guide.the_board_shows_colony_needs"),
        GuideLesson.Court => Loc.Get("guide.after_death_you_live_on_in"),
        GuideLesson.Skills => Loc.Get("guide.actions_train_the_body_s_skills"),
        GuideLesson.Chronicle => Loc.Get("guide.the_chronicle_records_your_lineage_s"),
        GuideLesson.Strike => Loc.Get("guide.you_are_under_attack"),
        GuideLesson.Guard => Loc.Get("guide.you_can_defend_against_a_strike"),
        GuideLesson.Terminal => Loc.Get("guide.trade_here_away_from_colonies"),
        GuideLesson.SlotMachine => Loc.Get("guide.a_slot_machine_made_of_stone"),
        _ => string.Empty,
    };

    public static string Act(GuideLesson lesson, in GuideFacts f) => Cap(lesson switch
    {
        GuideLesson.Move => string.Concat(Key(HintAction.Move), Loc.Get("guide.walk_hold_the_left_mouse_button")),
        GuideLesson.PickUp => string.Concat(Key(HintAction.PickUp), Loc.Get("guide.pick_up_a_nearby_item")),
        GuideLesson.Eat => string.Concat(Key(HintAction.Inventory), Loc.Get("guide.bag_right_click"), Name(f.FoodName, Loc.Get("guide.food_2")), Loc.Get("guide.then_use")),
        GuideLesson.FindFood => string.Concat(Loc.Get("guide.food_at"), Where(f.FoodDistance, f.FoodSector), ", ", Key(HintAction.Eat), Loc.Get("guide.eat_here")),
        GuideLesson.FindNest => string.Concat(Loc.Get("guide.nest_at"), Where(f.NestDistance, f.NestSector), Loc.Get("guide.approach_and_stay_there")),
        GuideLesson.JoinNest => string.Concat(Loc.Get("guide.stay_at_the_nest_for_another"), Whole(f.JoinSecondsLeft).ToString(System.Globalization.CultureInfo.InvariantCulture), Loc.Get("body.s")),
        GuideLesson.GetFood => string.Concat(Loc.Get("guide.find"), Name(f.TaskItemName, Loc.Get("guide.food")), ", ", Key(HintAction.PickUp), Loc.Get("guide.pick_up")),
        GuideLesson.GetFuel => f.FuelSeen
            ? string.Concat(Loc.Get("guide.fuel_at"), Where(f.FuelDistance, f.FuelSector), ", ", Key(HintAction.PickUp), Loc.Get("guide.pick_up"))
            : string.Concat(Loc.Get("guide.look_for"), Name(f.FuelSourceName, Loc.Get("guide.brushwood")), Loc.Get("guide.under_trees"), Key(HintAction.PickUp), Loc.Get("guide.pick_up")),
        GuideLesson.SelectItem => string.Concat(Loc.Get("guide.put"), Name(f.TaskItemName, Loc.Get("guide.item")), Loc.Get("guide.in_the_bottom_row_and_select")),
        GuideLesson.CarryHome => string.Concat(Loc.Get("guide.bring_it_to_the_nest"), Where(f.NestDistance, f.NestSector)),
        GuideLesson.Deposit => string.Concat(Key(HintAction.Deposit), Loc.Get("guide.give_held_item_to_nest")),
        GuideLesson.Build => string.Concat(Loc.Get("guide.go_to_the_marker"), Where(f.SiteDistance, f.SiteSector), ". ", Key(HintAction.Build), Loc.Get("guide.place_block")),
        GuideLesson.BuildNoMaterial => string.Concat(Loc.Get("guide.bring"), Name(f.MaterialName, Loc.Get("guide.blocks")), Loc.Get("guide.then_press"), Key(HintAction.Build), Loc.Get("guide.at_the_marker")),
        GuideLesson.Rest => string.Concat(Key(HintAction.Rest), Loc.Get("guide.rest_and_heal_ideally_in_your")),
        GuideLesson.Board => string.Concat(Loc.Get("guide.at_the_board_in_the_nest"), Key(HintAction.Board)),
        GuideLesson.Court => string.Concat(Key(HintAction.Court), Loc.Get("guide.court_nearby_colony_members_to_have")),
        GuideLesson.Skills => string.Concat(Key(HintAction.Skills), Loc.Get("guide.body_skills")),
        GuideLesson.Chronicle => string.Concat(Key(HintAction.Chronicle), Loc.Get("guide.lineage_deeds_and_consequences_of_death")),
        GuideLesson.Strike => f.Touch
            ? Loc.Get("guide.tap_to_strike_double_tap_to")
            : string.Concat(Key(HintAction.Strike), Loc.Get("guide.strike"), Key(HintAction.Lunge), Loc.Get("guide.dash_release_at_the_peak_for")),
        GuideLesson.Guard => f.Touch
            ? Loc.Get("guide.blocking_halves_damage_dodging_can_avoid")
            : string.Concat(Key(HintAction.Guard), Loc.Get("guide.block_half_the_damage"), Key(HintAction.Dodge), Loc.Get("guide.dodge_at_the_risk_of_a")),
        GuideLesson.Terminal => string.Concat(Loc.Get("guide.stand_nearby"), Key(HintAction.Market), Loc.Get("guide.open_exchange")),
        GuideLesson.SlotMachine => string.Concat(Key(HintAction.Slot), Loc.Get("guide.play_against_the_colony_or_treasury")),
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

    private static string Where(float distance, int sector) => string.Concat(Whole(distance).ToString(System.Globalization.CultureInfo.InvariantCulture), Loc.Get("colony.m"), Direction(sector));

    private static string Key(HintAction action) => KeyHints.Of(action).Keys;

    private static string Name(string name, string fallback)
        => string.IsNullOrWhiteSpace(name) ? fallback : name.Length <= MaxName ? name : name.Substring(0, MaxName);

    private static string Cap(string text) => text.Length <= MaxText ? text : text.Substring(0, MaxText);

    private static int Whole(float value) => math.isfinite(value) ? (int)math.round(math.clamp(value, 0f, 99999f)) : 0;
}
