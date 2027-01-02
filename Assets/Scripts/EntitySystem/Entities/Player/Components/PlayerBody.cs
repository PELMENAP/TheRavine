using System;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.EntityControl.Virology;

namespace TheRavine.EntityControl
{
    public sealed class PlayerBody : IComponent, IBreeder, ISkillPractice
    {
        private GeneticParameters genes;
        private StatsComponent stats;
        private MortalityComponent mortality;
        private VirologyComponent virology;
        private PlayerSkillGraph skillGraph;
        public SkillPractice PracticeTime;
        public SkillModifiers Practice => skillGraph != null ? skillGraph.Modifiers : SkillModifiers.Neutral;
        public void Train(SkillEvent ev) => skillGraph?.Train(ev);
        public void PracticeAction(EntityAction action) => skillGraph?.Award(action, SimulationClock.Time);
        private EntityTuning baseTuning;
        private NestResidence residence;
        private double courtUntil;
        private double nextTaskPost;
        private Action<byte> birthReport;
        private HeldThing hand;
        private Action handBroke;
        public SeedGut Gut = SeedGut.Empty;
        private Vector3 position;
        private EntityModel attacker;
        private double attackTime;
        private float2 hazardSource;
        private double hazardUntil;
        private bool panic;
        private bool hasLastStep;
        private float2 lastStep;
        private CombatStance stance;
        private double attackReadyTime;
        private double struckTime = double.NegativeInfinity;

        public FitnessComponent Fitness { get; private set; } = new();

        public int EntityId { get; private set; }
        public ColonyState Colony { get; private set; }
        public float TimeAlive { get; private set; }
        public float MaxAge { get; private set; } = float.MaxValue;
        public float Senescence { get; private set; }
        public uint MateLoci { get; private set; }
        public float StoredTotal { get; private set; }
        public int MateId { get; private set; }
        public int ParentId { get; private set; }

        public float AgeFraction => CreatureCore.AgeFraction(TimeAlive, MaxAge);
        public GeneticParameters Genes => genes;
        public ref GeneticParameters GenesRef => ref genes;
        public bool IsWild => false;
        public bool Accounted => false;
        public bool IsAvailable => stats != null && !stats.IsDisposed && mortality != null && !mortality.IsDead;
        public Vector3 Position => position;
        public StatsComponent Stats => stats;
        public VirologyComponent Virology => virology;
        public ulong LineageId => virology != null ? virology.EndogenousLineage : 0UL;
        public bool AtNest { get; private set; }
        public bool IsCourting => SimulationClock.TimeD < courtUntil;
        public float ResidenceSeconds => residence.Seconds;
        public bool IsDead => mortality != null && mortality.IsDead;
        public bool ColdForBreath(TheRavine.Generator.MapGenerator map, float2 position)
        {
            ServiceLocator.Services.TryGet(out WarmthField warmth);
            ServiceLocator.Services.TryGet(out ChunkFoodIndex food);
            ref readonly var rules = ref SimulationRules.Frame;
            if (!SeasonClock.IsWinter(SimulationClock.Time) && CreatureCore.AmbientWarmth(map, food, position, in rules) >= 0)
                return false;
            return CreatureCore.ReadWarmth(warmth, map, food, position, in rules) < rules.TaskWarmthLow;
        }

        public bool HasVitals => stats != null && !stats.IsDisposed;

        public float SelectionFitness
            => CreatureCore.SelectionFitness(Fitness.Evaluate(TimeAlive), Colony != null && !Colony.IsWild ? Colony.Score : 0f,
                StoredTotal, in SimulationRules.Frame);

        public NestState Nest => Colony != null && !Colony.IsWild ? Colony.Nest : null;

        private CasteModifiers Modifiers
        {
            get
            {
                var role = CasteModifiers.For(Caste.Worker);
                return skillGraph != null ? CasteModifiers.Combine(in role, in skillGraph.Modifiers) : role;
            }
        }

        public float RestHealMul => Modifiers.RestHeal;
        public float NestFoodCost => Modifiers.NestFoodCost;
        public float GroupBonus => Modifiers.GroupBonus;

        public bool AttackReady => SimulationClock.TimeD >= attackReadyTime;
        public float StrikeWait => (float)math.max(attackReadyTime - SimulationClock.TimeD, 0d);
        public void DelayStrike(double until) => attackReadyTime = math.max(attackReadyTime, until);

        public bool StanceReady => stance.ReadyAt(SimulationClock.TimeD);
        public float StanceWait => stance.WaitAt(SimulationClock.TimeD);
        public bool TryRaiseStance(Stance kind, in SimulationRules.RulesFrame r)
        {
            if (!stance.TryRaise(kind, stats, SimulationClock.TimeD, in r, out _, Practice.GuardCost)) return false;
            Train(kind == Stance.Guard ? SkillEvent.Guard : SkillEvent.Dodge);
            return true;
        }
        public void CommitStance(double recovered) => stance.Commit(recovered);
        public BlowResult MeetBlow(float amount, in SimulationRules.RulesFrame r) => stance.Meet(amount, SimulationClock.TimeD, RavineRandom.RangeFloat(), in r, Practice.DodgeChance);

        public void NoteStruck() => struckTime = SimulationClock.TimeD;
        public bool StruckLately => SimulationClock.TimeD - struckTime < SimulationRules.Frame.WarnWindow;

        public bool IsHungry { get; private set; }

        // Once per body tick, by the agents' latch: the threshold alone would start and end a rest on every crossing.
        private bool canDigestAtRest;

        public void StepHunger(DigestionComponent digestion = null)
        {
            if (stats == null || stats.IsDisposed || !(stats.MaxEnergy > 0f)) return;
            float energy = stats.En;
            canDigestAtRest = false;
            if (digestion != null)
            {
                ref readonly var r = ref SimulationRules.Frame;
                if (r.MealForecastSeconds > 0f)
                {
                    var tuning = Tuning;
                    float cost = r.BasalEnergyDrain * tuning.BasalDrainMul;
                    energy += digestion.Forecast(r.MealForecastSeconds, false, tuning.DigestionMul, cost, in r);
                    canDigestAtRest = digestion.Forecast(r.MealForecastSeconds, true, tuning.DigestionMul, cost, in r) > 0f;
                }
            }
            IsHungry = InstinctBits.HungerLatch(IsHungry, energy / stats.MaxEnergy, genes.HungerOn, genes.HungerOff);
        }

        public bool InPanic => panic;

        public void NoteAttacker(EntityModel source)
        {
            if (source == null) return;
            attacker   = source;
            attackTime = SimulationClock.TimeD;
        }

        public void ReportHazard(float2 source, in SimulationRules.RulesFrame r)
        {
            hazardSource = source;
            hazardUntil  = SimulationClock.TimeD + r.WarnWindow;
        }

        // The agents' order of threats: the attacker where it is now, then the hazard.
        private bool TryGetThreat(in SimulationRules.RulesFrame r, out float2 source)
        {
            double now = SimulationClock.TimeD;
            if (attacker != null && !attacker.IsDisposed && !attacker.IsDeathPending && now - attackTime < r.WarnWindow)
            {
                source = attacker.Position2D;
                return true;
            }
            attacker = null;
            source   = hazardSource;
            return now < hazardUntil;
        }

        // The panic of a body that no reflex moves: standing or walking up to the threat is holding the flight back, at the price
        // agents pay for it. Returns the energy spent.
        public float StepWill(float2 here, float dt, float stress, float stressEffect, in SimulationRules.RulesFrame r, out float addedStress)
        {
            addedStress = 0f;
            bool   moved = hasLastStep;
            float2 from  = lastStep;
            hasLastStep = true;
            lastStep    = here;
            if (stats == null || stats.IsDisposed || !(stats.Hp > 0f)) return 0f;

            var   nest   = Nest;
            float danger = nest != null ? math.saturate(nest.FieldAt(ColonyChannel.Danger, here)) : 0f;
            panic = InstinctBits.PanicLatch(panic, stats.Hp / stats.MaxHealth, math.max(danger, stress * r.PanicStressWeight),
                genes.PanicHp, genes.PanicDanger, r.PanicHpRelease, r.PanicDangerRelease);

            if (!r.WillEnabled || !panic || !moved || !TryGetThreat(in r, out float2 source)) return 0f;
            if (math.distancesq(here, source) > math.distancesq(from, source)) return 0f;

            float force = CreatureCore.WillForce(InstinctBits.Slot(in r.WillForce, InstinctBits.Panic), stressEffect, in r);
            float spent = CreatureCore.PayWill(stats, force, dt, in r, out addedStress, Practice.WillCost);
            if (spent > 0f) PracticeTime.Will(this, dt);
            return spent;
        }

        public bool RestBlockedByHunger()
        {
            if (stats == null || stats.IsDisposed) return true;
            if (canDigestAtRest) return false;
            return CreatureCore.RestBlockedByHunger(stats.En, stats.MaxEnergy, IsHungry, genes.HungerOn, genes.HungryRest);
        }

        public float ReproduceEnergyCost => Express().ReproduceEnergyCost;
        public float ReproduceHealthCost => Express().ReproduceHealthCost;
        public float DetectionRadius => Express().DetectionRadius;

        public void Configure(in GeneticParameters bodyGenes, float age, uint mateLoci, StatsComponent bodyStats,
            MortalityComponent bodyMortality, VirologyComponent bodyVirology, SimulationRules rules)
        {
            genes = bodyGenes;
            TimeAlive = math.max(age, 0f);
            MateLoci = mateLoci;
            stats = bodyStats;
            mortality = bodyMortality;
            virology = bodyVirology;
            MaxAge = CreatureCore.MaxAge(in genes, rules.BaseMaxAge);
            Senescence = CreatureCore.Senescence(AgeFraction, SimulationRules.Frame);
            residence.Reset();
            AtNest = false;
            IsHungry = false;
            attacker = null;
            hazardUntil = 0d;
            panic = false;
            hasLastStep = false;
            stance = default;
            attackReadyTime = 0d;
            struckTime = double.NegativeInfinity;
            courtUntil = 0d;
            nextTaskPost = 0d;
            StoredTotal = 0f;
            Fitness = new FitnessComponent();
        }

        public void BindSkills(PlayerSkillGraph graph) => skillGraph = graph;

        public void BindBirthReport(Action<byte> report) => birthReport = report;

        public void ReportBirth(byte outcome) => birthReport?.Invoke(outcome);

        public void BindTuning(in EntityTuning tuning) => baseTuning = tuning;

        public void AssignId(int id) => EntityId = id;

        public void SetLineage(int parentId, int mateId, uint loci)
        {
            ParentId = parentId;
            MateId = mateId;
            MateLoci = loci;
        }

        public void SetPosition(Vector3 value) => position = value;

        public void SetColony(ColonyState colony)
        {
            Colony = colony;
            AtNest = false;
            residence.Reset();
        }

        public bool StepAtNest(float2 p, in SimulationRules.RulesFrame r)
        {
            AtNest = Colony != null && !Colony.IsWild && CreatureCore.AtNest(Colony.Nest, p, AtNest, in r);
            return AtNest;
        }

        public void NoteEaten() => Fitness.Register(EntityModel.FitnessEvent.FoodEaten, 0f);

        public void StepSeedGut(float dt, ChunkFoodIndex index, EnergyLedger energy, float2 at)
        {
            if (energy == null || index == null || !CreatureCore.SeedDue(ref Gut, dt)) return;
            CreatureCore.DropSeed(ref Gut, at, index, true, ref energy.Flows);
        }

        public void DropHeldSeed(ChunkFoodIndex index, EnergyLedger energy, float2 at, bool plant)
        {
            if (!Gut.Held || energy == null) return;
            CreatureCore.DropSeed(ref Gut, at, index, plant, ref energy.Flows);
        }

        public void RecordStored(float amount) => StoredTotal += math.max(0f, amount);

        public bool StepAge(float dt, in SimulationRules.RulesFrame r)
        {
            TimeAlive += dt;
            Senescence = CreatureCore.Senescence(AgeFraction, in r);
            return CreatureCore.CheckAgeDeath(TimeAlive, MaxAge, stats, mortality);
        }

        public float UpkeepMul(in SimulationRules.RulesFrame r)
            => CreatureCore.SenescenceUpkeepMul(Senescence, in r) * CreatureCore.GrowthUpkeepMul(TimeAlive, in r);

        public float SpeedMul(in SimulationRules.RulesFrame r)
            => math.max(CreatureCore.SenescenceSpeedMul(Senescence, in r), r.MinSpeedMul);

        public float EatYield(FoodKind kind, in SimulationRules.RulesFrame r)
            => CreatureCore.EatYield(in genes, kind, Senescence, in r);

        public bool TryMark(byte kind, float2 position, WarmthField field, double now, in SimulationRules.RulesFrame r)
            => kind == ColonyMarks.Danger
                ? IsAvailable && ColonyMarks.TryWarn(Colony, position, ref nextTaskPost, now, in r)
                : TryPostTask((TaskKind)kind, position, field, now, in r);

        public bool TryPostTask(TaskKind kind, float2 position, WarmthField field, double now, in SimulationRules.RulesFrame r)
            => IsAvailable && ColonyTaskBoard.TryPost(Colony, kind, position, field, ref nextTaskPost, now, in r);

        public void NoteCourt(double now, in SimulationRules.RulesFrame r) => courtUntil = now + r.CourtHoldSeconds;

        public void ClearCourt() => courtUntil = 0d;

        public ColonyState StepResidence(ColonyRegistry colonies, float2 p, float dt, in SimulationRules.RulesFrame r)
        {
            if (Colony != null) return null;
            return CreatureCore.StepResidence(ref residence, colonies, p, dt, in r, out ColonyState joined) ? joined : null;
        }

        public void MarkPresence(float2 p, float dt, in SimulationRules.RulesFrame r)
        {
            if (Colony != null && !Colony.IsWild) ColonyMarks.Presence(Colony.Nest, p, dt, false, in r);
        }

        public void MarkFood(ChunkFoodIndex foodIndex, float2 p, float dt, in SimulationRules.RulesFrame r)
        {
            if (foodIndex == null || Colony == null || Colony.IsWild) return;
            if (!foodIndex.TryFindNearestFood(p.x, p.y, DetectionRadius, out long cell, out _, Colony.ColonyId)) return;
            MarkFoodAt(ChunkFoodIndex.CellCenter(cell), dt, in r);
        }

        public bool StrikeCritter(ChunkFoodIndex foodIndex, float2 p, in SimulationRules.RulesFrame r, out float energy)
        {
            var tuning = Express();
            if (!CreatureCore.StrikeCritter(foodIndex, p, in tuning, in r, out energy, in hand)) return false;
            NoteBlowLanded();
            return true;
        }

        // What the server knows to be in the hands, a unit its stock holds.
        public HeldThing Hand => hand;

        public void SetHand(in HeldThing thing) => hand = thing;

        public void BindHandBreak(Action report) => handBroke = report;

        public void NoteBlowLanded()
        {
            if (hand.IsWeapon) Train(SkillEvent.Tool);
            if (hand.BlowBreaks(RavineRandom.RangeFloat() / Practice.ToolWear)) handBroke?.Invoke();
        }

        public void StepFlame(WarmthField warmth, EnergyLedger energy, float2 p, float dt, in SimulationRules.RulesFrame r)
        {
            if (hand.IsFlame && CreatureCore.StepHeldFlame(warmth, energy, p, in hand, dt, RavineRandom.RangeFloat(), in r, Practice.FlameEfficiency)) handBroke?.Invoke();
        }

        public void MarkFoodAt(float2 foodPos, float dt, in SimulationRules.RulesFrame r)
        {
            if (Colony != null && !Colony.IsWild) ColonyMarks.Food(Colony.Nest, foodPos, dt, in r);
        }

        public void MarkSickness(float2 p, float dt, in SimulationRules.RulesFrame r)
        {
            if (Colony == null || Colony.IsWild || virology == null) return;
            virology.TryGetViralInputs(out float load, out _, out _);
            if (ColonyMarks.IsSick(virology.Modifiers.Fever, load, in r)) ColonyMarks.Sickness(Colony.Nest, p, dt, in r);
        }

        public void MarkHazard(float2 p, float intensity, in SimulationRules.RulesFrame r)
        {
            if (Colony != null && !Colony.IsWild) ColonyMarks.Hazard(Colony.Nest, p, intensity, in r);
        }

        public void MarkHarm(float2 p, float amount, in SimulationRules.RulesFrame r)
        {
            if (Colony == null || Colony.IsWild || stats == null) return;
            ColonyMarks.Harm(Colony.Nest, p, amount, stats.MaxHealth, Colony.Nest.Contains(p), in r);
        }

        private HeldThing[] _worn = System.Array.Empty<HeldThing>();
        private int _wornCount;
        private EquipmentLoadout _equipment = EquipmentLoadout.Neutral;
        private System.Action<ObjectInfo, ItemQuality> _equipmentBroke;

        public const int MaxEquipmentSlots = 16;
        public ref readonly EquipmentLoadout Equipment => ref _equipment;

        public void BindEquipmentBreak(System.Action<ObjectInfo, ItemQuality> handler) => _equipmentBroke = handler;

        public void SetEquipment(System.ReadOnlySpan<HeldThing> worn)
        {
            if (worn.Length > MaxEquipmentSlots) worn = worn[..MaxEquipmentSlots];
            if (_worn.Length < worn.Length) _worn = new HeldThing[MaxEquipmentSlots];
            _wornCount = worn.Length;
            for (int i = 0; i < worn.Length; i++) _worn[i] = worn[i];
            _equipment = EquipmentLoadout.Combine(worn);
        }

        public void StepEquipmentCold(float dt, bool coldExposed, System.Func<float> roll = null)
        {
            if (!coldExposed || !(dt > 0f) || _wornCount == 0) return;
            for (int i = _wornCount - 1; i >= 0; i--)
            {
                HeldThing piece = _worn[i];
                float sample = roll != null ? roll() : RavineRandom.RangeFloat();
                if (!EquipmentLoadout.ColdBreaks(in piece, dt, sample)) continue;
                RemoveWornAt(i);
                _equipmentBroke?.Invoke(piece.Info, piece.Quality);
            }
        }

        public void WearEquipmentOnHit(System.Func<float> roll = null)
        {
            if (_wornCount == 0) return;
            for (int i = _wornCount - 1; i >= 0; i--)
            {
                HeldThing piece = _worn[i];
                float sample = roll != null ? roll() : RavineRandom.RangeFloat();
                if (!EquipmentLoadout.HitBreaks(in piece, sample)) continue;
                RemoveWornAt(i);
                _equipmentBroke?.Invoke(piece.Info, piece.Quality);
            }
        }

        private void RemoveWornAt(int index)
        {
            int last = --_wornCount;
            _worn[index] = _worn[last];
            _worn[last] = default;
            _equipment = EquipmentLoadout.Combine(new System.ReadOnlySpan<HeldThing>(_worn, 0, _wornCount));
        }

        // A blow by the law of EntityModel.TakeDamage: rest at the nest, skills, and worn equipment soften it, a foreign attacker raises the pressure of the colony.
        public float TakeHit(float amount, ColonyState attacker, bool resting, in SimulationRules.RulesFrame r)
        {
            if (!(amount > 0f) || !IsAvailable) return 0f;
            if (resting && AtNest) amount *= r.NestRestDamageMul;
            amount = CreatureCore.MitigateDamage(amount * Modifiers.DamageTaken, _equipment.DamageMul);
            WearEquipmentOnHit();

            mortality.NoteHarm(DeathCause.Killed, stats.Hp - amount);
            if (Colony != null && !ReferenceEquals(attacker, Colony))
                Colony.RaisePressure(amount / math.max(stats.MaxHealth, 1e-3f) * r.PressureFromDamage);
            MarkHarm(new float2(position.x, position.z), amount, in r);
            // Last: a death may hand the body over to an heir at once.
            stats.Hp -= amount;
            return amount;
        }

        public static EntityTuning Express(in EntityTuning source, in GeneticParameters bodyGenes, PlayerSkillGraph graph)
        {
            var role = CasteModifiers.For(Caste.Worker);
            if (graph != null) return EntityTuning.Express(in source, in bodyGenes, in role, in graph.Modifiers);
            return EntityTuning.Express(in source, in bodyGenes, in role);
        }

        private EntityTuning Express() => Express(in baseTuning, in genes, skillGraph);

        public EntityTuning Tuning => Express();

        public void Dispose() { }
    }
}
