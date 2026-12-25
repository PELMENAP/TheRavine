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

        public const string FellApart = "Flawed parts fell apart";

        public static string WornOut(string title, bool flame) => $"{title ?? UnknownResult} {(flame ? "burned out" : "broke")}";

        public static string TakenApart(string title, int units)
            => $"{title ?? UnknownResult} taken apart \u00B7 {(units > 0 ? $"{units} back" : "nothing left")}";

        // What a known recipe says before the attempt: the match to expect and where its target lies on the axes it weighs.
        public static string Foreseen(string title, int match, in CraftCatalog.Attractor recipe)
        {
            var text = new System.Text.StringBuilder($"{title ?? UnknownResult} \u00B7 {match} % expected\nTarget:");
            for (int i = 0; i < MaterialVector.Axes; i++)
                if (recipe.Weights[i] > 0f) text.Append($" {(MaterialAxis)i} {UnityEngine.Mathf.RoundToInt(100f * recipe.Target[i])}");
            return text.ToString();
        }

        private static readonly string[] Defects =
        {
            "brittle", "blunt", "tangled", "crumbles", "overheats", "burns weakly", "conducts too much", "conducts too little",
            "toxic", "inert", "heavy", "no weight behind it",
        };

        // What came out, without the match.
        public static string CraftHead(in CraftOutcome outcome, string title, in SimulationRules.RulesFrame r)
            => outcome.Made ? string.Concat(title ?? UnknownResult, outcome.Units > 1 ? $" x{outcome.Units}" : string.Empty)
                : outcome.Match >= r.CraftRoughFrom ? "Too little material" : "Scrap";

        // Product, match and what is furthest off; a sound match needs no diagnosis.
        public static string CraftResult(in CraftOutcome outcome, string title, in SimulationRules.RulesFrame r)
        {
            if (outcome.Refused) return CraftRefusalText(outcome.Refusal);
            string match = $"{CraftHead(in outcome, title, in r)} \u00B7 {outcome.Match} %";
            string diagnosis = CraftView.Diagnosis(in outcome, in r);
            return diagnosis.Length == 0 ? match : $"{match} \u00B7 {diagnosis}";
        }

        // The axis, how far it is off and what that does to a thing.
        public static string Diagnosis(byte defect, float error)
            => Diagnosis(defect, System.Math.Abs(error).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));

        // A thing keeps only the side its axis is off to.
        public static string Diagnosis(byte defect) => Diagnosis(defect, string.Empty);

        private static string Diagnosis(byte defect, string size)
        {
            if (defect == 0 || defect > ItemQuality.MaxDefect) return string.Empty;
            int axis = (int)CraftLaw.AxisOf(defect);
            bool excess = CraftLaw.IsExcess(defect);
            return $"{(MaterialAxis)axis} {(excess ? "+" : "\u2212")}{size} \u00B7 {Defects[2 * axis + (excess ? 0 : 1)]}";
        }

        // The line a flawed thing adds to its description; nothing for a sound one.
        public static string Quality(ItemQuality quality)
            => quality.IsSound ? string.Empty : $"Match {100 - quality.Flaw} % \u00B7 {Diagnosis(quality.Defect)}";

        public static string CraftRefusalText(CraftRefusal refusal) => refusal switch
        {
            CraftRefusal.Dead => "The body cannot craft now",
            CraftRefusal.Busy => "Still busy with the last attempt",
            CraftRefusal.BadMix => "Put at least two units together",
            CraftRefusal.NotMaterial => "One of these is no material",
            CraftRefusal.NoStock => "Materials are missing",
            CraftRefusal.NoAmbient => "No hearth or frost here",
            CraftRefusal.Tired => "Not enough energy to craft",
            CraftRefusal.NoRoom => "Free a slot first",
            CraftRefusal.NotProduct => "No hands made this",
            CraftRefusal.Off => "Nothing can be crafted in this world",
            _ => "Crafting is not ready",
        };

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
            FuelDepositResult.Flawed => "The nest stores only sound things",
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
