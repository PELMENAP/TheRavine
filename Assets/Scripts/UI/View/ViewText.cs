using TheRavine.Base;

public enum ViewGroup : byte
{
    Windows,
    Fight,
    Body,
    Colony,
    Sound,
    Count,
}

// Names of the elements and of their choices in the view window.
public static class ViewText
{
    private static string[] Sizes => SizesCache.Value;
    private static readonly Loc.Cache<string[]> SizesCache = new(() => new string[] { Loc.Get("view.small"), Loc.Get("view.normal"), Loc.Get("view.large") });
    private static readonly string[] Fades = { "100%", "75%", "50%" };

    public static ViewGroup GroupOf(UiElement element) => element switch
    {
        <= UiElement.EventsWindow or UiElement.SlotWindow or UiElement.LawsWindow => ViewGroup.Windows,
        <= UiElement.FightLines or UiElement.StrikeCharge => ViewGroup.Fight,
        <= UiElement.BodyCue or UiElement.MiningBar or UiElement.CraftReadout or UiElement.JumpCharge or UiElement.SprintStamina or UiElement.WeatherIndicator => ViewGroup.Body,
        UiElement.MusicSound or UiElement.RadioSound or UiElement.BraamSound => ViewGroup.Sound,
        _ => ViewGroup.Colony,
    };

    public static string GroupName(ViewGroup group) => group switch
    {
        ViewGroup.Windows => Loc.Get("hints.windows"),
        ViewGroup.Fight => Loc.Get("hints.combat"),
        ViewGroup.Body => Loc.Get("hints.body"),
        ViewGroup.Colony => Loc.Get("hints.colony"),
        ViewGroup.Sound => Loc.Get("view.sound"),
        _ => string.Empty,
    };

    public static string Name(UiElement element) => element switch
    {
        UiElement.BodyWindow => Loc.Get("hints.body_2"),
        UiElement.SkillsWindow => Loc.Get("hints.skills"),
        UiElement.LawsWindow => Loc.Get("laws.title"),
        UiElement.ColonyWindow => Loc.Get("body.colony"),
        UiElement.ExchangeWindow => Loc.Get("hints.market"),
        UiElement.ChronicleWindow => Loc.Get("view.chronicle"),
        UiElement.EventsWindow => Loc.Get("view.events"),
        UiElement.StrikeRecovery => Loc.Get("view.strike_readiness"),
        UiElement.BlockRecovery => Loc.Get("view.block_readiness"),
        UiElement.DodgeRecovery => Loc.Get("view.dodge_readiness"),
        UiElement.DamageNumbers => Loc.Get("view.damage_and_speech"),
        UiElement.FightLines => Loc.Get("view.strike_lines"),
        UiElement.HealthLine => Loc.Get("body.health"),
        UiElement.EnergyLine => Loc.Get("body.energy"),
        UiElement.ColdLine => Loc.Get("body.cold"),
        UiElement.BodyCue => Loc.Get("view.hunger_cold_wounds"),
        UiElement.ColonyNeeds => Loc.Get("view.colony_needs"),
        UiElement.MiningBar => Loc.Get("view.mining_time"),
        UiElement.CraftReadout => Loc.Get("view.craft_calculation"),
        UiElement.StrikeCharge => Loc.Get("skills.strike_power"),
        UiElement.MusicSound => Loc.Get("view.music_when_thriving"),
        UiElement.RadioSound => Loc.Get("view.radio"),
        UiElement.BraamSound => Loc.Get("view.deed_sound"),
        UiElement.SlotWindow => Loc.Get("view.slot_machine"),
        UiElement.JumpCharge => Loc.Get("view.jump_charge"),
        UiElement.SprintStamina => Loc.Get("view.sprint_stamina"),
        UiElement.WeatherIndicator => Loc.Get("view.weather_indicator"),
        _ => string.Empty,
    };

    public static bool HasPlace(UiElement element) => element is UiElement.StrikeRecovery or UiElement.BlockRecovery or UiElement.DodgeRecovery;

    // What is heard has no size; its strength is its loudness.
    public static bool HasSize(UiElement element) => GroupOf(element) != ViewGroup.Sound;

    public static string Shown(bool available, in UiLook look) => !available ? Loc.Get("body.none") : look.Shown ? Loc.Get("settings.on") : Loc.Get("settings.off");

    public static string Size(in UiLook look) => Sizes[look.Size];

    public static string Fade(in UiLook look) => Fades[look.Fade];

    public static string Place(UiPlace place) => place switch
    {
        UiPlace.Screen => Loc.Get("view.on_screen"),
        UiPlace.Body => Loc.Get("view.near_body"),
        _ => Loc.Get("view.everywhere"),
    };
}
