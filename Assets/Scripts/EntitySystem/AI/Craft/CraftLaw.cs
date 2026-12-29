using System;
using Unity.Mathematics;

// The ways a flaw can cost the user of a thing. A thing has some of them, and one defect touches one.
[Flags]
public enum CraftChannel : byte
{
    None = 0,
    Life = 1,
    Effect = 2,
    Cost = 4,
    Yield = 8,
    Poison = 16,
}

// Synthesis by likeness of properties: one law for every creature. No Unity objects and no random numbers of its own.
public static class CraftLaw
{
    // What a flaw can cost the one who eats.
    public const CraftChannel FoodChannels = CraftChannel.Yield | CraftChannel.Poison;

    public static CraftOutcome Evaluate(in CraftMix request, in MaterialVector ambient, CraftCatalog catalog, in SimulationRules.RulesFrame r, float matchMul = 1f)
    {
        if (!r.CraftEnabled || catalog == null) return CraftOutcome.Refuse(CraftRefusal.Off);
        if (!request.TryNormalise(r.CraftMinUnits, r.CraftMaxUnitsPerPart, out CraftMix mix)) return CraftOutcome.Refuse(CraftRefusal.BadMix);
        if (!TryBlend(in mix, in ambient, catalog, out MaterialVector v, out float weight, out float heat, out float nutrition))
            return CraftOutcome.Refuse(CraftRefusal.NotMaterial);
        if (catalog.AttractorCount == 0) return CraftOutcome.Refuse(CraftRefusal.Off);

        CraftOutcome outcome = Judge(in v, catalog, in r, out int nearest);
        outcome.Match = (byte)math.min(100f, math.round(outcome.Match * matchMul));
        if (ClassOf(outcome.Match, in r) == CraftClass.Scrap) return outcome;

        ref readonly CraftCatalog.Attractor a = ref catalog.At(nearest);
        int units = UnitsMade(in a, weight, heat, nutrition);
        if (units == 0) return outcome;

        outcome.ResultId = a.ResultId;
        outcome.Units = (byte)units;
        outcome.Flaw = FlawOf(outcome.Match, in r);
        if (outcome.Flaw == 0) outcome.Defect = 0;
        return outcome;
    }

    // The mix must be normalised. False when a part is no material.
    public static bool TryBlend(in CraftMix mix, in MaterialVector ambient, CraftCatalog catalog, out MaterialVector v, out float weight, out float heat, out float nutrition)
    {
        v = default;
        weight = 0f;
        heat = 0f;
        nutrition = 0f;
        for (int p = 0; p < mix.Count; p++)
        {
            int id = mix.IdAt(p), units = mix.UnitsAt(p);
            if (!catalog.IsMaterial(id)) return false;

            float w = catalog.WeightOf(id) * units;
            MaterialVector m = catalog.VectorOf(id);
            for (int i = 0; i < MaterialVector.Axes; i++) v[i] += m[i] * w;
            weight += w;
            heat += catalog.HeatOf(id) * units;
            nutrition += catalog.NutritionOf(id) * units;
        }
        if (!(weight > 0f)) return false;
        for (int i = 0; i < MaterialVector.Axes; i++) v[i] = math.saturate(v[i] / weight + ambient[i]);
        return true;
    }

    // The nearest attractor, the match with it and what is most off; the catalogue must hold one. Of two equally near the smaller number wins.
    public static CraftOutcome Judge(in MaterialVector v, CraftCatalog catalog, in SimulationRules.RulesFrame r, out int nearest)
    {
        nearest = 0;
        float best = float.PositiveInfinity;
        for (int k = 0; k < catalog.AttractorCount; k++)
        {
            ref readonly CraftCatalog.Attractor a = ref catalog.At(k);
            float d2 = 0f;
            for (int i = 0; i < MaterialVector.Axes; i++) d2 += Term(in a, in v, i);
            float ratio = d2 * a.InvRadiusSq;
            if (!(ratio < best)) continue;
            best = ratio;
            nearest = k;
        }

        ref readonly CraftCatalog.Attractor near = ref catalog.At(nearest);
        var outcome = new CraftOutcome { Number = near.Number, Match = MatchOf(best, in r) };
        float worst = 0f;
        for (int i = 0; i < MaterialVector.Axes; i++)
        {
            float error = v[i] - near.Target[i];
            outcome.Error[i] = error;
            float term = Term(in near, in v, i);
            if (!(term > worst)) continue;
            worst = term;
            outcome.Defect = DefectOf(i, error > 0f);
        }
        return outcome;
    }

    private static float Term(in CraftCatalog.Attractor a, in MaterialVector v, int axis)
    {
        float d = v[axis] - a.Target[axis];
        return a.Weights[axis] * d * d;
    }

    // At the radius the match is exactly 100 * craftScrapMatch; further away it falls on but never stands still.
    public static byte MatchOf(float ratio, in SimulationRules.RulesFrame r)
        => (byte)math.clamp((int)math.floor(100f * math.pow(r.CraftScrapMatch, math.max(ratio, 0f)) + 0.5f), 0, 100);

    public static CraftClass ClassOf(int match, in SimulationRules.RulesFrame r)
        => match >= r.CraftSoundFrom ? CraftClass.Sound
            : match >= r.CraftWorkingFrom ? CraftClass.Working
            : match >= r.CraftRoughFrom ? CraftClass.Rough
            : CraftClass.Scrap;

    public static byte FlawOf(int match, in SimulationRules.RulesFrame r)
    {
        if (match >= r.CraftSoundFrom) return 0;
        int step = r.CraftFlawStep;
        return (byte)math.min((100 - match + step - 1) / step * step, ItemQuality.MaxFlaw);
    }

    public static byte DefectOf(int axis, bool excess) => (byte)(1 + 2 * axis + (excess ? 1 : 0));

    public static MaterialAxis AxisOf(int defect) => (MaterialAxis)((defect - 1) / 2);

    public static bool IsExcess(int defect) => defect > 0 && (defect & 1) == 0;

    // A thing never holds more weight, heat or food than what it is made of.
    private static int UnitsMade(in CraftCatalog.Attractor a, float weight, float heat, float nutrition)
    {
        float units = math.min(a.MaxUnits, math.floor(weight / a.UnitWeight));
        if (a.Heat > 0f) units = math.min(units, math.floor(heat / a.Heat));
        if (a.Nutrition > 0f) units = math.min(units, math.floor(nutrition / a.Nutrition));
        return (int)math.max(units, 0f);
    }

    // How strongly the surroundings are there, 0..1. Frost gives way to a hearth beside the body.
    public static float AmbientStrength(CraftAmbient ambient, float warmth, float winter, in SimulationRules.RulesFrame r)
    {
        float hearth = math.saturate(warmth / r.CraftHearthFull);
        return ambient switch
        {
            CraftAmbient.Hearth => hearth,
            CraftAmbient.Frost => math.saturate(winter) * (1f - hearth),
            _ => 0f,
        };
    }

    public static MaterialVector ShiftOf(CraftAmbient ambient, float strength, in SimulationRules.RulesFrame r) => ambient switch
    {
        CraftAmbient.Hearth => r.CraftHearthShift.Scaled(strength),
        CraftAmbient.Frost => r.CraftFrostShift.Scaled(strength),
        _ => default,
    };

    public static float CostOf(int units, in SimulationRules.RulesFrame r) => units * r.CraftEnergyPerUnit;

    public static float SecondsOf(int units, in SimulationRules.RulesFrame r) => units * r.CraftSecondsPerUnit;

    // What is asked of any body before its attempt: that the surroundings it chose are there and that it can pay and live. shift and cost go into the attempt.
    public static CraftRefusal Prepare(int units, CraftAmbient ambient, float warmth, float winter, float energy, in SimulationRules.RulesFrame r,
        out MaterialVector shift, out float cost, float costMul = 1f)
    {
        float strength = AmbientStrength(ambient, warmth, winter, in r);
        shift = ShiftOf(ambient, strength, in r);
        cost = CostOf(units, in r) * costMul;
        if (ambient != CraftAmbient.None && !(strength > 0f)) return CraftRefusal.NoAmbient;
        return energy > cost ? CraftRefusal.None : CraftRefusal.Tired;
    }

    // The share of the use of a sound thing that a unit of this quality gives.
    public static float ShareOf(ItemQuality quality) => 1f - quality.Flaw * 0.01f;

    // roll is uniform in 0..1. One unit put into an attempt that gave scrap comes back.
    public static bool Salvage(float roll, in SimulationRules.RulesFrame r) => roll < r.CraftSalvageShare;

    // How many units of one part come back after the attempt: none of what a thing was made of.
    public static int Returned(int units, bool made, Func<float> roll, in SimulationRules.RulesFrame r, float salvage = 1f)
    {
        int back = 0;
        for (int n = made ? 0 : units; n > 0; n--)
            if (salvage == 1f ? Salvage(roll(), in r) : roll() < math.min(r.SkillChanceCap, r.CraftSalvageShare * salvage)) back++;
        return back;
    }

    // Bounds of what a unit gives back: with this and with heat and food taken from the mix no chain of making and taking apart gains anything.
    public static bool SalvageFits(float weight, float unitWeight, float share) => weight <= share * unitWeight + 1e-4f;

    // Every unit on the list comes back with the chance of the share of the thing. roll gives numbers in 0..1.
    public static CraftMix TakeApart(in CraftMix parts, ItemQuality quality, Func<float> roll, float salvage = 1f, float cap = 1f)
    {
        CraftMix returned = parts;
        float share = ShareOf(quality);
        if (share < cap) share = math.min(cap, share * salvage);
        for (int i = 0; i < parts.Count; i++)
        {
            int back = 0;
            for (int n = parts.UnitsAt(i); n > 0; n--)
                if (roll() < share) back++;
            returned.SetUnits(i, back);
        }
        return returned;
    }

    // What a creature that knows the recipe can say of a mix before the attempt; false when it does not know what the mix is nearest to.
    public static bool Foresee(in CraftMix request, in MaterialVector ambient, CraftCatalog catalog, RecipeMemory known, in SimulationRules.RulesFrame r,
        out CraftOutcome expected)
    {
        expected = Evaluate(in request, in ambient, catalog, in r);
        if (!expected.Refused && known.Knows(expected.Number)) return true;
        expected = default;
        return false;
    }

    // A flawed unit put into the world stays whole, and is sound from then on, or falls apart: the world keeps no quality.
    public static bool Settle(ItemQuality quality, float roll) => quality.IsSound || roll < ShareOf(quality);

    // One use breaks the unit; uses is how many a sound one lasts on average, 0 for a thing that does not wear.
    public static bool Breaks(float uses, ItemQuality quality, CraftChannel channels, float roll)
    {
        if (!(uses > 0f)) return false;
        float share = Loss(quality.Defect, channels) == CraftChannel.Life ? ShareOf(quality) : 1f;
        return roll * uses * share < 1f;
    }

    // Where the defect hits a thing that has these channels: its own channel, else the life, else the yield.
    public static CraftChannel Loss(int defect, CraftChannel channels)
    {
        if (defect == 0) return CraftChannel.None;
        bool excess = IsExcess(defect);
        CraftChannel own = AxisOf(defect) switch
        {
            MaterialAxis.Hardness => excess ? CraftChannel.Life : CraftChannel.Effect,
            MaterialAxis.Binding => excess ? CraftChannel.Cost : CraftChannel.Life,
            MaterialAxis.Energy => excess ? CraftChannel.Life : CraftChannel.Yield,
            MaterialAxis.Bioactivity => excess ? CraftChannel.Poison : CraftChannel.Yield,
            MaterialAxis.Mass => excess ? CraftChannel.Cost : CraftChannel.Effect,
            _ => CraftChannel.Life,
        };
        if ((channels & own) != 0) return own;
        if ((channels & CraftChannel.Life) != 0) return CraftChannel.Life;
        return (channels & CraftChannel.Yield) != 0 ? CraftChannel.Yield : CraftChannel.None;
    }

    // How ripe the made food is, 0..1, so that its units hold no more energy than the food they were made of. nutrition is what one ripe unit holds.
    public static float RipenessOf(float energy, int units, float nutrition, in SimulationRules.RulesFrame r)
    {
        float low = r.FoodMinNutritionFraction;
        if (!(low < 1f) || !(nutrition * units > 0f)) return 1f;
        return math.saturate((energy / (nutrition * units) - low) / (1f - low));
    }

    // What a unit gives of the heat or the food of a sound one.
    public static float YieldOf(ItemQuality quality, CraftChannel channels)
        => Loss(quality.Defect, channels) == CraftChannel.Yield ? ShareOf(quality) : 1f;

    public static bool Poisons(ItemQuality quality, CraftChannel channels, float roll)
        => Loss(quality.Defect, channels) == CraftChannel.Poison && roll >= ShareOf(quality);
}
