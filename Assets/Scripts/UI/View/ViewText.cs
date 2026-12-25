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
    private static readonly string[] Sizes = { "Small", "Normal", "Large" };
    private static readonly string[] Fades = { "100%", "75%", "50%" };

    public static ViewGroup GroupOf(UiElement element) => element switch
    {
        <= UiElement.EventsWindow or UiElement.SlotWindow => ViewGroup.Windows,
        <= UiElement.FightLines or UiElement.StrikeCharge => ViewGroup.Fight,
        <= UiElement.BodyCue or UiElement.MiningBar or UiElement.CraftReadout => ViewGroup.Body,
        UiElement.MusicSound or UiElement.RadioSound or UiElement.BraamSound => ViewGroup.Sound,
        _ => ViewGroup.Colony,
    };

    public static string GroupName(ViewGroup group) => group switch
    {
        ViewGroup.Windows => "WINDOWS",
        ViewGroup.Fight => "FIGHT",
        ViewGroup.Body => "BODY",
        ViewGroup.Colony => "COLONY",
        ViewGroup.Sound => "SOUND",
        _ => string.Empty,
    };

    public static string Name(UiElement element) => element switch
    {
        UiElement.BodyWindow => "Body",
        UiElement.SkillsWindow => "Skills",
        UiElement.ColonyWindow => "Colony",
        UiElement.ExchangeWindow => "Exchange",
        UiElement.ChronicleWindow => "Chronicle",
        UiElement.EventsWindow => "Events",
        UiElement.StrikeRecovery => "Strike recovery",
        UiElement.BlockRecovery => "Block recovery",
        UiElement.DodgeRecovery => "Dodge recovery",
        UiElement.DamageNumbers => "Damage and words",
        UiElement.FightLines => "Lines of blows",
        UiElement.HealthLine => "Health",
        UiElement.EnergyLine => "Energy",
        UiElement.ColdLine => "Cold",
        UiElement.BodyCue => "Hungry, cold, hurt",
        UiElement.ColonyNeeds => "Need of the colony",
        UiElement.MiningBar => "Time of mining",
        UiElement.CraftReadout => "Craft readout",
        UiElement.StrikeCharge => "Charge of a blow",
        UiElement.MusicSound => "Music when all is well",
        UiElement.RadioSound => "Radio",
        UiElement.BraamSound => "Call of a deed",
        UiElement.SlotWindow => "Slot machine",
        _ => string.Empty,
    };

    public static bool HasPlace(UiElement element) => element is UiElement.StrikeRecovery or UiElement.BlockRecovery or UiElement.DodgeRecovery;

    // What is heard has no size; its strength is its loudness.
    public static bool HasSize(UiElement element) => GroupOf(element) != ViewGroup.Sound;

    public static string Shown(bool available, in UiLook look) => !available ? "None" : look.Shown ? "On" : "Off";

    public static string Size(in UiLook look) => Sizes[look.Size];

    public static string Fade(in UiLook look) => Fades[look.Fade];

    public static string Place(UiPlace place) => place switch
    {
        UiPlace.Screen => "Screen",
        UiPlace.Body => "At body",
        _ => "Both",
    };
}
