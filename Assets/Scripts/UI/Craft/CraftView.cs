using System.Globalization;
using UnityEngine;

namespace TheRavine.Inventory
{
    // What a creature may know of the mix before it tries: the vector always, the target and the match to expect only of a recipe it knows.
    public struct CraftReading
    {
        public const int NoRecipe = -1;

        // Why the mix cannot be tried yet.
        public CraftRefusal Lack;
        public bool HasMix;
        public MaterialVector Mix;
        // Index in the catalogue of the known recipe the mix is nearest to.
        public int Recipe;
        public CraftOutcome Expected;

        public readonly bool Known => Recipe != NoRecipe;
    }

    // Pure: what the craft readout says and how a result sounds. The words for defects and refusals are in HudText.
    public static class CraftView
    {
        public const int NoTarget = -1;

        // The mix must be normalised; with lack it may hold fewer units than an attempt needs.
        public static CraftReading Read(CraftRefusal lack, in CraftMix mix, in MaterialVector shift, CraftCatalog catalog, RecipeMemory known,
            in SimulationRules.RulesFrame r)
        {
            var reading = new CraftReading { Recipe = CraftReading.NoRecipe, Lack = !r.CraftEnabled || catalog.AttractorCount == 0 ? CraftRefusal.Off : lack };
            if (mix.Count == 0 || !CraftLaw.TryBlend(in mix, in shift, catalog, out MaterialVector vector, out _, out _, out _)) return reading;

            reading.HasMix = true;
            reading.Mix = vector;
            if (reading.Lack == CraftRefusal.None && CraftLaw.Foresee(in mix, in shift, catalog, known, in r, out CraftOutcome expected) &&
                catalog.TryByNumber(expected.Number, out int recipe))
            {
                reading.Recipe = recipe;
                reading.Expected = expected;
            }
            return reading;
        }

        public static int Hundredths(float value) => Mathf.RoundToInt(100f * value);

        // Where the tick of the axis stands, in hundredths; none for an unknown recipe and for an axis the recipe does not ask about.
        public static int TargetOf(in CraftReading reading, CraftCatalog catalog, int axis)
        {
            if (!reading.Known) return NoTarget;
            ref readonly CraftCatalog.Attractor recipe = ref catalog.At(reading.Recipe);
            return recipe.Weights[axis] > 0f ? Hundredths(recipe.Target[axis]) : NoTarget;
        }

        public static string AxisName(int axis) => (MaterialAxis)axis switch
        {
            MaterialAxis.Hardness => Loc.Get("craft.hardness"),
            MaterialAxis.Binding => Loc.Get("craft.cohesion"),
            MaterialAxis.Energy => Loc.Get("body.energy"),
            MaterialAxis.Conductivity => Loc.Get("craft.conductivity"),
            MaterialAxis.Bioactivity => Loc.Get("craft.bioactivity"),
            MaterialAxis.Mass => Loc.Get("craft.mass"),
            _ => "—",
        };

        public static string Value(int hundredths) => (hundredths * 0.01f).ToString("0.00", CultureInfo.InvariantCulture);

        public static string Percent(int percent) => $"{percent} %";

        // A scrap to expect is told by the thing it falls short of: the recipe is known.
        public static string ExpectedName(in CraftOutcome expected, string title, in SimulationRules.RulesFrame r)
            => expected.Match < r.CraftRoughFrom ? title ?? HudText.UnknownResult : HudText.CraftHead(in expected, title, in r);

        // Nothing for a sound match.
        public static string Diagnosis(in CraftOutcome outcome, in SimulationRules.RulesFrame r)
            => outcome.Refused || outcome.Defect == 0 || outcome.Match >= r.CraftSoundFrom ? string.Empty
                : HudText.Diagnosis(outcome.Defect, outcome.Error[(int)CraftLaw.AxisOf(outcome.Defect)]);

        public static string Back(in CraftOutcome outcome, int back, int put) => outcome.Made ? string.Empty : Loc.Format("craft.recovered_of", back, put);

        // Never 0 for what is there.
        public static int StrengthPercent(float strength) => strength > 0f ? Mathf.Max(Hundredths(strength), 1) : 0;

        public static string AmbientText(CraftAmbient ambient, int percent)
        {
            string label = ambient switch { CraftAmbient.Hearth => Loc.Get("craft.hearth"), CraftAmbient.Frost => Loc.Get("craft.frost"), _ => Loc.Get("body.none") };
            return percent > 0 ? $"{label} {Percent(percent)}" : label;
        }

        public static UISoundType ToneOf(in CraftOutcome outcome)
            => !outcome.Made ? UISoundType.Deny : outcome.Teaches ? UISoundType.Confirm : UISoundType.Click;
    }
}
