using UnityEngine;
using TheRavine.EntityControl;
using System;
using Unity.Mathematics;

using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.EntityControl.Virology;

public partial class EntityModel
{
    public void DepositTrail()
    {
        var nest = Nest;
        if (nest == null || _trail == null) return;
        ref readonly var r = ref SimulationRules.Frame;
        int cap = _trail.Length;
        for (int i = 0; i < _trailCount; i++)
            ColonyMarks.Trail(nest, _trail[(_trailHead - 1 - i + cap) % cap], in r);
        _trailCount = 0;
    }

    public bool PostTask()
    {
        var colony = Colony;
        if (colony == null || colony.IsWild) return false;
        ref readonly var r = ref SimulationRules.Frame;
        float2 at = Position2D;
        if (SensesThreat) return ColonyMarks.TryWarn(colony, at, ref _nextTaskPost, SimulationClock.TimeD, in r);
        var kind = ColonyTaskBoard.NeedKindAt(colony, _warmth, at, in r);
        return ColonyTaskBoard.TryPost(colony, kind, at, _warmth, ref _nextTaskPost, SimulationClock.TimeD, in r);
    }

    // Food taken from a caravan in reach, by the law of a nest raid.
    public float BiteCaravan()
    {
        if (_economy == null) return 0f;
        var colony = Colony;
        return _economy.Caravans.Bite(Position2D, colony != null ? colony.ColonyId : -1, EntityId, SimulationRules.Frame.NestRaidPortion);
    }

    // The need a delivery answers, read before the delivery changes it; 0 while no bounty could pay.
    public float BountyNeed(TaskKind kind)
    {
        var colony = Colony;
        if (_economy == null || _economy.Bounties.Count == 0 || colony == null || colony.IsWild) return 0f;
        ref readonly var r = ref SimulationRules.Frame;
        ColonyTaskBoard.ReadNeed(colony, _warmth, Position2D, in r, out float warmth, out float storage);
        return ColonyTaskBoard.Need(kind, warmth, storage, in r);
    }

    // The brain reward of a finished delivery of so much energy: for the task mark and for the bounty that paid it.
    public float CompleteTask(TaskKind kind, float delivered, float need)
    {
        var colony = Colony;
        if (colony == null || colony.IsWild) return 0f;
        float reward = colony.Tasks.Complete(kind, Position2D, SimulationClock.TimeD, in SimulationRules.Frame);
        if (need > 0f)
        {
            long pay = _economy.Bounties.Pay(colony.ColonyId, kind, EntityId, delivered, need, SimulationClock.TimeD);
            if (pay > 0) reward += _economy.Bounties.Reward(pay);
        }
        return reward;
    }

    public void ShareMemoryWithColony()
    {
        var colony = Colony;
        if (colony == null) return;
        for (int i = 0; i < Points.Count; i++)
        {
            ref readonly var p = ref Points.At(i);
            colony.Pois.Offer(p.Position, p.EnergyEma, 0f);
        }
    }

    private void SampleTrail(in float2 self, double now, in SimulationRules.RulesFrame r)
    {
        if (_trail == null || now < _nextTrailSample) return;
        _nextTrailSample = now + r.TrailSampleInterval;
        _trail[_trailHead] = self;
        _trailHead = (_trailHead + 1) % _trail.Length;
        if (_trailCount < _trail.Length) _trailCount++;
    }

    public EntityModel FindNearbyJuvenile(float radius)
    {
        int found = Perception.FindEntitiesInRadius(Motor.Position(), this, radius, ForeignScratch);
        EntityModel best = null;
        float bestFill = float.MaxValue;
        for (int i = 0; i < found; i++)
        {
            var e = ForeignScratch[i];
            ForeignScratch[i] = null;
            if (e == null || e.Colony != Colony || !e.IsJuvenile) continue;
            float fill = e.Digestion.Fill;
            if (fill >= bestFill) continue;
            bestFill = fill;
            best     = e;
        }
        return best;
    }

    // The home store as a goal from anywhere: the portion rule and the juvenile reserve of ComputeNestFood, without standing in the nest.
    // Whether a juvenile is near cannot be known from afar without a scan, so a store under the reserve counts only while the colony has no juveniles.
    private bool ComputeStoredFood(NestState nest, in SimulationRules.RulesFrame r)
    {
        if (nest == null || IsWild) return false;
        float storage = nest.Storage;
        if (storage < r.NestEatPortion * r.NestFoodMinPortionFraction) return false;
        if (storage >= r.NestJuvenileReserve || IsJuvenile || Caste == Caste.Nurse) return true;
        var colony = Colony;
        return colony == null || colony.JuvenileCount == 0;
    }

    private bool ComputeNestFood(NestState nest, in SimulationRules.RulesFrame r)
    {
        if (nest == null || !IsAtNest) return false;
        float storage = nest.Storage;
        if (storage < r.NestEatPortion * r.NestFoodMinPortionFraction) return false;
        if (storage >= r.NestJuvenileReserve || IsJuvenile || Caste == Caste.Nurse) return true;
        var colony = Colony;
        if (colony == null || colony.JuvenileCount == 0) return true;
        return FindNearbyJuvenile(nest.Radius) == null;
    }

    private bool ResolveThreatSource(in float2 self, float localDanger, in SimulationRules.RulesFrame r, out float2 source)
    {
        var attacker = RecentAttacker;
        if (attacker != null)
        {
            source = attacker.Position2D;
            return true;
        }

        var striker = RecentStriker;
        if (striker != null)
        {
            source = PlaceOf(striker);
            return true;
        }

        if (SimulationClock.TimeD < _hazardUntil)
        {
            source = _hazardSource;
            return true;
        }

        if (ThreateningStranger(out source)) return true;

        if (IsWarned)
        {
            source = _warnSource;
            return true;
        }

        source = default;
        var nest = Nest;
        if (nest == null || localDanger <= r.ThreatMinDanger) return false;

        float radius = Tuning.DetectionRadius * r.FleeDistanceMul;
        float spread = nest.SampleDirection(self, radius, r.WanderGradientSamples, 0f, 0f, -1f, out float2 toDanger);
        if (spread <= r.WanderGradientMin) return false;
        source = self + toDanger * radius;
        return true;
    }

    private bool ThreateningStranger(out float2 source)
    {
        var foreign = ValidForeign;
        float calm = SimulationRules.Frame.FamiliarityCalm;
        bool foreignScares = foreign != null && _foreignFamiliarity <= calm;
        bool playerScares  = _playerValid && _playerFamiliarity <= calm;
        if (foreignScares && (!playerScares || _nearestForeignDistance <= _playerDistance))
        {
            source = foreign.Position2D;
            return true;
        }
        if (playerScares)
        {
            source = _playerPos;
            return true;
        }
        source = default;
        return false;
    }

    // The colony whose players are neither prey nor a threat, by the law of PlayerFight.IsPrey.
    private ColonyState KinSpared
        => Colony == null || Colony.IsWild || (SimulationRules.Frame.FrenzyTargetsOwnColony && IsFrenzied) ? null : Colony;

    private float MeetStranger(StatsComponent stranger, float distance, float detect, double now, float dt, in SimulationRules.RulesFrame r)
        => _strangers.Meet(stranger, now, dt, FamiliarityMath.Pace(distance, detect, r.FamiliarityNearMul) * Practice.FamiliarityRate, in r);

    // A stranger known well enough is no prey for a sated civil creature; hunger and a blow end the truce.
    private bool InTruce(float familiarity)
    {
        ref readonly var r = ref SimulationRules.Frame;
        return r.FamiliarityTruce && familiarity > r.FamiliarityCalm && !IsWild && !IsHungry && !IsFrenzied;
    }

    public void NoteGift(StatsComponent giver)
    {
        if (giver == null || !ReferenceEquals(giver, _harmKey)) return;
        _familiarity = _strangers.Gift(giver, SimulationClock.TimeD, in SimulationRules.Frame);
    }

    public void BreakFamiliarity(StatsComponent harmer)
    {
        if (harmer == null) return;
        _strangers.Break(harmer, SimulationClock.TimeD, in SimulationRules.Frame, Practice.FamiliarityRate);
        if (ReferenceEquals(harmer, _harmKey)) _familiarity = 0f;
    }

    private void NotifyKinOfHarm(StatsComponent harmer)
    {
        if (Perception == null) return;
        int found = Perception.FindEntitiesInRadius(Motor.Position(), this, Tuning.DetectionRadius, Neighbors);
        for (int i = 0; i < found; i++)
        {
            var e = Neighbors[i];
            Neighbors[i] = null;
            if (e == null || e.IsDisposed || e.IsDeathPending || e.Colony != Colony) continue;
            e.BreakFamiliarity(harmer);
        }
    }

    private void ReadForeignVitals(StatsComponent playerStats, VirologyComponent playerVirology,
        out float hp, out float energy, out float viral, out StatsComponent source)
    {
        StatsComponent    stats    = null;
        VirologyComponent virology = null;
        var foreign = ValidForeign;
        _foreignSourceModel = null;
        if (foreign != null && (!_playerValid || _nearestForeignDistance <= _playerDistance))
        {
            stats    = foreign.Stats;
            virology = foreign.Virology;
            _foreignSourceModel = foreign;
        }
        else if (_playerValid)
        {
            stats    = playerStats;
            virology = playerVirology;
        }
        CreatureCore.ReadVitals(stats, virology, out hp, out energy, out viral);
        source = stats;
    }

    private static int CountAndRelease(int found)
    {
        for (int i = 0; i < found; i++) Neighbors[i] = null;
        return found;
    }

    public int RecruitNearby(float2 target, int count, float radius)
    {
        if (count <= 0 || Perception == null) return 0;
        double until = SimulationClock.TimeD + SimulationRules.Frame.RecruitWindow;
        int found = Perception.FindEntitiesInRadius(Motor.Position(), this, radius, Neighbors);
        int n = 0;
        for (int i = 0; i < found; i++)
        {
            var e = Neighbors[i];
            Neighbors[i] = null;
            if (n >= count || e == null || e.Colony != Colony || e.IsDisposed || e.IsDeathPending) continue;
            if (e.IsJuvenile || e.IsHungry || e.IsRecruited || e.IsCommandRunning || e.Plan.IsActive) continue;
            e.Recruit(target, until);
            n++;
        }
        return n;
    }

    public EntityModel FindHungriestKin(float radius)
    {
        int found = Perception.FindEntitiesInRadius(Motor.Position(), this, radius, Neighbors);
        EntityModel best = null;
        float bestEnergy = float.MaxValue;
        for (int i = 0; i < found; i++)
        {
            var e = Neighbors[i];
            Neighbors[i] = null;
            if (e == null || e.Colony != Colony || e.IsDisposed || e.IsDeathPending) continue;
            float en = e.EffectiveEnergyNorm;
            if (en >= bestEnergy) continue;
            bestEnergy = en;
            best = e;
        }
        return best;
    }

    public EntityModel FindMostStressedKin(float radius, float minStress, float cooldown, float tieEpsilon)
    {
        var log = _helpLog;
        float now = SimulationClock.Time;
        float tau = SimulationRules.Active.HelpBalanceTau;
        int found = Perception.FindEntitiesInRadius(Motor.Position(), this, radius, Neighbors);
        EntityModel best = null;
        float bestStress = 0f, bestBalance = 0f;
        for (int i = 0; i < found; i++)
        {
            var e = Neighbors[i];
            Neighbors[i] = null;
            if (e == null || e.Colony != Colony || e.IsDisposed || e.IsDeathPending) continue;
            float stress = e.Stress;
            if (stress < minStress) continue;
            float balance = 0f;
            if (log != null && ManagerIndex >= 0)
            {
                if (!log.ComfortReady(ManagerIndex, e.EntityId, now, cooldown)) continue;
                balance = log.Balance(ManagerIndex, e.EntityId, now, tau);
            }
            if (best == null || stress > bestStress + tieEpsilon || (stress >= bestStress - tieEpsilon && balance > bestBalance))
            {
                best = e;
                bestStress = stress;
                bestBalance = balance;
            }
        }
        return best;
    }

    public EntityModel FindSickestKin(float radius, float minLoad)
    {
        int found = Perception.FindEntitiesInRadius(Motor.Position(), this, radius, Neighbors);
        EntityModel best = null;
        float bestLoad = minLoad;
        for (int i = 0; i < found; i++)
        {
            var e = Neighbors[i];
            Neighbors[i] = null;
            if (e == null || e.Colony != Colony || e.IsDisposed || e.IsDeathPending || e.Virology == null) continue;
            e.Virology.TryGetViralInputs(out float load, out _, out _);
            if (load < bestLoad) continue;
            bestLoad = load;
            best = e;
        }
        return best;
    }
}

public static class FamiliarityMath
{
    public static float Grow(float value, float dt, float tau)
        => value + (1f - value) * (1f - math.exp(-math.max(dt, 0f) / math.max(tau, 1e-3f)));

    // A stranger at arm's length is learned nearMul times as fast as one at the edge of sight.
    public static float Pace(float distance, float sight, float nearMul)
        => math.lerp(math.max(nearMul, 1f), 1f, math.saturate(distance / math.max(sight, 1e-3f)));

    public static float Fade(float value, float seconds, float tau)
        => seconds > 0f ? value * math.exp(-seconds / math.max(tau, 1e-3f)) : value;

    public static float Gift(float value, float gift) => math.saturate(value + gift);
}
