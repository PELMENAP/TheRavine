namespace TheRavine.Inventory
{
    public static class HudText
    {
        public const string HeirContinues = "You continue as a descendant.";
        public const string NoHeir = "A new body begins elsewhere.";
        public const string UnknownCause = "unknown cause";
        public const string ColdAtNight = "Nights are cold outside a nest.";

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

        public static string CauseName(byte cause) =>
            cause < DeathCauses.Length ? DeathCauses[cause] : UnknownCause;

        public static string Succession(bool heirFound, byte cause) =>
            string.Concat("You died (", CauseName(cause), "). ", heirFound ? HeirContinues : NoHeir);
    }
}
