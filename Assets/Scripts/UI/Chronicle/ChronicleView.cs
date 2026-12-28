using TheRavine.EntityControl;

// Texts of the chronicle window. Every deed says how it is done and what it gives the body that does it.
public static class ChronicleView
{
    public readonly struct Row
    {
        public readonly string Name;
        public readonly string Way;

        public Row(string name, string way)
        {
            Name = name;
            Way = way;
        }
    }

    public static string Unknown => Loc.Get("chronicle.reading_chronicle");
    public static string NoHeir => Loc.Get("chronicle.death_now_would_end_the_line");
    public static string NoHeirAdvice => Loc.Get("chronicle.court_near_a_nest_with_room");
    public static string HeirKeeps => Loc.Get("chronicle.you_inherit_the_offspring_s_skills");

    // In the order of the Deed enum.
    private static Row[] Rows => RowsCache.Value;
    private static readonly Loc.Cache<Row[]> RowsCache = new(() => new Row[] {
        new(Loc.Get("chronicle.joining_a_colony"), Loc.Get("chronicle.stay_near_the_nest_until_accepted")),
        new(Loc.Get("chronicle.giving_to_the_nest"), Loc.Get("chronicle.bring_fuel_food_or_stone_a")),
        new(Loc.Get("chronicle.feeding_the_hungry"), Loc.Get("chronicle.bring_food_to_the_nest_when")),
        new(Loc.Get("chronicle.first_wall"), Loc.Get("chronicle.place_a_colony_building_block_walls")),
        new(Loc.Get("chronicle.first_hunt"), Loc.Get("chronicle.kill_a_small_creature_nearby_meat")),
        new(Loc.Get("chronicle.first_offspring"), Loc.Get("chronicle.court_near_the_nest_while_healthy")),
        new(Loc.Get("chronicle.inheritance"), Loc.Get("chronicle.live_on_in_an_offspring_s")),
        new(Loc.Get("chronicle.first_winter"), Loc.Get("chronicle.survive_winter_it_chills_everyone_sleeping")),
        new(Loc.Get("chronicle.recovery"), Loc.Get("chronicle.recover_from_illness_the_body_remembers")),
        new(Loc.Get("chronicle.on_the_brink"), Loc.Get("chronicle.recover_from_near_death")),
        new(Loc.Get("chronicle.long_journey"), Loc.Get("chronicle.travel_far_from_the_nest_and")),
        new(Loc.Get("chronicle.shaping_a_law"), Loc.Get("chronicle.pay_the_colony_to_support_oppose")),
        new(Loc.Get("chronicle.death_of_old_age"), Loc.Get("chronicle.live_a_full_life_and_leave")),
        new(Loc.Get("chronicle.unbroken_line"), Loc.Get("chronicle.pass_life_on_for_several_generations")),
    });

    public static int Count => Rows.Length;

    public static ref readonly Row Of(Deed deed) => ref Rows[(int)deed];

    public static int Done(uint deeds)
    {
        int n = 0;
        for (int i = 0; i < Rows.Length; i++)
            if (LineChronicle.Has(deeds, (Deed)i)) n++;
        return n;
    }

    public static string Summary(in ChronicleEvent e) => Loc.Format("chronicle.generation_deeds_of", e.Generation, Done(e.Deeds), Rows.Length);

    public static string Stake(in ChronicleEvent e)
    {
        if (e.Descendants <= 0) return NoHeir;
        string living = Loc.Get("chronicle.living_offspring") + e.Descendants;
        return Loc.Format("chronicle.on_death_you_move_to_the", living, (int)e.HeirDistance);
    }

    public static string Advice(in ChronicleEvent e) => e.Descendants <= 0 ? NoHeirAdvice : HeirKeeps;

    // What a line does once in a generation or less often.
    public static bool IsGreat(byte deed) => (Deed)deed is Deed.Child or Deed.BloodPassed or Deed.Winter or Deed.GreyHair or Deed.DeepLine;

    public static string Recorded(byte deed) => deed < Rows.Length ? Loc.Get("chronicle.chronicle") + Rows[deed].Name : string.Empty;
}
