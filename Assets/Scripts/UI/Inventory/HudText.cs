using TheRavine.EntityControl;

namespace TheRavine.Inventory
{
    public static class HudText
    {
        public static string HeirContinues => Loc.Get("inventory.you_live_on_in_an_offspring");
        public static string NoHeir => Loc.Get("inventory.the_line_ended_a_new_life");
        public static string UnknownCause => Loc.Get("inventory.unknown_cause");
        public static string ColdAtNight => ColdText.Value;
        private static readonly Loc.Cache<string> ColdText = new(() => string.Concat(
            Loc.Get("inventory.nights_are_cold_outside_the_nest"),
            KeyHints.Of(HintAction.BodyReadings).Keys, Loc.Get("inventory.body_readings"),
            KeyHints.Of(HintAction.Deposit).Keys, Loc.Get("inventory.give_the_nest_fuel_food_or")));

        private static string[] DeathCauses => DeathCausesCache.Value;
        private static readonly Loc.Cache<string[]> DeathCausesCache = new(() => new string[] {
            Loc.Get("inventory.killed"),
            Loc.Get("inventory.hunger"),
            Loc.Get("inventory.illness"),
            Loc.Get("inventory.poisoning"),
            Loc.Get("inventory.old_age_2"),
            Loc.Get("inventory.fire"),
            Loc.Get("inventory.wind"),
            Loc.Get("inventory.lightning")
        });

        public static string AgeMature => Loc.Get("inventory.maturity");
        public static string AgeOld => Loc.Get("inventory.old_age");
        public static string AgeNearLimit => Loc.Get("inventory.near_the_age_limit");
        public static string NestPrefix => Loc.Get("inventory.nest_colony");

        public static string Hurt => Loc.Get("guide.you_are_wounded");

        public static string NotHungry => Loc.Get("inventory.not_hungry");
        public static string NotEdible => Loc.Get("inventory.inedible");
        public static string CannotEat => Loc.Get("inventory.cannot_eat_now");

        public static string EatRefusal(byte result) => (EatResult)result switch
        {
            EatResult.Full => NotHungry,
            EatResult.NotFood => NotEdible,
            _ => CannotEat,
        };

        public static bool ForageIsQuiet(byte result) => PlayerForaging.Fed((ForageResult)result);

        public static string ForageText(byte result) => (ForageResult)result switch
        {
            ForageResult.Plant => Loc.Get("inventory.ate_a_plant"),
            ForageResult.Meat => Loc.Get("inventory.ate_meat"),
            ForageResult.Hunted => Loc.Get("inventory.successful_hunt"),
            ForageResult.Store => Loc.Get("inventory.food_from_your_nest"),
            ForageResult.Raid => Loc.Get("inventory.food_from_another_nest"),
            ForageResult.Missed => Loc.Get("inventory.prey_escaped"),
            ForageResult.Full => NotHungry,
            ForageResult.Poisonous => Loc.Get("inventory.only_poisonous_food_here"),
            ForageResult.KeptForYoung => Loc.Get("inventory.food_reserved_for_young"),
            ForageResult.StoreEmpty => Loc.Get("inventory.nest_stores_empty"),
            ForageResult.Nothing => Loc.Get("inventory.no_food_nearby"),
            _ => CannotEat,
        };

        public static string UnknownResult => Loc.Get("inventory.unknown_result");

        public static string FellApart => Loc.Get("inventory.flawed_parts_fell_apart");

        public static string WornOut(string title, bool flame) => Loc.Format(flame ? "inventory.burnt" : "inventory.broken", title ?? UnknownResult);

        public static string TakenApart(string title, int units)
            => Loc.Format("inventory.dismantled", title ?? UnknownResult, (units > 0 ? Loc.Format("inventory.returned", units) : Loc.Get("inventory.nothing_left")));

        // What a known recipe says before the attempt: the match to expect and where its target lies on the axes it weighs.
        public static string Foreseen(string title, int match, in CraftCatalog.Attractor recipe)
        {
            var text = new System.Text.StringBuilder(Loc.Format("inventory.expected_ntarget", title ?? UnknownResult, match));
            for (int i = 0; i < MaterialVector.Axes; i++)
                if (recipe.Weights[i] > 0f) text.Append($" {CraftView.AxisName(i)} {UnityEngine.Mathf.RoundToInt(100f * recipe.Target[i])}");
            return text.ToString();
        }

        private static string[] Defects => DefectsCache.Value;
        private static readonly Loc.Cache<string[]> DefectsCache = new(() => new string[] {
            Loc.Get("inventory.brittle"), Loc.Get("inventory.blunt_edge"), Loc.Get("inventory.tangles"), Loc.Get("inventory.crumbles"), Loc.Get("inventory.overheats"), Loc.Get("inventory.burns_poorly"), Loc.Get("inventory.excess_conductivity"), Loc.Get("inventory.low_conductivity"),
            Loc.Get("inventory.toxic"), Loc.Get("inventory.inert"), Loc.Get("inventory.heavy"), Loc.Get("inventory.too_light"),
        });

        // What came out, without the match.
        public static string CraftHead(in CraftOutcome outcome, string title, in SimulationRules.RulesFrame r)
            => outcome.Made ? string.Concat(title ?? UnknownResult, outcome.Units > 1 ? $" x{outcome.Units}" : string.Empty)
                : outcome.Match >= r.CraftRoughFrom ? Loc.Get("inventory.too_little_material") : Loc.Get("inventory.scrap");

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
            return $"{CraftView.AxisName(axis)} {(excess ? "+" : "\u2212")}{size} \u00B7 {Defects[2 * axis + (excess ? 0 : 1)]}";
        }

        // The line a flawed thing adds to its description; nothing for a sound one.
        public static string Quality(ItemQuality quality)
            => quality.IsSound ? string.Empty : Loc.Format("inventory.match", 100 - quality.Flaw, Diagnosis(quality.Defect));

        public static string CraftRefusalText(CraftRefusal refusal) => refusal switch
        {
            CraftRefusal.Dead => Loc.Get("inventory.cannot_craft_yet"),
            CraftRefusal.Busy => Loc.Get("inventory.previous_attempt_still_in_progress"),
            CraftRefusal.BadMix => Loc.Get("inventory.at_least_two_units_required"),
            CraftRefusal.NotMaterial => Loc.Get("inventory.unusable_item"),
            CraftRefusal.NoStock => Loc.Get("inventory.insufficient_materials"),
            CraftRefusal.NoAmbient => Loc.Get("inventory.no_hearth_or_frost_here"),
            CraftRefusal.Tired => Loc.Get("inventory.too_little_energy_to_craft"),
            CraftRefusal.NoRoom => Loc.Get("inventory.free_a_slot"),
            CraftRefusal.NotProduct => Loc.Get("inventory.item_was_not_crafted"),
            CraftRefusal.Off => Loc.Get("inventory.crafting_disabled_in_this_world"),
            _ => Loc.Get("inventory.crafting_unavailable"),
        };

        public static string BuildResult(byte result) => (PlayerBuildResult)result switch
        {
            PlayerBuildResult.Placed => Loc.Get("inventory.block_placed"),
            PlayerBuildResult.Mended => Loc.Get("inventory.block_repaired"),
            PlayerBuildResult.Rate => Loc.Get("inventory.too_many_build_requests"),
            PlayerBuildResult.Inactive => Loc.Get("inventory.cannot_build_yet"),
            PlayerBuildResult.NoColony => Loc.Get("inventory.no_colony_to_build_for"),
            PlayerBuildResult.NotReady => Loc.Get("inventory.construction_unavailable"),
            PlayerBuildResult.NoSite => Loc.Get("inventory.no_building_site"),
            PlayerBuildResult.NoMaterial => Loc.Get("inventory.no_building_material"),
            PlayerBuildResult.NoEnergy => Loc.Get("inventory.too_little_energy_to_build"),
            PlayerBuildResult.Refused => Loc.Get("inventory.cannot_build_here"),
            _ => UnknownResult,
        };

        public static bool BuildIsQuiet(byte result) => result == (byte)PlayerBuildResult.Placed || result == (byte)PlayerBuildResult.Mended;

        public static string MarkResult(byte kind, bool ok) => (TaskKind)kind switch
        {
            (TaskKind)ColonyMarks.Danger => ok ? Loc.Get("inventory.danger_marked") : Loc.Get("inventory.cannot_mark_danger_here"),
            TaskKind.BringFuel => ok ? Loc.Get("inventory.fuel_task_marked") : Loc.Get("inventory.cannot_mark_fuel_here"),
            TaskKind.BringFood => ok ? Loc.Get("inventory.food_task_marked") : Loc.Get("inventory.cannot_mark_food_here"),
            _ => UnknownResult,
        };

        public static string NothingHeld => Loc.Get("inventory.select_fuel_food_or_stone_in");
        public static string RestHungry => Loc.Get("inventory.hunger_prevents_rest");
        public static string ChildBorn => Loc.Get("inventory.offspring_born");

        public static string DepositResult(byte result) => (FuelDepositResult)result switch
        {
            FuelDepositResult.Ok => Loc.Get("inventory.given_to_nest"),
            FuelDepositResult.Dead => Loc.Get("inventory.cannot_give_an_item_yet"),
            FuelDepositResult.NoColony => Loc.Get("inventory.stay_in_the_nest_to_join"),
            FuelDepositResult.NotAtNest => Loc.Get("inventory.nest_too_far_away"),
            FuelDepositResult.NotFuel => Loc.Get("inventory.nest_accepts_fuel_safe_food_and"),
            FuelDepositResult.NoStock => Loc.Get("inventory.nothing_to_give"),
            FuelDepositResult.NotReady => Loc.Get("inventory.nest_not_accepting_items_yet"),
            FuelDepositResult.Flawed => Loc.Get("inventory.nest_only_stores_flawless_items"),
            _ => UnknownResult,
        };

        public static bool DepositIsQuiet(byte result) => result == (byte)FuelDepositResult.Ok;

        public static string CourtRefusal(byte result) => string.Concat(Loc.Get("inventory.cannot_court"), BodyReasonsView.CourtResultText(result));

        public static string Birth(byte outcome) => outcome == BirthOutcome.Born
            ? ChildBorn
            : string.Concat(Loc.Get("inventory.birth_failed"), BodyReasonsView.BirthText((byte)CourtResult.Queued, outcome));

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
            string.Concat(Loc.Get("inventory.you_died"), CauseName(cause), "). ", heirFound ? HeirContinues : NoHeir);
    }
}
