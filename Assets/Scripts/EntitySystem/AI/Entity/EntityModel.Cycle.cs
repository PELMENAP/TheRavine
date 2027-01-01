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
    private SurveyInput _surveyInput;
    private bool   _surveyPending;
    private double _headNowD;
    private float  _headDt;
    private float  _headDayPhase;
    private bool   _headNight;
    private float  _headDetect;

    public ref readonly SurveyInput SurveyQuery => ref _surveyInput;
    public bool SurveyPending => _surveyPending;

    private bool IsAliveForTick()
        => !IsDeathPending && !IsDisposed && !Stats.IsDisposed && Stats.Hp > 0f;

    public void SubmitDecision(bool allowDecision)
    {
        if (!_cycleActive) return;
        var ctx = Brain.Context;
        ctx.NoveltyIndex = ManagerIndex;
        PlanBias.Combine(ctx.CoordBias, ctx.CoordOwn, ctx.CoordAdvice, ctx.HintWeight(in SimulationRules.Frame));
        Brain.EnqueueDecision(LastInput, _cycleNow, _cycleDt, allowDecision);
    }

    public bool BeginCycle()
    {
        _cycleActive   = false;
        _surveyPending = false;

        if (IsDisposed || IsDeathPending) return false;
        if (!_isActive.Value) return false;
        if (Stats.IsDisposed || Stats.Hp <= 0f) return false;

        RefreshSkillTuning();
        Stats.Open();
        bool ok = RunCycleHead();
        Stats.Commit();
        _surveyPending = ok;
        return ok;
    }

    public bool ContinueCycle(in SurveyOutput survey)
    {
        _surveyPending = false;

        if (!IsAliveForTick()) return false;

        Stats.Open();
        bool ok = RunCycleTail(in survey);
        Stats.Commit();
        return ok;
    }

    private static float2 NoisyDirection(float2 dir, float magnitude)
    {
        if (magnitude <= 0f || math.lengthsq(dir) <= 0f) return dir;
        math.sincos(RavineRandom.RangeFloat(0f, 2f * math.PI), out float s, out float c);
        return math.normalizesafe(dir + new float2(c, s) * magnitude);
    }

    private void UpdateDormancy(double now, in SimulationRules.RulesFrame rules)
    {
        bool hpOk = Stats.Hp >= Stats.MaxHealth * rules.HibernateWakeHpFraction;
        if (_dormant)
        {
            if (!_winter || !hpOk) _dormant = false;
            return;
        }

        if (!_winter || !IsAtNest || IsHungry || !hpOk || now < _dormantBlockUntil) return;
        if (Stats.En < Stats.MaxEnergy * rules.HibernateEnterEnergy) return;

        _plan.Interrupt(InterruptCause.Other);
        _runner.Interrupt();
        _dormant = true;
    }

    private bool RunCycleHead()
    {
        ref readonly var rules = ref SimulationRules.Frame;

        double nowD = SimulationClock.TimeD;
        float  dt   = (float)(nowD - _lastCycleTime);
        _lastCycleTime = nowD;
        if (dt <= 0f) dt = rules.CycleFallbackDt;
        if (dt > rules.MaxCycleDt) dt = rules.MaxCycleDt;
        float now = (float)nowD;

        TimeAlive += dt;
        SyncCount();
        UpdateSenescence(in rules);
        if (CreatureCore.CheckAgeDeath(TimeAlive, MaxAge, Stats, Mortality)) return false;
        UpdateHeading();
        float stressTau = IsAtNest ? rules.StressTau / math.max(rules.StressNestRecoveryMul, 1f) : rules.StressTau;
        float stressBefore = Stress;
        Stress    *= math.exp(-dt / math.max(stressTau, 1e-3f));
        if (IsAtNest && stressBefore > 0f)
            Colony?.Stats.RecordRelief(ColonyStats.ReliefKind.Nest,
                stressBefore * (math.exp(-dt / math.max(rules.StressTau, 1e-3f)) - math.exp(-dt / math.max(stressTau, 1e-3f))));
        UpdateOrnsteinUhlenbeck(dt, in rules);

        _season         = SeasonClock.Value(now);
        _winterApproach = SeasonClock.WinterApproach(now);
        _winter         = _season < -rules.WinterThreshold;
        UpdateDormancy(nowD, in rules);

        float dayPhase = CreatureCore.DayPhase(ref _dayCycle);
        bool  night    = CreatureCore.IsNightPhase(dayPhase, in rules);
        _night = night;

        var host = new HostState
        {
            HpFraction     = Stats.Hp / Stats.MaxHealth,
            Night          = night,
            Crowd          = _crowd,
            WeakThreshold  = rules.SkipWeakHpFraction,
            CrowdThreshold = rules.SkipCrowdCount,
            AtNest         = IsAtNest,
            HomeCrowd      = rules.HomeCompulsionCrowd,
        };
        float enBeforeVirus = Stats.En;
        CreatureCore.StepVirology(Virology, Stats, Mortality, dt, in host);
        _ledger.Flows.ViralNet += Stats.En - enBeforeVirus;
        ref var mods = ref Virology.Modifiers;
        if (mods.ForceSpeechRequested && Speech.Own.Len > 0)
        {
            var forced = MakeUtterance(Speech.Own.Tokens, Speech.Own.Len, Utterance.FlagReflex);
            Emit(in forced);
        }
        if (!IsAliveForTick()) return false;

        Vector3 pos  = Motor.Position();
        float detect = Tuning.DetectionRadius * math.max(rules.BlindMinDetectionFraction, 1f - mods.Blind * rules.BlindStrength)
                     * CreatureCore.StressRadiusMul(StressEffect, in rules);

        var victim   = RecentVictim;
        var familiar = _harmModel;
        _surveyInput = new SurveyInput
        {
            Position      = new float3(pos.x, pos.y, pos.z),
            NearestRadius = detect,
            CrowdRadius   = rules.CrowdRadius,
            KinRadius     = rules.StressSourcesEnabled ? rules.LonelinessRadius : 0f,
            AlarmRadius   = rules.StressSourcesEnabled && rules.StressContagionEnabled ? rules.StressContagionRadius : 0f,
            ColonyIndex   = Colony != null ? Colony.Index : -1,
            CrowdCap      = Neighbors.Length,
            SelfSlot      = GridSlot,
            VictimSlot    = victim != null ? victim.GridSlot : -1,
            FamiliarSlot  = familiar != null && !familiar.IsDisposed ? familiar.GridSlot : -1,
            StickMul      = rules.HuntStickMul,
            LowHpMul      = rules.HuntLowHpMul,
            FamiliarMul   = 1f + rules.FamiliarityHuntMul * _familiarity,
        };

        _headNowD     = nowD;
        _headDt       = dt;
        _headDayPhase = dayPhase;
        _headNight    = night;
        _headDetect   = detect;
        return true;
    }

    private bool RunCycleTail(in SurveyOutput survey)
    {
        ref readonly var rules = ref SimulationRules.Frame;
        ref var mods = ref Virology.Modifiers;

        double nowD     = _headNowD;
        float  dt       = _headDt;
        float  now      = (float)nowD;
        float  dayPhase = _headDayPhase;
        bool   night    = _headNight;
        float  detect   = _headDetect;

        Vector3 pos  = Motor.Position();
        float2  self = new float2(pos.x, pos.z);
        _descriptors?.NoteMove(ManagerIndex, self);

        PerceptionMarker.Begin();
        _nearest         = Perception.ResolveSlot(survey.Nearest);
        _nearestDistance = _nearest != null ? survey.NearestDistance : -1f;
        _crowd           = survey.Crowd;
        _kinCrowd        = survey.Kin;
        _kinNear         = survey.KinNear;
        _near            = survey.Near;
        _alarmNear       = survey.AlarmNear;
        _nearestForeign  = Perception.ResolveSlot(survey.Foreign);
        _nearestForeignDistance = _nearestForeign != null ? survey.ForeignDistance : -1f;
        float outnumbered = math.saturate((_crowd - _kinCrowd - _kinCrowd) / math.max(rules.OutnumberedNorm, 1e-3f));
        if (outnumbered > 0f) AddStress(rules.OutnumberedStress * outnumbered * dt * _casteMods.Fear);

        _foodValid    = false;
        _foodDistance = -1f;
        if (_foodIndex != null &&
            _foodIndex.TryFindNearestFood(pos.x, pos.z, detect, out _foodCell, out _foodDistance, Colony.ColonyId))
            _foodValid = true;

        _foodIsCritter = false;
        _foodIsCell    = false;
        var critters = _foodIndex?.Critters;
        if (!_foodValid && critters != null &&
            critters.TryFindNearest(new float2(pos.x, pos.z), detect, out _, out float2 critterAt, out float critterDistance))
        {
            _foodCell      = ChunkFoodIndex.CellOf(critterAt.x, critterAt.y);
            _foodDistance  = critterDistance;
            _foodValid     = true;
            _foodIsCritter = true;
        }

        // Grazing living biosphere cells competes by distance with mushrooms so agents eat nearby colonies too.
        var grazing = _foodIndex?.Grazing;
        float cellRadius = _foodValid ? _foodDistance : detect;
        if (grazing != null && cellRadius > 0f &&
            grazing.TryFindNearestCell(pos.x, pos.z, cellRadius, out long cellAt, out float cellDistance) &&
            (!_foodValid || cellDistance < _foodDistance))
        {
            _foodCell      = cellAt;
            _foodDistance  = cellDistance;
            _foodValid     = true;
            _foodIsCritter = false;
            _foodIsCell    = true;
        }

        ScanObject(in self, in rules);

        FoodTraits foodTraits = default;
        bool foodInfected = false;
        float2 foodPos = float2.zero;
        if (_foodValid)
        {
            foodPos = ChunkFoodIndex.CellCenter(_foodCell);
            if (!_foodIsCell) _foodIndex.TryGetTraits(_foodCell, out foodTraits, out foodInfected);
        }
        _foodTraits = foodTraits;

        var nest = Nest;
        IsAtNest = ComputeAtHome(nest, in self, in rules);
        bool sheltered = CreatureCore.Sheltered(_map, self, in rules);
        NoteNight(dt, night, sheltered);
        if (nest != null && _foodValid && !_foodIsCritter && !_foodIsCell) ColonyMarks.Food(nest, foodPos, dt, in rules);
        if (nest != null && !IsWild) ColonyMarks.Presence(nest, self, dt, Caste == Caste.Scout, in rules);
        if (nest != null && !IsWild && (InstinctLatches & InstinctBits.Panic) != 0 && SensesThreat) ColonyMarks.Flight(nest, self, dt, in rules);
        if (IsWild) StepColonyJoin(dt, in self, in rules);
        SampleTrail(in self, nowD, in rules);
        StatsComponent    playerStats    = null;
        VirologyComponent playerVirology = null;
        _playerValid = _players != null
            && _players.TryFindNearest(self, detect, KinSpared, out _playerPos, out _playerDistance, out _playerTransform,
                out playerStats, out playerVirology);
        if (!_playerValid) _playerTransform = null;
        var stranger = ValidForeign;
        _foreignFamiliarity = stranger != null ? MeetStranger(stranger.Stats, _nearestForeignDistance, detect, nowD, dt, in rules) : 0f;
        _playerFamiliarity  = _playerValid ? MeetStranger(playerStats, _playerDistance, detect, nowD, dt, in rules) : 0f;
        PerceptionMarker.End();
        _nestFood = ComputeNestFood(nest, in rules);
        UpdateTerritory(nest, in self, dt, in rules);
        if (!_terrain.TrySample(pos.x, pos.z, out _lastTerrain))
            _lastTerrain = TerrainSample.Invalid;

        ComputeDirections(nest, in self, in foodPos, sheltered, night, in rules);
        if (rules.MaskTaskSignal) _dirMask &= unchecked((ushort)~(1 << (int)DirectionKind.Task));
        _lastDanger = ComputeDangerLevel();

        float neighborLoad = 0f;
        var nearest = CachedNearest;
        if (nearest != null) nearest.Virology.TryGetViralInputs(out neighborLoad, out _, out _);
        _kinSick = nearest != null && nearest.Colony == Colony && neighborLoad >= rules.GroomMinLoad
                && _nearestDistance <= rules.EatRange * rules.KinSearchRangeMul;

        ReadForeignVitals(playerStats, playerVirology, out float foreignHp, out float foreignEnergy, out float foreignViral,
            out StatsComponent foreignSource);
        _targetWeak = foreignSource != null && foreignHp < rules.HuntFinishHp;
        _familiarity = foreignSource == null ? 0f : _foreignSourceModel != null ? _foreignFamiliarity : _playerFamiliarity;
        float foreignHarm = ReferenceEquals(foreignSource, _harmKey) ? math.max(0f, _harmPrevHp - foreignHp) : 0f;
        _harmKey    = foreignSource;
        _harmModel  = _foreignSourceModel;
        _harmPrevHp = foreignHp;
        if (foreignHarm > 0f)
        {
            AddStress(rules.ForeignHarmStress * foreignHarm * _casteMods.Fear);
            Colony?.Stats.RecordForeignHarm();
        }

        float dirNoise = Stress * rules.StressPerceptionNoise;

        Speech.Listen(_speechBus, ManagerIndex, in self, now);
        _speechBus?.SetFitness(ManagerIndex, GetFitness());

        var frame = new VectorizerFrame
        {
            Health            = Stats.Hp,
            Energy            = Stats.En,
            DayPhase          = dayPhase,
            InDanger          = _lastDanger,
            TimeToBreed       = ComputeBreedReadiness(),
            NearestEntityDist = _nearestDistance,
            NearestFoodDist   = _foodValid ? _foodDistance : -1f,
            FoodDir           = NoisyDirection(_foodValid ? DirectionTo(in self, in foodPos) : float2.zero, dirNoise),
            EntityDir         = NoisyDirection(nearest != null ? DirectionTo(in self, Extension.Flat(nearest.Motor.Position())) : float2.zero, dirNoise),
            NestDir           = NoisyDirection(HasHome ? DirectionTo(in self, HomePosition) : float2.zero, dirNoise),
            PoiDir            = NoisyDirection(Points.TryGetNearest(in self, out float2 poi) ? DirectionTo(in self, in poi) : float2.zero, dirNoise),
            NestFoodDir       = nest != null && nest.HasFoodPeak ? DirectionTo(in self, nest.FoodPeak) : float2.zero,
            ObjectDir         = NoisyDirection(DirectionVector(DirectionKind.Object), dirNoise),
            TaskDir           = NoisyDirection(DirectionVector(DirectionKind.Task), dirNoise),
            TaskProximity     = _taskDistance >= 0f ? 1f - math.saturate(_taskDistance / math.max(detect, 1e-3f)) : 0f,
            TaskReward        = _taskBudget,
            TaskKind          = (float)_taskKind / (float)(int)global::TaskKind.Count,
            DangerDir         = DirectionVector(DirectionKind.Danger),
            ObjectDist        = _objectValid ? _objectDistance : -1f,
            HeldObject        = HasHeldObject ? 1f : 0f,
            BuildNeed         = _needs.WantsBuild ? 1f : 0f,
            HeldMaterial      = HasBuildingMaterial ? 1f : 0f,
            Stomach           = Digestion.Fill,
            WellFed           = Digestion.WellFed,
            FoodToxicity      = foodTraits.Toxicity,
            FoodSize          = foodTraits.Size,
            FoodMeat          = foodTraits.Meat,
            FoodInfected      = foodInfected ? 1f : 0f,
            Carrying          = Carrying > 0f ? math.saturate(Carrying / math.max(Stats.MaxEnergy * rules.StomachCapacityFraction, 1e-3f)) : 0f,
            NestStorage       = nest != null ? math.saturate(nest.Storage / math.max(rules.NestStorageNorm, 1e-3f)) : 0f,
            LocalDanger       = nest != null ? math.saturate(nest.FieldAt(ColonyChannel.Danger, self)) : 0f,
            Alarm             = nest != null ? nest.Alarm : 0f,
            AtNest            = IsAtNest ? 1f : 0f,
            NeighborViralLoad = neighborLoad,
            Stress            = Stress,
            ColonyHunger      = nest != null ? nest.Hunger : 0f,
            FlockHeading      = _flock.MeanHeading,
            FlockCentroidDir  = _flock.CentroidDir,
            MigrationDir      = nest != null ? math.normalizesafe(nest.Migration) * math.saturate(nest.MigrationPressure) : float2.zero,
            ForeignHp         = foreignHp,
            ForeignEnergy     = foreignEnergy,
            ForeignViral      = foreignViral,
            IsLeader          = IsLeader ? 1f : 0f,
            Caste             = (int)Caste,
            SpeechBag         = Speech.Bag,
            Predisposition    = _predisposition,
            Skills            = SkillFrame,
            SpeechDir         = Speech.Dir,
            SpeechDist        = Speech.Dist,
            SpeechKin         = Speech.Kin,
            SpeechAge         = Speech.Age,
            MimickedAction    = nearest != null ? nearest.LastActionIndex : -1,
            Now               = nowD,
            PlanRewardEma     = _planRewardEma,
            Season            = _season,
            WinterApproach    = _winterApproach,
            SeenThing         = _seenTraits,
            HeldThing         = _heldTraits,
            Belief            = BeliefFrame,
            Craft             = SenseCraft(in rules),
        };
        Virology.TryGetViralInputs(out frame.ViralLoad, out frame.ViralSegments, out frame.ViralNet);
        _sick = ColonyMarks.IsSick(mods.Fever, frame.ViralLoad, in rules);
        if (_sick) ColonyMarks.Sickness(nest, self, dt, in rules);
        UpdateHormones(dt, in rules);

        LastInput = Vectorizer.Vectorize(in frame, _actionTimes, in _lastTerrain);

        bool resting = LastAction == EntityAction.Idle || LastAction == EntityAction.Rest;
        float digestMul = Tuning.DigestionMul;
        if (LastAction == EntityAction.Rest && SinceAction(EntityAction.Eat) < rules.SynergyWindow)
            digestMul *= rules.RestAfterEatDigestMul;

        float digested = Digestion.Tick(Stats, dt, resting, digestMul, mods.RegenMultiplier, in rules, out float regenCredit, out float digestLoss);
        Brain.Context.GoalDigested += digested - digestLoss;
        _ledger.Flows.HealPassive += CreatureCore.StepPassiveHeal(Stats, Digestion.WellFed, dt, in rules);
        if (IsHungry) NoteHungryTime(dt, nest, in rules);

        if (Motor is EntityViewModel view)
        {
            float3 seconds = view.Surface.TakePractice();
            if (GroundSpeedMul < 1f) seconds.z = seconds.x;
            _practiceTime.Move(this, seconds, FamiliarTrip || GroundSpeedMul > 1f);
        }
        _practiceTime.Live(this, dt, LastAction == EntityAction.Rest, _winter, Held.IsFlame, Stress > 0f, _foreignFamiliarity > 0f || _playerValid);
        float ambientWarmth = CreatureCore.AmbientWarmth(_map, _foodIndex, self, in rules, Practice.ColdResist);
        float environmentMul = CreatureCore.EnvironmentDrainMul(Digestion.WellFed, CreatureCore.ExposedAtNight(night, IsAtNest, sheltered), mods.Fever, _winter, in rules, _dormant, ambientWarmth, Practice.ColdResist);
        UpdateStress(dt, environmentMul, night, in rules);
        StepKnowledge(now, dayPhase, detect, in rules);
        float growthMul = CreatureCore.GrowthUpkeepMul(TimeAlive, in rules);
        float basalMul = Tuning.BasalDrainMul
                       * environmentMul
                       * CreatureCore.StressDrainMul(StressEffect, in rules)
                       * SenescenceMul(in rules)
                       * growthMul
                       * _immuneUpkeepMul;

        CreatureCore.StepWarmth(_warmth, self, Stats, Mortality, dt, Motor.DrainEnergy() * growthMul, mods.MetabolismMultiplier, basalMul,
            in rules, out float metabolismCredit, out float basalSpent, out float moveSpent,
            out float starvationReturned, out float clampGain, out float warmthDrawn, out float warmthEmitted);

        ref var flows = ref _ledger.Flows;
        if (CreatureCore.ExposedAtNight(night, IsAtNest, sheltered)) flows.Exposure += dt;
        flows.Absorbed += digested - digestLoss;
        if (LastAction == EntityAction.Eat) flows.Eating += dt;
        else if (resting) flows.Resting += dt;
        else if (LastAction == EntityAction.MoveTo) flows.Moving += dt;
        else flows.Working += dt;
        if (HasHeldObject)
        {
            flows.LoadMovement += moveSpent;
            _carryCost += moveSpent + basalSpent;
        }
        int ageBand = IsJuvenile ? 0 : _senescence > 0f ? 2 : 1;
        ref var cohort = ref _ledger.Cohorts[ageBand * (int)global::Caste.Count + (int)Caste];
        cohort.seconds += dt;
        cohort.fillSeconds += Digestion.Fill * dt;
        cohort.absorbed += digested - digestLoss;
        cohort.metabolicNet += digested - digestLoss - basalSpent - moveSpent;

        if (warmthDrawn > 0f) Colony?.Stats.RecordWarmthDraw();
        if (HasHeldObject)
        {
            HeldThing held = Held;
            if (held.IsFlame) WearHeld(CreatureCore.StepHeldFlame(_warmth, _ledger, self, in held, dt, RavineRandom.RangeFloat(), in rules, Practice.FlameEfficiency));
        }

        float soilStored = _foodIndex != null ? _foodIndex.ReturnToSoil(pos.x, pos.z, digestLoss) : 0f;
        if (_gut.Held && CreatureCore.SeedDue(ref _gut, dt))
            CreatureCore.DropSeed(ref _gut, new float2(pos.x, pos.z), _foodIndex, true, ref _ledger.Flows);

        flows.DigestionLoss    += digestLoss - soilStored;
        flows.SoilReturn       += soilStored;
        flows.Basal            += basalSpent - warmthEmitted;
        flows.WarmthEmit       += warmthEmitted;
        flows.WarmthDraw       += warmthDrawn;
        flows.Movement         += moveSpent;
        flows.StarvationReturn += starvationReturned;
        flows.ClampGain        += clampGain;
        flows.MetabolismCredit += metabolismCredit;

        Virology.CreditDurableEffects(regenCredit, metabolismCredit, Stats.MaxEnergy);
        if (!IsAliveForTick()) return false;
        if (_dormant) return false;

        _driveIntegral += Drive() * dt;

        _runner.Tick();
        if (!IsAliveForTick()) return false;
        _plan.Tick();
        if (!IsAliveForTick()) return false;

        var brainCtx = Brain.Context;
        if (Speech.HasLoudest && Speech.Loudest.Speaker != Utterance.External)
        {
            brainCtx.DecodeTarget = Speech.Loudest.Context;
            brainCtx.DecodeTime   = Speech.Loudest.Time;
        }

        ref readonly var genes = ref brainCtx.CoordMLP.Params;
        bool settled = CasteFixed && !IsJuvenile;
        bool adult   = settled && !IsWild;
        var  colonyRef = Colony;
        bool restBlocked = RestBlockedByHunger;
        var advice = new PlanAdviceInput
        {
            RememberedFood = RecallFood && (IsHungry || Memory.FoodDemand),
            ColonyFood = RecallFood && !IsHungry && Memory.FoodDemand && !HasHeldObject,
            RememberedSupply = RecallSupply && Memory.SupplyDemand && !IsHungry,
            Explore = Memory != null && !HasHeldObject && !IsHungry && !HasDirectThreat && !night
                && Stats.Hp >= Stats.MaxHealth && !_foodValid && !RecallSupply && !RecallFood,
            Alarm              = nest != null ? nest.Alarm : 0f,
            AlarmHunt          = nest != null && nest.AlarmHunt,
            WinterApproach     = _winterApproach,
            NightAtNest        = night && IsAtNest && !restBlocked,
            NightRestMul       = genes.NightRestMul,
            Ghrelin            = _ghrelin,
            Scarcity           = colonyRef != null ? colonyRef.Scarcity : 0f,
            OnForeignTerritory = _onForeignTerritory,
            Quorum             = colonyRef != null && colonyRef.QuorumReady && settled,
            Pressure           = colonyRef != null && adult ? colonyRef.Pressure : 0f,
            CasteHuntBias      = _casteMods.HuntBias,
            Caste              = adult ? (int)Caste : PlanBias.NoCaste,
            CasteAffinityMul   = genes.CasteAffinityMul,
        };
        brainCtx.ExpressObedience(in rules);
        PlanBias.Own(brainCtx.CoordOwn, in mods, restBlocked, in genes, in rules);
        PlanBias.Advice(brainCtx.CoordAdvice, in advice, in rules);

        if (IsLeader) colonyRef.PublishLeaderPrior(brainCtx.PlanProbs);
        else if (colonyRef != null && colonyRef.HasLeaderPrior)
            PlanBias.LeaderPrior(brainCtx.CoordAdvice, colonyRef.LeaderPlanProbs, in rules);

        _threatResolved = ResolveThreatSource(in self, frame.LocalDanger, in rules, out _threatSource);
        bool hasThreat = _threatResolved || frame.LocalDanger > rules.ThreatMinDanger;
        _hasThreat = hasThreat;
        ComputeEscapeDirection(in self, in rules);

        brainCtx.EnergyNorm    = EffectiveEnergyNorm;
        brainCtx.PlanHints     = PlanHints;
        brainCtx.ColonyStorage = frame.NestStorage;
        brainCtx.EndedPlanShare = Colony != null && brainCtx.CurrentPlan < PlanKind.Count ? Colony.Stats.PlanShare(brainCtx.CurrentPlan) : 0f;
        brainCtx.DirectionMask = _dirMask;
        brainCtx.SetTemperatureScale(TemperatureScale(brainCtx, in rules));

        int members = Colony != null ? Colony.MemberCount : 0;
        _utility = new UtilityFeatures
        {
            Hunger         = 1f - math.saturate(brainCtx.EnergyNorm),
            Fill           = frame.Stomach,
            Storage        = frame.NestStorage,
            Threat         = hasThreat ? 1f : 0f,
            Night          = night ? 1f : 0f,
            Juveniles      = members > 0 ? Colony.JuvenileCount / (float)members : 0f,
            Worker         = adult && Caste == Caste.Worker  ? 1f : 0f,
            Soldier        = adult && Caste == Caste.Soldier ? 1f : 0f,
            Scout          = adult && Caste == Caste.Scout   ? 1f : 0f,
            Nurse          = adult && Caste == Caste.Nurse   ? 1f : 0f,
            HpDeficit      = 1f - math.saturate(Stats.Hp / Stats.MaxHealth),
            WinterApproach = _winterApproach,
        };

        bool foodInHand = rules.HandleEnabled && HoldsFood;
        float parentDistance = -1f;
        if (Parent.TryGet(out var parent)) parentDistance = math.distance(self, parent.Position2D);

        int running = _runner.CurrentAction;
        _instinctInput = new InstinctInput
        {
            HpFraction      = Stats.Hp / Stats.MaxHealth,
            EnergyFraction  = rules.MealForecastSeconds > 0f ? brainCtx.EnergyNorm : Stats.En / Stats.MaxEnergy,
            Stomach         = Digestion.Fill,
            Forecast        = rules.MealForecastSeconds > 0f ? (byte)1 : (byte)0,
            RestFraction    = rules.MealForecastSeconds > 0f ? (Stats.En + Digestion.Forecast(rules.MealForecastSeconds, true,
                Tuning.DigestionMul, rules.BasalEnergyDrain * basalMul, in rules)) / Stats.MaxEnergy : 0f,
            MoveFraction    = brainCtx.EnergyNorm - moveSpent * rules.MealForecastSeconds / math.max(dt * Stats.MaxEnergy, math.EPSILON),
            Carrying        = Carrying / math.max(CarryCapacity, 1e-3f),
            LocalDanger     = frame.LocalDanger * (1f - mods.FearInvert),
            Stress          = Stress * (1f - mods.FearInvert),
            StressEffect    = StressEffect,
            Alarm           = frame.Alarm,
            EntityDistance  = _nearestDistance,
            FoodDistance    = foodInHand ? 0f : _foodValid ? _foodDistance : -1f,
            Now             = now,
            ParentDistance  = parentDistance,
            Age             = TimeAlive,
            AtNest          = IsAtNest ? (byte)1 : (byte)0,
            NestFood        = _nestFood ? (byte)1 : (byte)0,
            FoodToxicity    = foodInHand ? HeldTraits.Toxicity : foodTraits.Toxicity,
            Night           = night ? (byte)1 : (byte)0,
            Warned          = IsWarned ? (byte)1 : (byte)0,
            HasThreat       = _threatResolved ? (byte)1 : (byte)0,
            Busy            = _runner.IsRunning ? (byte)1 : (byte)0,
            RunningAction   = running >= 0 ? (byte)running : InstinctBits.NoReflex,
            RunningDirection = _runner.CurrentDirection,
            RunningInstinct = _runner.IsRunning && _runner.CurrentSource == CommandSource.Instinct ? (byte)1 : (byte)0,
            EatFailed       = _eatFailed ? (byte)1 : (byte)0,
            PlanActive      = _plan.IsActive ? (byte)1 : (byte)0,
            PlanKind        = (byte)_plan.Kind,
            Caste           = (byte)Caste,
            NestDistance    = HasHome ? math.distance(self, HomePosition) : -1f,
            HungerBias      = _ghrelin * rules.GhrelinHungerShift,
            PanicBias       = _oxytocin * rules.OxytocinPanicShift - _cortisol * rules.CortisolPanicShift,
            Sick            = _sick ? (byte)1 : (byte)0,
            HungryKin       = nest != null && nest.HungryAtNest > 0 ? (byte)1 : (byte)0,
            Recruited       = IsRecruited ? (byte)1 : (byte)0,
            Colonial        = nest != null ? (byte)1 : (byte)0,
            Dt              = dt,
            Will            = rules.WillEnabled && !Brain.NullPolicy ? (byte)1 : (byte)0,
            CanPay          = CreatureCore.WillCanPay(Stats.En, in rules) ? (byte)1 : (byte)0,
            PlanSerial      = _plan.Serial,
            PackDistance    = Colony != null && Colony.PackCount > 1 ? math.distance(self, Colony.PackCentre) : -1f,
        };

        _cycleNow    = now;
        _cycleDt     = dt;
        _cycleActive = true;
        return true;
    }

    // Where the time of a hungry agent goes: the plan it runs, standing (no command, or Idle), and having no food to go to.
    private void NoteHungryTime(float dt, NestState nest, in SimulationRules.RulesFrame r)
    {
        var colony = Colony;
        if (colony == null) return;
        var stats = colony.Stats;
        stats.HungryTotalSeconds += dt;
        var kind = _plan != null ? _plan.Kind : PlanKind.Count;
        if (kind < PlanKind.Count) stats.HungryPlanSeconds[(int)kind] += dt;
        if (!IsCommandRunning || LastAction == EntityAction.Idle) stats.HungryIdleSeconds += dt;
        bool known = _foodValid || RecallFood || ComputeStoredFood(nest, in r) || Points.Count > 0
                  || (nest != null && nest.HasFoodPeak) || (!colony.IsWild && colony.Pois.Count > 0);
        if (!known) stats.HungryNoFoodKnownSeconds += dt;
    }

    private PlanHint ComputePlanHints(bool hasThreat)
    {
        ref readonly var r = ref SimulationRules.Frame;
        PlanHint h = PlanHint.None;
        if (_foodValid) h |= PlanHint.FoodVisible;
        if (RecallFood) h |= PlanHint.RememberedFood;
        if (RecallSupply) h |= PlanHint.RememberedSupply;
        if (Memory != null && Memory.HasRefuge) h |= PlanHint.Refuge;
        if (_foodValid && _foodDistance <= r.EatRange) h |= PlanHint.FoodInRange;
        if (Carrying > 0f) h |= PlanHint.Carrying;
        if (HeldIsFuel || HeldIsStone) h |= PlanHint.HoldingObject;
        if (HasBuildingMaterial) h |= PlanHint.HoldingMaterial;
        if (CanBuild) h |= PlanHint.BuildReady;
        if (!HasHeldObject && !RecallSupply && (r.HandleEnabled ? _harvest.Valid : _objectValid))
        {
            h |= PlanHint.ObjectVisible;
            if ((r.HandleEnabled ? _harvest.Distance : _objectDistance) <= r.EatRange) h |= PlanHint.ObjectInRange;
        }
        if (r.HandleEnabled)
        {
            if (HoldsFood) h |= PlanHint.HoldingFood;
            if (CanTakeThing || (_foodValid && _foodDistance <= r.EatRange && Carrying < CarryCapacity * CarryFullFraction)) h |= PlanHint.CanTake;
            if (CanPutThing || (Carrying > 0f && IsAtNest && Nest != null)) h |= PlanHint.CanPut;
            if (CanCraft) h |= PlanHint.CanCraft;
        }
        if (Carrying >= CarryCapacity * CarryFullFraction) h |= PlanHint.CarryFull;
        if (IsAtNest) h |= PlanHint.AtNest;
        if (Nest != null) h |= PlanHint.HasNest;
        if (HasHome) h |= PlanHint.HasHome;
        if (CachedNearest != null) h |= PlanHint.EntityNear;
        if (_playerValid) h |= PlanHint.PlayerNear;
        if (HasHuntTarget) h |= PlanHint.PreyNear;
        if (_nestFood) h |= PlanHint.NestHasFood;
        if (ComputeStoredFood(Nest, in r)) h |= PlanHint.StoredFood;
        var tuning = Tuning;
        if (Stats.En >= AttackCommand.EnergyBudget(tuning.AttackEnergyCost, tuning.EnergyCostRunning, tuning.RunSpeed,
                SpeedMul, HuntTargetDistance, in r))
            h |= PlanHint.CanAttack;
        if (CreatureCore.CanReproduce(Stats.En, Stats.Hp, tuning.ReproduceEnergyCost, tuning.ReproduceHealthCost)) h |= PlanHint.CanReproduce;
        if (IsSated) h |= PlanHint.Sated;
        if (Stats.Hp >= Stats.MaxHealth) h |= PlanHint.HpFull;
        if (Memory == null ? Points.Count > 0 : (_dirMask & (1 << (int)DirectionKind.OwnPoi)) != 0) h |= PlanHint.HasPoi;
        if (hasThreat) h |= PlanHint.Threat;
        if (IsHungry) h |= PlanHint.Hungry;
        if (RestBlockedByHunger) h |= PlanHint.RestBlocked;
        if (IsLeader) h |= PlanHint.IsLeader;
        if (_nearestForeign != null) h |= PlanHint.ForeignNear;
        var nest = Nest;
        if (nest != null && nest.MigrationPressure > r.MigrationMinPressure) h |= PlanHint.MigrationUrge;
        else if (nest != null && !IsWild && Colony.Pressure > r.PressureMigrateMin) h |= PlanHint.MigrationUrge;
        if (nest != null && nest.HasFoodPeak) h |= PlanHint.FoodPeak;
        if (nest != null && nest.Storage < r.SeekStorageLow * r.NestStorageNorm) h |= PlanHint.StorageLow;
        var colony = Colony;
        if (colony != null && !colony.IsWild && colony.Pois.Count > 0) h |= PlanHint.ColonyPoi;
        if (colony != null && CasteFixed && !IsJuvenile && colony.QuorumReady) h |= PlanHint.QuorumReady;
        if (nest != null && Caste == Caste.Worker && CasteFixed && !IsJuvenile && !IsHungry) h |= PlanHint.PreferPickUp;
        if (_kinSick) h |= PlanHint.KinSick;
        if (r.SocialReliefEnabled && CachedNearest != null && CachedNearest.Colony == Colony && CachedNearest.Stress >= r.ComfortMinStress)
            h |= PlanHint.KinStressed;
        if (_targetWeak) h |= PlanHint.TargetWeak;
        if (_night) h |= PlanHint.Night;
        return h;
    }

    public void EndCycle()
    {
        if (!_cycleActive) return;
        _cycleActive = false;

        if (IsDisposed || !IsAliveForTick())
        {
            Brain.DiscardDecision();
            return;
        }

        bool decided = Brain.TryTakeDecision(out var decision);
        if (decided) Array.Copy(LastInput, _decisionInput, _decisionInput.Length);
        if (_asksBrain) AnswerReflex(decided, in decision);
        else if (decided) StartDecision(in decision);

        var culling = VisualCulling;
        if (culling == null || culling.IsVisible) OnUpdate?.Invoke();
    }

    public void NotifyView() => OnUpdate?.Invoke();

    private void StartDecision(in BrainDecision decision)
    {
        _plan.Interrupt(InterruptCause.Other);
        _runner.Interrupt();

        if (decision.HasPlan)
        {
            _plan.Begin(in decision);
            return;
        }

        BeginHomeostasis();
        if (TryStartCommand(decision.Action, in decision, CommandSource.Brain)) return;
        Brain.CompleteDecision(in decision, SimulationRules.Frame.InfeasibleActionReward,
            SimulationClock.Time, EntityCommandStatus.Failed);
    }

    private float ComputeDangerLevel()
    {
        ref readonly var r = ref SimulationRules.Frame;
        float hp = Stats.Hp / Stats.MaxHealth;
        float en = Stats.En / Stats.MaxEnergy;
        float m  = math.min(hp, en);
        float d  = 0f;
        if (m < r.DangerLowFraction)  d += 0.25f;
        if (m < r.DangerMidFraction)  d += 0.25f;
        if (m < r.DangerCritFraction) d += 0.5f;
        return d;
    }

    private float ComputeBreedReadiness()
    {
        ref readonly var r = ref SimulationRules.Frame;
        float hp = Stats.Hp, en = Stats.En;
        float ec = Tuning.ReproduceEnergyCost, hc = Tuning.ReproduceHealthCost;
        float b = 0f;
        if (en > ec && hp > hc) b += 0.5f;
        if (en > ec + Stats.MaxEnergy * r.BreedMarginFraction &&
            hp > hc + Stats.MaxHealth * r.BreedMarginFraction) b += 0.5f;
        return b;
    }
}
