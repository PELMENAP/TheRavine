using System;
using Unity.Mathematics;

using TheRavine.EntityControl;

public enum BodyStackRow : byte
{
    Health,
    Energy,
    Thermal
}

[Serializable]
public struct BodyStackSettings
{
    public float HealthBelow;
    public float EnergyBelow;
    public float StaminaBelow;
    public float HoldSeconds;
    public float ChangeEpsilon;
    public float Hysteresis;
    public float ThermalFullDrain;

    public static BodyStackSettings Default => new()
    {
        HealthBelow = 0.95f,
        EnergyBelow = 0.85f,
        StaminaBelow = 0.98f,
        HoldSeconds = 1.5f,
        ChangeEpsilon = 0.01f,
        Hysteresis = 0.03f,
        ThermalFullDrain = 3f,
    };
}

public struct BodyScalarState
{
    public bool Primed;
    public bool Low;
    public float Anchor;
    public double HoldUntil;
}

public struct BodyStackState
{
    public bool Primed;
    public bool HealthLow;
    public bool EnergyLow;
    public float HealthAnchor;
    public float EnergyAnchor;
    public double HealthHoldUntil;
    public double EnergyHoldUntil;
}

public struct BodyStackOutput
{
    public const int RowCount = 3;

    public byte Mask;
    public float Health;
    public float Energy;
    public float Thermal;
    public float ThermalLine;

    public bool IsEmpty => Mask == 0;

    public bool Has(BodyStackRow row) => (Mask & (1 << (int)row)) != 0;

    public float Line(BodyStackRow row) => row switch
    {
        BodyStackRow.Health => Health,
        BodyStackRow.Energy => Energy,
        _ => ThermalLine,
    };

    public float Number(BodyStackRow row) => row switch
    {
        BodyStackRow.Health => Health,
        BodyStackRow.Energy => Energy,
        _ => Thermal,
    };
}

public static class BodyStackRule
{
    public static BodyStackOutput Evaluate(in BodyReading reading, ref BodyStackState state, double now, in BodyStackSettings settings)
    {
        var output = new BodyStackOutput();
        if (reading == null || reading.Status != BodyReadStatus.Ok)
        {
            state = default;
            return output;
        }

        float health = Sanitize(reading.Health);
        float energy = Sanitize(reading.Energy);
        if (!state.Primed)
        {
            state = new BodyStackState
            {
                Primed = true,
                HealthAnchor = health,
                EnergyAnchor = energy,
                HealthLow = health < settings.HealthBelow,
                EnergyLow = energy < settings.EnergyBelow,
            };
        }

        bool healthShown = Step(health, settings.HealthBelow, ref state.HealthLow, ref state.HealthAnchor, ref state.HealthHoldUntil, now, in settings);
        bool energyShown = Step(energy, settings.EnergyBelow, ref state.EnergyLow, ref state.EnergyAnchor, ref state.EnergyHoldUntil, now, in settings);

        output.Health = health;
        output.Energy = energy;
        if (healthShown) output.Mask |= 1 << (int)BodyStackRow.Health;
        if (energyShown) output.Mask |= 1 << (int)BodyStackRow.Energy;

        if ((AmbientCue.Select(in reading, 0f) & AmbientCues.Cold) != 0)
        {
            output.Mask |= 1 << (int)BodyStackRow.Thermal;
            output.Thermal = DrainOf(in reading);
            output.ThermalLine = math.saturate(output.Thermal / math.max(settings.ThermalFullDrain, 0.01f));
        }
        return output;
    }

    public static bool EvaluateScalar(float rawValue, float below, ref BodyScalarState state, double now, in BodyStackSettings settings, out float value)
    {
        value = Sanitize(rawValue);
        if (!state.Primed)
        {
            state = new BodyScalarState
            {
                Primed = true,
                Anchor = value,
                Low = value < below,
            };
        }
        return Step(value, below, ref state.Low, ref state.Anchor, ref state.HoldUntil, now, in settings);
    }

    private static bool Step(float value, float below, ref bool low, ref float anchor, ref double holdUntil, double now, in BodyStackSettings settings)
    {
        bool wasLow = low;
        if (low)
        {
            if (value >= math.min(1f, below + settings.Hysteresis)) low = false;
        }
        else if (value < below)
        {
            low = true;
        }

        if (wasLow && !low) holdUntil = math.max(holdUntil, now + settings.HoldSeconds);
        if (math.abs(value - anchor) > settings.ChangeEpsilon)
        {
            anchor = value;
            holdUntil = now + settings.HoldSeconds;
        }
        return low || now < holdUntil;
    }

    private static float DrainOf(in BodyReading reading)
    {
        int count = Math.Min(reading.Count, reading.Rows.Length);
        for (int i = 0; i < count; i++)
        {
            ref readonly Reason row = ref reading.Rows[i];
            if (row.Kind == ReasonKind.ColdDrain) return row.Value;
        }
        return 0f;
    }

    private static float Sanitize(float value) => math.isfinite(value) ? math.saturate(value) : 0f;
}
