using TheRavine.EntityControl;

namespace TheRavine.Inventory
{
    public static class HudText
    {
        public const string HeirContinues = "You continue as a descendant.";
        public const string NoHeir = "A new body begins elsewhere.";
        public const string UnknownCause = "unknown cause";
        public static readonly string ColdAtNight = string.Concat(
            "Nights are cold outside a nest. ",
            KeyHints.Of(HintAction.BodyReadings).Keys, " shows body readings; ",
            KeyHints.Of(HintAction.Deposit).Keys, " at your nest deposits fuel.");

        private static readonly string[] DeathCauses =
        {
            "killed",
            "starvation",
            "disease",
            "poison",
            "old age",
            "fire",
            "wind",
            "lightning"
        };

        public const string NotHungry = "Not hungry";
        public const string NotEdible = "Not edible";
        public const string CannotEat = "Cannot eat now";

        public static string EatRefusal(byte result) => (EatResult)result switch
        {
            EatResult.Full => NotHungry,
            EatResult.NotFood => NotEdible,
            _ => CannotEat,
        };

        public static string CauseName(byte cause) =>
            cause < DeathCauses.Length ? DeathCauses[cause] : UnknownCause;

        public static string Succession(bool heirFound, byte cause) =>
            string.Concat("You died (", CauseName(cause), "). ", heirFound ? HeirContinues : NoHeir);
    }
}
