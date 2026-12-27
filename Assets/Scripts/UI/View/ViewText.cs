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
    private static readonly string[] Sizes = { "Малый", "Обычный", "Крупный" };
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
        ViewGroup.Windows => "ОКНА",
        ViewGroup.Fight => "БОЙ",
        ViewGroup.Body => "ТЕЛО",
        ViewGroup.Colony => "КОЛОНИЯ",
        ViewGroup.Sound => "ЗВУК",
        _ => string.Empty,
    };

    public static string Name(UiElement element) => element switch
    {
        UiElement.BodyWindow => "Тело",
        UiElement.SkillsWindow => "Навыки",
        UiElement.ColonyWindow => "Колония",
        UiElement.ExchangeWindow => "Биржа",
        UiElement.ChronicleWindow => "Летопись",
        UiElement.EventsWindow => "События",
        UiElement.StrikeRecovery => "Готовность удара",
        UiElement.BlockRecovery => "Готовность блока",
        UiElement.DodgeRecovery => "Готовность уклонения",
        UiElement.DamageNumbers => "Урон и речь",
        UiElement.FightLines => "Линии ударов",
        UiElement.HealthLine => "Здоровье",
        UiElement.EnergyLine => "Энергия",
        UiElement.ColdLine => "Холод",
        UiElement.BodyCue => "Голод, холод, раны",
        UiElement.ColonyNeeds => "Нужды колонии",
        UiElement.MiningBar => "Время добычи",
        UiElement.CraftReadout => "Расчёт изготовления",
        UiElement.StrikeCharge => "Сила удара",
        UiElement.MusicSound => "Музыка при благополучии",
        UiElement.RadioSound => "Радио",
        UiElement.BraamSound => "Звук свершения",
        UiElement.SlotWindow => "Автомат",
        _ => string.Empty,
    };

    public static bool HasPlace(UiElement element) => element is UiElement.StrikeRecovery or UiElement.BlockRecovery or UiElement.DodgeRecovery;

    // What is heard has no size; its strength is its loudness.
    public static bool HasSize(UiElement element) => GroupOf(element) != ViewGroup.Sound;

    public static string Shown(bool available, in UiLook look) => !available ? "Нет" : look.Shown ? "Вкл" : "Выкл";

    public static string Size(in UiLook look) => Sizes[look.Size];

    public static string Fade(in UiLook look) => Fades[look.Fade];

    public static string Place(UiPlace place) => place switch
    {
        UiPlace.Screen => "На экране",
        UiPlace.Body => "У тела",
        _ => "Везде",
    };
}
