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
    public void ApplyUtilityPrior(ReadOnlySpan<float> prior)
    {
        if (!_cycleActive || prior.Length < PlanCatalog.Count) return;
        PlanBias.UtilityPrior(Brain.Context.CoordAdvice, prior, in SimulationRules.Frame);
    }

    public void ApplyInstinct(in InstinctOutput output)
    {
        InstinctLatches = output.Latches;
        if (!_cycleActive) return;

        if (output.StartleStress > 0f) AddStress(output.StartleStress * (1f - _familiarity) * _casteMods.Fear);

        StepWill(in output);
        if (output.Contest != 0 && TryAskBrain(in output)) return;

        if (output.Interrupt != 0 || output.Reflex != InstinctBits.NoReflex)
            _plan.Interrupt(output.Reflex != InstinctBits.NoReflex ? InterruptCause.Reflex : InterruptCause.Urgent);
        if (output.Reflex == InstinctBits.NoReflex)
        {
            TrySummit();
            return;
        }

        var reflex = ReflexCommand(in output);
        TryStartCommand(reflex.Action, in reflex, CommandSource.Instinct);
    }

    private BrainDecision ReflexCommand(in InstinctOutput output)
    {
        int action = output.Reflex;
        float2 heading = float2.zero;
        var nest = Nest;
        if ((output.Mask & InstinctBits.Sick) != 0 && nest != null)
            heading = math.normalizesafe(Position2D - nest.Position, new float2(0f, 1f));
        return new BrainDecision(action, 0, 0, Brain.CurrentGoal, _cycleNow,
            ActionDurationTable.Max(action), in heading, direction: output.Direction);
    }

    private void TrySummit()
    {
        ref readonly var r = ref SimulationRules.Frame;
        if (Virology == null || Virology.Modifiers.Summit < r.SummitThreshold) return;
        if (Stats.Hp / Stats.MaxHealth >= r.SummitHpFraction || !_lastTerrain.IsValid) return;
        if (_runner.IsRunning && _runner.CurrentSource == CommandSource.Instinct) return;

        float2 uphill = math.normalizesafe(new float2(_lastTerrain.GradX, _lastTerrain.GradZ));
        if (math.lengthsq(uphill) < 1e-6f) return;

        _plan.Interrupt(InterruptCause.Other);
        int action = (int)EntityAction.MoveTo;
        var climb = new BrainDecision(action, 0, 0, Brain.CurrentGoal, _cycleNow,
            ActionDurationTable.Max(action), in uphill, direction: (byte)DirectionKind.None);
        TryStartCommand(action, in climb, CommandSource.Instinct);
    }

    public bool TryStartCommand(int action, in BrainDecision decision, CommandSource source)
    {
        var cmd = (uint)action < (uint)_commands.Length ? _commands[action] : null;
        if (cmd == null) return false;

        if (!cmd.CanExecute(in decision))
        {
            float penalty = SimulationRules.Frame.InfeasibleActionHealthPenalty;
            if (source == CommandSource.Brain && penalty > 0f) Stats.Hp -= penalty;
            return false;
        }

        SetLastAction(action);
        _runner.Start(cmd, in decision, source);
        return true;
    }

    public void OnCommandFinished(CommandSource source, EntityCommandStatus status, float reward, int action)
    {
        SettleDen(action, status);
        if (action == (int)EntityAction.Eat)
        {
            if (status == EntityCommandStatus.Failed) _eatFailed = true;
            else if (status == EntityCommandStatus.Completed) _eatFailed = false;
        }
        if (source == CommandSource.Instinct)
        {
            SettleYield(reward);
            return;
        }
        _plan.OnStepFinished(status, reward, action);
    }

    public void OnPlanEnded(PlanKind plan, float total, bool achieved)
    {
        if (plan >= PlanKind.Count) return;
        ref readonly var r = ref SimulationRules.Frame;
        float a = r.PlanRewardEmaAlpha;
        _planRewardEma[(int)plan] = math.lerp(_planRewardEma[(int)plan], total, a);
        _dopamine = math.lerp(_dopamine, math.tanh(total), a);

        if (!CasteFixed || IsJuvenile || IsWild || _thresholds == null) return;
        if (r.PlanCasteDomain[(int)plan] != (int)Caste) return;
        _thresholds.Reinforce(ManagerIndex, Caste, achieved, Brain.Context.CoordMLP.Params.CasteLearnMul);
    }

    private EquipmentLoadout _equipment = EquipmentLoadout.Neutral;
    public ref readonly EquipmentLoadout Equipment => ref _equipment;
    public void SetEquipment(in EquipmentLoadout loadout) => _equipment = loadout;

    public void TakeDamage(float amount, EntityModel source, DeathCause cause = DeathCause.Killed) => Harm(amount, cause, source, null);

    private float Harm(float amount, DeathCause cause, EntityModel source, PlayerBody striker)
    {
        if (amount <= 0f || Stats == null || Stats.IsDisposed) return 0f;
        ref readonly var r = ref SimulationRules.Frame;

        if (cause == DeathCause.Burn || cause == DeathCause.Lightning || cause == DeathCause.Wind)
        {
            amount *= Practice.HazardResist;
            _practiceTime.Hazard(this);
        }
        if (IsAtNest && LastAction == EntityAction.Rest) amount *= r.NestRestDamageMul;
        amount = CreatureCore.MitigateDamage(amount * _casteMods.DamageTaken, _equipment.DamageMul);
        if (_dormant)
        {
            _dormant = false;
            _dormantBlockUntil = SimulationClock.TimeD + r.HibernateWakeCooldown;
        }
        if (source != null || striker != null)
        {
            Points?.MarkNegative(Position2D, r.NegativePoiHit);
            Memory?.NoteDanger(Position2D, 1f);
        }
        Mortality?.NoteHarm(cause, Stats.Hp - amount);
        Stats.Hp -= amount;
        _grid?.NoteHp(this, Stats.Hp, Stats.MaxHealth);
        if (striker != null || (source != null && !ReferenceEquals(source, this))) NoteAggressor(source, striker, amount);
        if (Stats.Hp > 0f) MarkTickDue();
        SubmitDamageCue(cause, Motor != null ? Motor.Position() : new Vector3(Position2D.x, 0f, Position2D.y), amount, Stats.MaxHealth);

        var nest = Nest;
        if (nest == null) return amount;
        ColonyMarks.Harm(nest, Position2D, amount, Stats.MaxHealth, IsAtNest, in r);

        double now = SimulationClock.TimeD;
        if (now - _lastAlarmCry < r.AlarmCryCooldown || IsDisposed || Stats.Hp <= 0f) return amount;
        _lastAlarmCry = now;
        var cry = MakeUtterance(Utterance.Repeat(r.AlarmCryToken), (byte)SimulationRules.SpeechLen, Utterance.FlagReflex);
        Emit(in cry);
        nest.RaiseAlarm(r.AlarmCryAmount);
        return amount;
    }

    // Shared damage cue for creatures and the player; routed through SoundDedupe and VoiceBudget.
    public static void SubmitDamageCue(DeathCause cause, Vector3 position, float amount, float maxHealth)
    {
        var director = TheRavine.SFX.Audio.WorldSoundDirector.Instance;
        if (director == null || !director.HasListener || amount <= 0f) return;

        var cue = cause switch
        {
            DeathCause.Burn => TheRavine.SFX.Audio.SoundCue.Burn,
            DeathCause.Wind => TheRavine.SFX.Audio.SoundCue.WindHit,
            DeathCause.Lightning => TheRavine.SFX.Audio.SoundCue.LightningHit,
            _ => TheRavine.SFX.Audio.SoundCue.Damage
        };
        float intensity = maxHealth > 0f ? math.clamp(amount / (maxHealth * 0.25f), 0.2f, 1f) : 0.6f;
        var request = TheRavine.SFX.Audio.SoundRequest.Create(cue, position, intensity);
        director.Submit(in request);
    }

    public void ReportHazard(float2 source, float intensity)
    {
        if (!(intensity > 0f) || IsDisposed || IsDeathPending || Stats == null || Stats.IsDisposed) return;
        ref readonly var r = ref SimulationRules.Frame;

        _hazardSource   = source;
        _hazardUntil    = SimulationClock.TimeD + r.WarnWindow;
        _threatSource   = source;
        _threatResolved = true;
        AddStress(r.FireStress * intensity);
        float2 here = Position2D;
        Points?.MarkNegative(here, r.NegativePoiHit * intensity);
        Memory?.NoteDanger(here, intensity);
        ColonyMarks.Hazard(Nest, here, intensity, in r);
        MarkTickDue();
    }

    public event Action<EntityModel> OnUrgentTick;
    public int TickSlot = -1;
    private bool   _urgentQueued;
    private double _nextUrgentTime;

    public void MarkTickDue()
    {
        if (_urgentQueued || IsDisposed || IsDeathPending) return;
        double now = SimulationClock.TimeD;
        if (now < _nextUrgentTime) return;
        _nextUrgentTime = now + SimulationRules.Frame.StartleCooldown;
        _urgentQueued   = true;
        OnUrgentTick?.Invoke(this);
    }

    public void ClearTickDue() => _urgentQueued = false;

    public Utterance MakeUtterance(ushort tokens, byte len, byte flags = 0)
        => new Utterance
        {
            Tokens   = tokens,
            Len      = len,
            Loudness = (byte)SimulationRules.Frame.SpeechLoudness,
            Context  = SpeechContext(),
            Flags    = (byte)(flags | (_voice << Utterance.VoiceShift)),
            Speaker  = ManagerIndex,
            Pos      = Position2D,
            Time     = SimulationClock.Time,
        };

    public byte SpeechContext()
    {
        var hints = PlanHints;
        int bits = 0;
        if ((hints & PlanHint.Threat) != 0)        bits |= 1 << 0;
        if ((hints & PlanHint.FoodVisible) != 0)   bits |= 1 << 1;
        if ((hints & PlanHint.Carrying) != 0)      bits |= 1 << 2;
        if (_sick)                                 bits |= 1 << 3;
        if ((hints & PlanHint.AtNest) != 0)        bits |= 1 << 4;
        if ((hints & PlanHint.CanReproduce) != 0)  bits |= 1 << 5;
        return (byte)bits;
    }

    private int _voice;
    private BrainDecision _speechDecision;
    private double _speechReadyTime;

    public void NoteSpeechDecision(in BrainDecision decision) => _speechDecision = decision;

    public void CreditSpeech(float reward)
    {
        if (_speechDecision.IsValid && Brain.TryAddReward(reward, in _speechDecision)) return;
        AddExtrinsicReward(reward);
    }

    private int _lastStartedAction = -1;

    public void NoteCommandStart(int action)
    {
        _speechBus?.RecordListen(ColonyIndex, Speech.HasLoudest, action);
        if (Speech.HasLoudest)
        {
            var heard = Speech.Loudest;
            SpeechMetrics.RecordHeard(in heard, action, ColonyIndex);
        }
        int goal = (int)Brain.Context.CurrentGoal;
        _descriptors?.NoteAction(ManagerIndex, action, goal);
        Colony?.Stats.RecordHabit(_lastStartedAction, action, goal, _headDayPhase);
        _lastStartedAction = action;
        _motifs?.NoteAction(ManagerIndex, action, SpeechContext());
    }

    public bool TryStartSpeechCooldown() => SpeechBus.TryStartCooldown(ref _speechReadyTime);

    public void Emit(in Utterance utterance)
    {
        Speech.SetOwn(in utterance);
        _speechBus?.Emit(in utterance);
        SpeechMetrics.RecordEmission(in utterance, ColonyIndex);
        _descriptors?.NoteSpeech(ManagerIndex);
        PropagateWarn();
    }

    private void PropagateWarn()
    {
        if (Perception == null || !_threatResolved || !HasDirectThreat) return;

        ref readonly var r = ref SimulationRules.Frame;
        float2 source = _threatSource;
        double until = SimulationClock.TimeD + r.WarnWindow;

        int found = Perception.FindEntitiesInRadius(Motor.Position(), this, r.SpeechRadius, Neighbors);
        for (int i = 0; i < found; i++)
        {
            var e = Neighbors[i];
            Neighbors[i] = null;
            if (e == null || e.IsDisposed || e.IsDeathPending) continue;
            if (e.Colony == Colony) e.Warn(until, source);
        }
    }
}
