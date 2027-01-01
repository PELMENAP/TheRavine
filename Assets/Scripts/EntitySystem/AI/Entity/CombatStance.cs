using Unity.Mathematics;

public enum Stance : byte
{
    None,
    Guard,
    Dodge,
}

public enum BlowOutcome : byte
{
    Hit,
    Blocked,
    Dodged,
    Caught,
}

public readonly struct BlowResult
{
    public readonly float Damage;
    // The share of the blow that the stance let through.
    public readonly float Factor;
    public readonly BlowOutcome Outcome;

    public BlowResult(float damage, float factor, BlowOutcome outcome)
    {
        Damage  = damage;
        Factor  = factor;
        Outcome = outcome;
    }

    public BlowResult WithDamage(float damage) => new(damage, Factor, Outcome);
}

// How a body meets a blow. A guard holds for its whole time, a dodge is spent on the first blow; a strike lowers both.
public struct CombatStance
{
    private Stance _kind;
    private double _until;
    private double _readyAt;

    public Stance UpAt(double now) => now < _until ? _kind : Stance.None;

    public bool ReadyAt(double now) => now >= _readyAt;

    public float WaitAt(double now) => (float)math.max(_readyAt - now, 0d);

    public static float Cost(Stance kind, in SimulationRules.RulesFrame r)
        => kind == Stance.Guard ? r.GuardEnergyCost : kind == Stance.Dodge ? r.DodgeEnergyCost : 0f;

    public static float Seconds(Stance kind, in SimulationRules.RulesFrame r)
        => kind == Stance.Guard ? r.GuardSeconds : kind == Stance.Dodge ? r.DodgeSeconds : 0f;

    public bool TryRaise(Stance kind, StatsComponent stats, double now, in SimulationRules.RulesFrame r, out float cost, float guardCost = 1f)
    {
        cost = Cost(kind, in r) * (kind == Stance.Guard ? guardCost : 1f);
        if (kind == Stance.None || !ReadyAt(now) || stats.En < cost) return false;
        stats.En -= cost;
        _kind    = kind;
        _until   = now + Seconds(kind, in r);
        _readyAt = now + r.StanceCooldown;
        return true;
    }

    // A strike opens the body until it has recovered.
    public void Commit(double recovered)
    {
        _until   = 0d;
        _readyAt = math.max(_readyAt, recovered);
    }

    public BlowResult Meet(float amount, double now, float roll, in SimulationRules.RulesFrame r, float dodge = 1f)
    {
        switch (UpAt(now))
        {
            case Stance.Guard:
                return new BlowResult(amount * r.GuardDamageMul, r.GuardDamageMul, BlowOutcome.Blocked);
            case Stance.Dodge:
                _until = 0d;
                float chance = r.DodgeChance * dodge / (1f + r.DodgeChance * (dodge - 1f));
                float fail = 1f + (r.DodgeFailMul - 1f) / dodge;
                return roll < math.min(r.SkillChanceCap, chance)
                    ? new BlowResult(0f, 0f, BlowOutcome.Dodged)
                    : new BlowResult(amount * fail, fail, BlowOutcome.Caught);
            default:
                return new BlowResult(amount, 1f, BlowOutcome.Hit);
        }
    }
}
