using TheRavine.EntityControl;

namespace TheRavine.Inventory
{
    public static class HudText
    {
        public const string HeirContinues = "You continue as a descendant.";
        public const string NoHeir = "The line ends. A new body begins elsewhere.";
        public const string UnknownCause = "unknown cause";
        public static readonly string ColdAtNight = string.Concat(
            "Nights are cold outside a nest. ",
            KeyHints.Of(HintAction.BodyReadings).Keys, " shows body readings; ",
            KeyHints.Of(HintAction.Deposit).Keys, " at your nest deposits fuel, food or stone.");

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

        public const string AgeMature = "Age: mature";
        public const string AgeOld = "Age: old";
        public const string AgeNearLimit = "Age: near the limit";
        public const string NestPrefix = "Nest \u00B7 Colony ";

        public const string Hurt = "The body was hurt";

        public const string NotHungry = "Not hungry";
        public const string NotEdible = "Not edible";
        public const string CannotEat = "Cannot eat now";

        public static string EatRefusal(byte result) => (EatResult)result switch
        {
            EatResult.Full => NotHungry,
            EatResult.NotFood => NotEdible,
            _ => CannotEat,
        };

        public static bool ForageIsQuiet(byte result) => PlayerForaging.Fed((ForageResult)result);

        public static string ForageText(byte result) => (ForageResult)result switch
        {
            ForageResult.Plant => "Ate what grew here",
            ForageResult.Meat => "Ate meat",
            ForageResult.Hunted => "The hunt succeeded",
            ForageResult.Store => "Ate from the nest store",
            ForageResult.Raid => "Ate from a foreign store",
            ForageResult.Missed => "It got away",
            ForageResult.Full => NotHungry,
            ForageResult.Poisonous => "Only poisonous food here",
            ForageResult.KeptForYoung => "The nest keeps this food for its young",
            ForageResult.StoreEmpty => "The nest store is empty",
            ForageResult.Nothing => "Nothing to eat within reach",
            _ => CannotEat,
        };

        public const string UnknownResult = "unknown result";

        public static string BuildResult(byte result) => (PlayerBuildResult)result switch
        {
            PlayerBuildResult.Placed => "Cell placed",
            PlayerBuildResult.Mended => "Cell mended",
            PlayerBuildResult.Rate => "Too many build requests",
            PlayerBuildResult.Inactive => "The body cannot build now",
            PlayerBuildResult.NoColony => "No colony to build for",
            PlayerBuildResult.NotReady => "Building is not ready",
            PlayerBuildResult.NoSite => "No building site to work on",
            PlayerBuildResult.NoMaterial => "No building material",
            PlayerBuildResult.NoEnergy => "Not enough energy to build",
            PlayerBuildResult.Refused => "Cannot build here",
            _ => UnknownResult,
        };

        public static bool BuildIsQuiet(byte result) => result == (byte)PlayerBuildResult.Placed || result == (byte)PlayerBuildResult.Mended;

        public static string MarkResult(byte kind, bool ok) => (TaskKind)kind switch
        {
            TaskKind.BringFuel => ok ? "Fuel task marked" : "Fuel task not marked here",
            TaskKind.BringFood => ok ? "Food task marked" : "Food task not marked here",
            _ => UnknownResult,
        };

        public const string NothingHeld = "Choose fuel, food or stone in the bottom row first";
        public const string RestHungry = "Too hungry to rest";
        public const string ChildBorn = "A child is born";

        public static string DepositResult(byte result) => (FuelDepositResult)result switch
        {
            FuelDepositResult.Ok => "Given to the nest",
            FuelDepositResult.Dead => "The body cannot give anything now",
            FuelDepositResult.NoColony => "No colony to give to: stay in a nest to join one",
            FuelDepositResult.NotAtNest => "Too far from your nest",
            FuelDepositResult.NotFuel => "The nest takes only fuel, safe food and stone",
            FuelDepositResult.NoStock => "Nothing left to give",
            FuelDepositResult.NotReady => "The nest cannot take it now",
            _ => UnknownResult,
        };

        public static bool DepositIsQuiet(byte result) => result == (byte)FuelDepositResult.Ok;

        public static string CourtRefusal(byte result) => string.Concat("Cannot court: ", BodyReasonsView.CourtResultText(result));

        public static string Birth(byte outcome) => outcome == BirthOutcome.Born
            ? ChildBorn
            : string.Concat("No child: ", BodyReasonsView.BirthText((byte)CourtResult.Queued, outcome));

        public static string NestEntered(int colonyId) => string.Concat(NestPrefix, ColonyPhenotype.Code(colonyId));

        public static string AgeMilestone(int index) => index switch
        {
            0 => AgeMature,
            1 => AgeOld,
            2 => AgeNearLimit,
            _ => string.Empty,
        };

        public static string CauseName(byte cause) =>
            cause < DeathCauses.Length ? DeathCauses[cause] : UnknownCause;

        public static string Succession(bool heirFound, byte cause) =>
            string.Concat("You died (", CauseName(cause), "). ", heirFound ? HeirContinues : NoHeir);
    }
}
