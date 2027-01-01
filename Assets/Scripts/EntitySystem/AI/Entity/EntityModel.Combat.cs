using Unity.Mathematics;
using TheRavine.EntityControl;
using TheRavine.Extensions;

public partial class EntityModel
{
    private CombatStance _stance;
    private PlayerBody   _striker;
    private double       _strikerTime = double.NegativeInfinity;
    private double       _struckTime  = double.NegativeInfinity;

    // The player that struck this body lately.
    private PlayerBody RecentStriker
        => _striker != null && _striker.IsAvailable && SimulationClock.TimeD - _strikerTime < SimulationRules.Frame.WarnWindow ? _striker : null;

    private static float2 PlaceOf(PlayerBody body) => new(body.Position.x, body.Position.z);

    // Only a body that is being struck pays for a stance.
    public void Brace(Stance kind)
    {
        ref readonly var r = ref SimulationRules.Frame;
        double now = SimulationClock.TimeD;
        if (!r.AgentStancesEnabled || now - _struckTime >= r.WarnWindow) return;
        if (_stance.TryRaise(kind, Stats, now, in r, out float cost, Practice.GuardCost))
        {
            Ledger.Flows.Strike += cost;
            Train(kind == Stance.Guard ? SkillEvent.Guard : SkillEvent.Dodge);
        }
    }

    public void CommitStance(double recovered) => _stance.Commit(recovered);

    public BlowResult TakeBlow(float amount, EntityModel source) => TakeBlow(amount, source, null);

    public BlowResult TakeBlow(float amount, PlayerBody striker) => TakeBlow(amount, null, striker);

    private BlowResult TakeBlow(float amount, EntityModel source, PlayerBody striker)
    {
        if (!(amount > 0f) || Stats == null || Stats.IsDisposed) return default;
        BlowResult blow = _stance.Meet(amount, SimulationClock.TimeD, RavineRandom.RangeFloat(), in SimulationRules.Frame, Practice.DodgeChance);
        if (blow.Outcome != BlowOutcome.Dodged)
        {
            float2 pushDir = Position2D - (source != null ? source.Position2D : PlaceOf(striker));
            BlowResult result = blow.WithDamage(Harm(blow.Damage, DeathCause.Killed, source, striker));
            if (result.Factor > 0f && Stats != null && !Stats.IsDisposed)
            {
                Train(SkillEvent.Impact);
                Motor?.ApplyKnockback(pushDir, SimulationRules.Frame.BlowKnockbackSpeed * result.Factor * Practice.KnockbackTaken, SimulationRules.Frame.BlowKnockbackSeconds);
            }
            return result;
        }

        NoteAggressor(source, striker, 0f);
        MarkTickDue();
        return blow;
    }

    private void NoteAggressor(EntityModel source, PlayerBody striker, float amount)
    {
        double now = SimulationClock.TimeD;
        _struckTime     = now;
        _threatResolved = true;
        if (source != null)
        {
            _lastAttacker   = source;
            _lastAttackTime = now;
            _threatSource   = source.Position2D;
        }
        else
        {
            _striker      = striker;
            _strikerTime  = now;
            _threatSource = PlaceOf(striker);
        }

        ColonyState from = source != null ? source.Colony : striker.Colony;
        if (from == Colony && (source != null || from != null)) return;
        StatsComponent harmer = source != null ? source.Stats : striker.Stats;
        BreakFamiliarity(harmer);
        NotifyKinOfHarm(harmer);
        Colony?.RaisePressure(amount / math.max(Stats.MaxHealth, 1e-3f) * SimulationRules.Frame.PressureFromDamage);
    }
}
