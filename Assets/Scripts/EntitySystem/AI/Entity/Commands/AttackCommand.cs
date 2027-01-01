using Unity.Mathematics;
using TheRavine.EntitySystem.AI.Perception;

public class AttackCommand : EntityCommand
{
    private enum Phase { Approach, Lurk, Dash, Ready, Recover }

    private static readonly EntityModel[] Allies = new EntityModel[16];
    private HuntTarget  _target;
    private Phase       _phase;
    private AttackStyle _style;
    private double _recoverEnd;
    private double _windStart;
    private float  _patience;
    private double _lurkStart;
    private double _lurkEnd;
    private double _lurkSeen;
    private float  _lurkClosest;
    private float2 _chaseGoal;
    private float  _damageShare;
    private float  _trigger;
    private float  _approachDist;
    private float  _approachCredit;
    private bool   _dashed;
    private bool   _ambushed;
    private bool   _closing;
    private bool _waiting;
    private float2 _chaseStart, _chaseAim;
    protected override bool WaitingForRoute => _waiting;

    public AttackCommand(EntityModel model) : base(model) { }

    public override bool CanExecute()
    {
        var tuning = model.Tuning;
        return model.Stats.En >= EnergyBudget(tuning.AttackEnergyCost, tuning.EnergyCostRunning, tuning.RunSpeed,
            model.SpeedMul, model.HuntTargetDistance, in SimulationRules.Frame);
    }

    public static float EnergyBudget(float attackCost, float runCost, float runSpeed, float speedMul, float distance,
        in SimulationRules.RulesFrame r)
    {
        float speed = math.max(runSpeed * speedMul, r.TimingMinSpeed);
        float need  = (attackCost + math.max(distance, 0f) * runCost / speed + r.DashEnergyCost) * r.AttackBudgetMargin;
        return math.max(r.AttackEnergyMin, need);
    }

    protected override float MinRuntime
    {
        get
        {
            var r = SimulationRules.Active;
            float dash = r.DashDistance / math.max(model.Tuning.RunSpeed * r.DashMul * model.Practice.DashReach * model.SpeedMul, r.TimingMinSpeed);
            return r.AttackMoveMaxDuration + dash + 2f * r.DashRecovery;
        }
    }

    protected override EntityCommandStatus OnBegin()
    {
        _waiting = false;
        _target         = model.CachedHuntTarget;
        _damageShare    = 0f;
        _dashed         = false;
        _ambushed       = false;
        _closing        = false;
        _approachCredit = 0f;
        _windStart      = SimulationClock.TimeD;
        _patience       = Patience();
        if (!_target.IsValid)
        {
            model.Colony?.Stats.RecordAttackFailNoTarget();
            return FailCredited();
        }
        if (!CanExecute())
        {
            model.Colony?.Stats.RecordAttackFailLowEnergy();
            return FailCredited();
        }

        var r = SimulationRules.Active;
        _style   = decision.Style < AttackStyle.Count ? decision.Style : AttackStyle.Pursue;
        float t  = math.saturate(decision.Tempo * 0.5f + 0.5f);
        _trigger = r.DashDistance * math.lerp(r.AttackTriggerMinMul, math.max(r.AttackTriggerMaxMul, r.AttackTriggerMinMul), t);

        if (_style == AttackStyle.Ambush && DistanceToTarget() > model.Tuning.AttackRange + _trigger) return Lurk(r);
        return Engage(r);
    }

    protected override EntityCommandStatus OnTick(float dt)
    {
        var r = SimulationRules.Active;

        if (_phase == Phase.Recover)
            return Elapsed(_recoverEnd) ? Complete(r.DamageEventReward * _damageShare + _approachCredit) : EntityCommandStatus.Running;

        if (!_target.IsValid)
        {
            model.Colony?.Stats.RecordAttackFailTargetLost();
            return FailCredited();
        }
        float range = model.Tuning.AttackRange;
        float d     = DistanceToTarget();

        switch (_phase)
        {
            case Phase.Lurk:
                if (d <= range + _trigger)
                {
                    _ambushed = SimulationClock.TimeD - _lurkStart >= r.AmbushMinHold;
                    return Engage(r);
                }
                if (d > model.Tuning.DetectionRadius)
                {
                    model.Colony?.Stats.RecordAttackFailLurkTimeout();
                    return FailCredited();
                }
                if (d < _lurkClosest)
                {
                    _lurkClosest = d;
                    _lurkSeen    = SimulationClock.TimeD;
                }
                else if (SimulationClock.TimeD - _lurkSeen >= r.AmbushMinHold) return Engage(r);
                if (Elapsed(_lurkEnd)) return Complete(_approachCredit);
                return EntityCommandStatus.Running;

            case Phase.Ready:
                if (d > range) return Engage(r);
                return CanRelease(r) ? Strike(r) : Contact(r, d, range);

            case Phase.Approach:
                _approachCredit += math.max(0f, _approachDist - d) * r.ApproachRewardWeight;
                _approachDist    = d;
                if (d <= range || (d <= range + _trigger && CanDash(r))) return Engage(r);
                if (_waiting) return Approach(r);
                if (!TryFinishMove(out var chase, out bool cutChase))
                {
                    if (math.distance(_chaseGoal, _target.Position2D) > r.DashDistance)
                    {
                        StopLeg();
                        return Approach(r);
                    }
                    return EntityCommandStatus.Running;
                }
                if (cutChase || chase.Unavailable) return Interrupted();
                model.Memory?.Outcome(_chaseStart, model.Position2D, _chaseAim, in chase);
                return Approach(r);

            default:
                if (!TryFinishMove(out _, out bool cut)) return d <= range ? Engage(r) : EntityCommandStatus.Running;
                return cut ? Interrupted() : Engage(r);
        }
    }

    private EntityCommandStatus Lurk(SimulationRules r)
    {
        model.Motor.Stop();
        _phase       = Phase.Lurk;
        _lurkStart   = SimulationClock.TimeD;
        _lurkSeen    = _lurkStart;
        _lurkClosest = DistanceToTarget();
        float patience = math.saturate(decision.Duration / math.max(ActionDurationTable.Max((int)EntityAction.Attack), 1e-3f));
        _lurkEnd   = _lurkStart + r.AmbushMaxHold * patience;
        ExtendWatchdog(_lurkEnd);
        return EntityCommandStatus.Running;
    }

    private EntityCommandStatus Engage(SimulationRules r)
    {
        if (_waiting) model.Memory?.Invalidate();
        _waiting = false;
        _closing = false;
        float d     = DistanceToTarget();
        float range = model.Tuning.AttackRange;
        if (d <= range)
        {
            model.Motor.Stop();
            _phase = Phase.Ready;
            return CanRelease(r) ? Strike(r) : Contact(r, d, range);
        }
        return d <= range + _trigger && CanDash(r) ? BeginDash(r) : Approach(r);
    }

    // How long the brain holds this blow, as a share of the curve: the duration it chose between the limits of the act.
    private float Patience()
    {
        float min = ActionDurationTable.Min((int)EntityAction.Attack);
        float max = ActionDurationTable.Max((int)EntityAction.Attack);
        return math.saturate((decision.Duration - min) / math.max(max - min, 1e-3f));
    }

    private float HoldSeconds(SimulationRules r)
        => r.StrikeChargeEnabled ? _patience * r.ChargeOf(_dashed, model.Held.IsWeapon).seconds / model.Practice.ChargeRate : 0f;

    // The blow is held from the start of the attack, on the way as well, as a player can.
    private bool CanRelease(SimulationRules r) => model.AttackReady && Elapsed(_windStart + HoldSeconds(r));

    private EntityCommandStatus Contact(SimulationRules r, float d, float range)
    {
        ExtendWatchdog(math.max(model.AttackReadyTime, _windStart + HoldSeconds(r)));
        if (_style != AttackStyle.Pursue) model.Brace(_style == AttackStyle.Stalk ? Stance.Guard : Stance.Dodge);
        bool far = d > range * r.AttackContactFraction;
        if (_closing)
        {
            if (!far)
            {
                model.Motor.Stop();
                _closing = false;
            }
            else if (TryFinishMove(out _, out _)) _closing = false;
            return EntityCommandStatus.Running;
        }
        if (!far) return EntityCommandStatus.Running;

        _closing = true;
        StartMove(_target.Position, model.Tuning.MoveSpeed, r.AttackMoveMaxDuration, model.Tuning.EnergyCostMoving);
        return EntityCommandStatus.Running;
    }

    private EntityCommandStatus Approach(SimulationRules r)
    {
        if (!_waiting || math.distance(_chaseGoal, _target.Position2D) > r.DashDistance)
            _chaseGoal = _target.Position2D;
        _phase = Phase.Approach;
        _approachDist = DistanceToTarget();
        bool walk     = _style == AttackStyle.Stalk;
        var destination = _target.Position;
        _chaseStart = model.Position2D;
        _waiting = false;
        if (model.Memory != null)
        {
            var result = model.Memory.Route(_chaseStart, _chaseGoal, MoveIntent.ApproachFood, out float2 waypoint, model.IsHungry);
            if (result == SpatialMemory.Result.Searching)
            {
                _waiting = true;
                model.Motor.Stop();
                return EntityCommandStatus.Running;
            }
            if (result == SpatialMemory.Result.Unreachable || model.Memory.Avoid(_chaseStart, waypoint))
            {
                model.Memory.Reject(_chaseGoal);
                return FailCredited();
            }
            destination.x = waypoint.x;
            destination.z = waypoint.y;
        }
        _chaseAim = new float2(destination.x, destination.z);
        StartMove(destination, walk ? model.Tuning.MoveSpeed : model.Tuning.RunSpeed, r.AttackMoveMaxDuration,
            walk ? model.Tuning.EnergyCostMoving : model.Tuning.EnergyCostRunning);
        return EntityCommandStatus.Running;
    }

    private bool CanDash(SimulationRules r)
        => model.Stats.En >= math.max(model.Tuning.AttackEnergyCost, r.AttackEnergyMin) + r.DashEnergyCost;

    private EntityCommandStatus BeginDash(SimulationRules r)
    {
        var stats = model.Stats;
        float enBefore = stats.En;
        stats.En = math.max(0f, stats.En - r.DashEnergyCost);
        model.Ledger.Flows.Dash += enBefore - stats.En;
        _phase  = Phase.Dash;
        _dashed = true;

        float speed = model.Tuning.RunSpeed * r.DashMul * model.Practice.DashReach;
        model.Train(SkillEvent.Dash);
        StartMove(_target.Position, speed, r.DashDistance / math.max(speed * model.SpeedMul, r.TimingMinSpeed) + r.DashRecovery,
            model.Tuning.EnergyCostRunning);
        return EntityCommandStatus.Running;
    }

    private EntityCommandStatus Strike(SimulationRules r)
    {
        var target = _target;
        if (!target.IsValid)
        {
            model.Colony?.Stats.RecordAttackFailTargetLost();
            return FailCredited();
        }

        var stats = model.Stats;
        HeldThing held = model.Held;
        float cost = held.StrikeCost(model.Tuning.AttackEnergyCost);
        if (stats.En < cost)
        {
            model.Colony?.Stats.RecordAttackFailLowEnergy();
            return FailCredited();
        }
        if (!model.TryStartAttackCooldown()) return EntityCommandStatus.Running;

        float energyScale = CombatLaw.EnergyScale(stats, r);
        stats.En -= cost;
        model.Ledger.Flows.Strike += cost;

        float damage = CombatLaw.Damage(model.Tuning.AttackDamage, model.AttackDamageMul, energyScale, _dashed,
            model.CasteMods.GroupBonus, CountAllies(in target, r), r, in held);
        damage *= CombatLaw.ChargeMul(HoldSeconds(r) * model.Practice.ChargeRate, _dashed, held.IsWeapon, r);
        if (model.SinceThreatDisplay < r.SynergyWindow) damage *= r.ThreatenAttackMul;
        if (_ambushed) damage *= r.AmbushDamageMul;
        _ambushed = false;
        _dashed   = false;

        bool landed = false;
        var victim = target.Entity;
        var director = TheRavine.SFX.Audio.WorldSoundDirector.Instance;
        if (director != null && model.Motor != null)
        {
            var req = TheRavine.SFX.Audio.SoundRequest.Create(TheRavine.SFX.Audio.SoundCue.Attack, model.Motor.Position(), math.saturate(energyScale));
            director.Submit(in req);
        }
        if (victim != null)
        {
            BlowResult blow = victim.TakeBlow(damage, model);
            model.NoteVictim(victim);
            landed = blow.Outcome != BlowOutcome.Dodged;
            if (landed) model.Infection?.TryTransmitBite(model, victim);
            damage *= blow.Factor;
        }
        else if (model.Players != null)
        {
            // Taken before the blow: a death may hand the body over to an heir at once.
            var bitten = model.Players.VirologyOf(target.Player);
            BlowResult blow = model.Players.ReportHit(target.Player, damage, model);
            landed = blow.Outcome != BlowOutcome.Dodged;
            if (landed) model.Infection?.TryTransmitBite(model, bitten);
            damage *= blow.Factor;
        }
        if (landed)
        {
            if (HoldSeconds(r) > 0f) model.Train(SkillEvent.Charge);
            if (held.IsWeapon) model.Train(SkillEvent.Tool);
            model.WearHeld(held.BlowBreaks(RavineRandom.RangeFloat() / model.Practice.ToolWear));
        }
        var victimStats = victim != null ? victim.Stats : model.Players?.StatsOf(target.Player);
        bool outside    = victim == null || victim.Colony != model.Colony;
        if (outside && victimStats != null && victimStats.MaxHealth > 0f) _damageShare += damage / victimStats.MaxHealth;
        model.RegisterFitnessEvent(EntityModel.FitnessEvent.DamageDealt, damage);
        model.Colony?.Stats.RecordAttack(victim == null ? ColonyStats.AttackTarget.Player
            : victim.Colony == model.Colony ? ColonyStats.AttackTarget.Own : ColonyStats.AttackTarget.Foreign);

        _phase      = Phase.Recover;
        _recoverEnd = SimulationClock.TimeD + r.DashRecovery;
        model.CommitStance(_recoverEnd);
        model.Motor.Stop();
        return EntityCommandStatus.Running;
    }

    private EntityCommandStatus FailCredited() => Fail(FailureReward + _approachCredit);

    private float DistanceToTarget() => math.distance(model.Position2D, _target.Position2D);

    private int CountAllies(in HuntTarget target, SimulationRules r)
    {
        int found = model.Perception.FindEntitiesInRadius(target.Position, target.Entity ?? model, r.GroupAttackRadius, Allies);
        return CombatLaw.CountAllies(Allies, found, model, r);
    }

    protected override void OnCancel()
    {
        _target  = default;
        _closing = false;
    }
}
