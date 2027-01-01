using System;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using TheRavine.EntityControl.Virology;
using TheRavine.EntitySystem.Biosphere;

namespace TheRavine.EntitySystem.Critters
{
    public sealed class CritterSystem : IDisposable
    {
        private static readonly ProfilerMarker TickMarker = new("CritterSystem.Tick");
        private static readonly ProfilerMarker ResolveMarker = new("CritterSystem.Resolve");
        private static readonly ProfilerMarker SyncMarker = new("CritterSystem.Sync");
        private static readonly ProfilerMarker ReseedMarker = new("CritterSystem.Reseed");
        private static readonly ProfilerMarker ScheduleMarker = new("CritterSystem.Schedule");
        private static readonly ProfilerMarker WaitMarker = new("CritterSystem.Wait");
        private static readonly ProfilerMarker FinishMarker = new("CritterSystem.Finish");
        private static readonly ProfilerMarker ViewMarker = new("CritterSystem.View");
        private static readonly ProfilerMarker PredationMarker = new("CritterSystem.Predation");
        private static readonly ProfilerMarker FeedingMarker = new("CritterSystem.Feeding");
        private static readonly ProfilerMarker ReachMarker = new("CritterSystem.Reach");
        private static readonly ProfilerMarker VirologyMarker = new("CritterSystem.Virology");
        private static readonly ProfilerMarker ReproductionMarker = new("CritterSystem.Reproduction");
        private static readonly ProfilerMarker TreadMarker = new("CritterSystem.Tread");
        private static readonly ProfilerMarker LeaversMarker = new("CritterSystem.Leavers");
        private static readonly ProfilerMarker RecountMarker = new("CritterSystem.Recount");

        private readonly ICritterEnvironment _env;
        private readonly EnergyLedger _ledger;
        private readonly SimulationRules.CritterSpeciesRule[] _species;
        private readonly int _speciesCount;
        private readonly CritterStore _store;
        private readonly CritterWorld _world;
        private readonly NativeArray<float> _templates;
        private NativeArray<float2> _observers;
        private readonly NearChunks _near = new();
        private NativeArray<int2>  _batchCell;
        private NativeArray<float> _batchA;
        private NativeArray<float> _batchB;
        private NativeArray<float> _batchSeconds;
        private NativeArray<float> _batchGround;
        private NativeArray<int>   _batchIndex;
        // The lists of the pass jobs, one row per critter at most.
        private NativeArray<int>   _attackers;
        private NativeArray<int>   _eaters;
        private NativeArray<CritterGenes> _eaterGenes;
        private NativeArray<byte>  _eaterMeals;
        private NativeArray<byte>  _eaterBites;
        private NativeArray<float3> _nests;
        private NativeArray<int>   _guts;
        private NativeArray<int>   _breeders;
        private NativeArray<int>   _leavers;
        private NativeArray<int>   _passCounts;
        private NativeArray<float> _drained;
        private NativeArray<int>   _chunkCount;
        private NativeArray<int>   _chunkSpecies;
        private NativeArray<int>   _speciesTotal;
        private NativeArray<CritterTotals> _totals;
        private readonly float[] _weights;
        private GrazeResult[] _graze = new GrazeResult[64];
        private NativeArray<float2> _flightAt;
        private float _energyStock;
        private const float BlockUnits = 8f * TheRavine.Generator.MapGenerator.TerrainScale;

        private float _lastTick = float.NaN;
        private float _lastFood = float.NegativeInfinity;
        private bool _foodStale = true;
        private bool _gridDirty = true;
        private bool _pending;
        private JobHandle _handle;
        private int _pendingCount;
        private float _pendingDt;
        private CritterParams _pendingParams;
        private bool _disposed;
        private CritterView _view;

        public long Born { get; private set; }
        public long DiedHunger { get; private set; }
        public long DiedAge { get; private set; }
        public long KilledByCritter { get; private set; }
        public long KilledByCreature { get; private set; }
        public long Attacks { get; private set; }
        public long Seeded { get; private set; }
        public long Despawned { get; private set; }
        public long DiedToxic { get; private set; }
        public long WoodBites { get; private set; }
        public long WoodRemoved { get; private set; }
        public long StoneBites { get; private set; }
        public long StoneRemoved { get; private set; }
        public long ViralTransmissions { get; private set; }
        public long ViralEmergences { get; private set; }
        public int InfectedCount { get; private set; }

        public int Count => _store.Count;
        public float EnergyStock => _energyStock + _env.GrazeInTransit;
        public float MeanEnergy { get; private set; }
        public float DietPlantMean { get; private set; }
        public float DietFruitMean { get; private set; }
        public float DietMeatMean { get; private set; }
        public float SpeedMeatMean { get; private set; }
        public float SpeedPlantMean { get; private set; }
        public float LegShare { get; private set; }
        public int SpeciesAlive { get; private set; }
        public int[] SpeciesCounts { get; }
        public int TickCount { get; private set; }
        public float LastTickTime => _lastTick;
        public CritterStore Store => _store;
        public CritterWorld World => _world;
        public int SpeciesCount => _speciesCount;
        public SimulationRules.CritterSpeciesRule[] Species => _species;

        public CritterSystem(ICritterEnvironment env, EnergyLedger ledger, SimulationRules.CritterSpeciesRule[] species,
            int capacity, int maxObservers)
        {
            _env = env;
            _ledger = ledger;
            _species = species;
            _speciesCount = math.clamp(species.Length, 1, CritterGenome.MaxSpecies);
            _store = new CritterStore(capacity);
            _world = new CritterWorld();
            _templates = new NativeArray<float>(CritterGenome.MaxSpecies * CritterGenome.Count, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            for (int s = 0; s < _speciesCount; s++) CritterGenome.WriteTemplate(in species[s], _templates, s * CritterGenome.Count, SimulationRules.Active.CritterPredatorTurn);
            _observers = new NativeArray<float2>(math.max(maxObservers, 1), Allocator.Persistent, NativeArrayOptions.ClearMemory);
            _weights = new float[CritterGenome.MaxSpecies];
            SpeciesCounts = new int[CritterGenome.MaxSpecies];
            _passCounts = new NativeArray<int>(CritterAfterFeedingJob.Slots, Allocator.Persistent);
            _drained = new NativeArray<float>(1, Allocator.Persistent);
            _speciesTotal = new NativeArray<int>(CritterGenome.MaxSpecies, Allocator.Persistent);
            _totals = new NativeArray<CritterTotals>(1, Allocator.Persistent);
            _nests = new NativeArray<float3>(16, Allocator.Persistent);
        }

        public ICritterObserverSource Observers { get; set; }
        public ChunkFoodCritterEnvironment FoodEnvironment => _env as ChunkFoodCritterEnvironment;

        // True: Step schedules the chain and returns; CompletePending closes the tick.
        // False: Step closes it at once.
        public bool Deferred { get; set; }
        public bool IsPending => _pending;

        public void NoteEcologyTick() => _foodStale = true;

        public static bool TickDue(float dt, float interval) => dt >= interval;

        public void Tick(float now, float ecologyInterval)
        {
            ref readonly var p = ref SimulationRules.Frame.Critters;
            if (!p.Enabled) return;
            if (float.IsNaN(_lastTick)) _lastTick = now;
            float dt = now - _lastTick;
            if (!TickDue(dt, p.TickInterval)) return;
            _lastTick = now;
            if (dt > p.MaxStep) dt = p.MaxStep;

            bool food = _foodStale || now - _lastFood >= ecologyInterval;
            if (food)
            {
                _lastFood = now;
                _foodStale = false;
            }
            Step(dt, in p, food);
        }

        public void Step(float dt, in CritterParams p, bool refreshFood = true)
        {
            if (_disposed || !(dt > 0f)) return;
            CompletePending();
            using var scope = TickMarker.Auto();

            _world.InitialBudget = p.FoundersPerChunk;
            using (SyncMarker.Auto())
            {
                _world.Sync(_env, refreshFood);
                _world.RefreshDanger(_env);
            }

            float seedEnergy = 0f;
            int added;
            using (ReseedMarker.Auto())
                added = CritterReseeder.Reseed(dt, in p, _world, _store, _templates, _species, _speciesCount, _weights, ref seedEnergy);
            if (added > 0)
            {
                Seeded += added;
                _ledger.Flows.CritterSeed += seedEnergy;
            }

            int n = _store.Count;
            if (n > 0)
            {
                _store.EnsureBuckets(_world.BucketCount);
                using (ScheduleMarker.Auto())
                {
                    int observers = 0;
                    int farTicks = Observers != null ? p.FarTicks : 1;
                    if (farTicks > 1) RefreshNear(p.FarDistance);
                    if (Observers != null) observers = math.clamp(Observers.CollectObservers(_observers, _observers.Length), 0, _observers.Length);
                    _handle = ScheduleChain(n, dt, in p, observers, farTicks);
                }
                _pending = true;
                _pendingCount = n;
                _pendingDt = dt;
                _pendingParams = p;
                if (!Deferred) CompletePending();
                return;
            }

            ApplyGrazes(in p, ref _ledger.Flows);
            using (FinishMarker.Auto()) Finish(in p);
            using (ViewMarker.Auto()) UpdateView();
            _gridDirty = true;
            TickCount++;
        }

        // Closes the tick that Step scheduled. Every reader of the store outside the chain must call it first.
        public void CompletePending() => CloseTick(true);

        private void CloseTick(bool view)
        {
            if (!_pending) return;
            _pending = false;

            using (WaitMarker.Auto()) _handle.Complete();
            _handle = default;
            using (ResolveMarker.Auto()) Resolve(_pendingCount, _pendingDt, in _pendingParams);
            using (FinishMarker.Auto()) Finish(in _pendingParams);
            if (view)
                using (ViewMarker.Auto()) UpdateView();
            _gridDirty = true;
            TickCount++;
        }

        private void RefreshNear(float distance)
        {
            int slots = _world.SlotCount;
            var keys = _near.Keys(slots);
            for (int s = 0; s < slots; s++) keys[s] = _world.KeyOfSlot(s);
            _near.Refresh(Observers, slots, distance);
        }

        // Without an observer source every critter lives every tick.
        private JobHandle ScheduleChain(int n, float dt, in CritterParams p, int observers, int farTicks)
        {
            uint seed = (uint)RavineRandom.RangeInt(1, int.MaxValue);
            var view = _world.View;

            var grid = new CritterGridJob
            {
                Cell = _store.Cell, World = view, CellEnd = _store.CellEnd, Items = _store.Items, BucketOf = _store.BucketOf,
                Count = n, Buckets = _world.BucketCount,
            }.Schedule();

            var clock = new CritterClockJob
            {
                BucketOf = _store.BucketOf, Near = _near.Near, Id = _store.Id, Flee = _store.Flee, Intent = _store.Intent,
                Owed = _store.Owed, OwedTicks = _store.OwedTicks, SinceThought = _store.SinceThought, Lived = _store.Lived,
                LivedTicks = _store.LivedTicks, Thinks = _store.Thinks, FarTicks = farTicks, ThinkTicks = p.ThinkTicks,
                Tick = (uint)TickCount, Dt = dt,
            }.Schedule(n, 256, grid);

            var sense = new CritterSenseJob
            {
                Thinks = _store.Thinks,
                Cell = _store.Cell, Pos = _store.Pos, Heading = _store.Heading, Energy = _store.Energy, Age = _store.Age,
                Species = _store.Species, Genome = _store.Genome, CellEnd = _store.CellEnd, Items = _store.Items,
                Observers = _observers, World = view, Sense = _store.Sense, Target = _store.Target, TargetDist = _store.TargetDist,
                P = p, ObserverCount = observers,
            }.Schedule(n, 64, clock);

            var decide = new CritterDecideJob
            {
                Genome = _store.Genome, Sense = _store.Sense, Thinks = _store.Thinks, Output = _store.Output,
            }.Schedule(n, 64, sense);

            var act = new CritterActJob
            {
                Genome = _store.Genome, Sense = _store.Sense, Output = _store.Output, Target = _store.Target,
                Energy = _store.Energy, Cell = _store.Cell, Ground = _store.Ground, Flee = _store.Flee, LegTarget = _store.LegTarget, LegTime = _store.LegTime,
                Heading = _store.Heading, HeadAcc = _store.HeadAcc, StepAcc = _store.StepAcc, StepTo = _store.StepTo,
                WantStep = _store.WantStep, Speed = _store.Speed, Intent = _store.Intent, Lived = _store.Lived,
                LivedTicks = _store.LivedTicks, P = p, Seed = seed,
            }.Schedule(n, 64, decide);

            var step = new CritterStepJob
            {
                World = view, Occupancy = _world.Occupancy, Cell = _store.Cell, Prev = _store.Prev, Pos = _store.Pos,
                Heading = _store.Heading, StepAcc = _store.StepAcc, Speed = _store.Speed, StepTo = _store.StepTo,
                WantStep = _store.WantStep, Moved = _store.Moved, LegTime = _store.LegTime, LegTarget = _store.LegTarget,
                LivedTicks = _store.LivedTicks, Count = n, MaxSteps = p.MaxStepsPerTick,
                OccupiedCells = _world.SlotCount * CritterWorldView.LandCells, Capacity = p.CellCapacity, Seed = seed ^ 0x9E3779B9u,
            }.Schedule(act);

            return new CritterMetabolismJob
            {
                Genome = _store.Genome, Speed = _store.Speed, Energy = _store.Energy, Age = _store.Age,
                Drain = _store.Drain, State = _store.State, Load = _store.Load, Lived = _store.Lived, P = p,
            }.Schedule(n, 64, step);
        }

        private void Resolve(int n, float dt, in CritterParams p)
        {
            ref var flows = ref _ledger.Flows;
            EnsureLists(n);

            ApplyGrazes(in p, ref flows);
            using (PredationMarker.Auto()) Predation(n, in p, ref flows);
            using (FeedingMarker.Auto()) Feeding(n, in p, ref flows);
            using (VirologyMarker.Auto()) Virology(n, dt, in p);

            EnsureBatch(n);
            EnsureFlight(n);
            new CritterAfterFeedingJob
            {
                State = _store.State, Intent = _store.Intent, Energy = _store.Energy, Genome = _store.Genome,
                GutBlock = _store.GutBlock, Moved = _store.Moved, Cell = _store.Cell, Speed = _store.Speed, Ground = _store.Ground,
                Flee = _store.Flee, Pos = _store.Pos, Guts = _guts, Breeders = _breeders, TreadIndex = _batchIndex, TreadCell = _batchCell,
                TreadSpeed = _batchA, TreadBody = _batchB, TreadSeconds = _batchSeconds, Lived = _store.Lived, FledAt = _flightAt, Counts = _passCounts,
                EnergyPerSize = p.EnergyPerSize, TreadSample = p.TreadSample, Seed = (uint)RavineRandom.RangeInt(1, int.MaxValue), Count = n,
            }.Run();

            StepGuts(_passCounts[CritterAfterFeedingJob.GutSlot], ref flows);
            using (ReproductionMarker.Auto()) Reproduction(_passCounts[CritterAfterFeedingJob.BreederSlot], in p, ref flows);
            using (TreadMarker.Auto()) Tread(_passCounts[CritterAfterFeedingJob.TreadSlot]);

            int fled = _passCounts[CritterAfterFeedingJob.FledSlot];
            if (fled > 0) _env.MarkFlight(_flightAt, fled, dt);
        }

        private void EnsureLists(int needed)
        {
            if (_attackers.IsCreated && _attackers.Length >= needed) return;
            int size = math.max(needed, 64);
            if (_attackers.IsCreated) size = math.max(size, _attackers.Length * 2);
            DisposeLists();
            _attackers = new NativeArray<int>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _eaters = new NativeArray<int>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _eaterGenes = new NativeArray<CritterGenes>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _eaterBites = new NativeArray<byte>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _eaterMeals = new NativeArray<byte>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _guts = new NativeArray<int>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _breeders = new NativeArray<int>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _leavers = new NativeArray<int>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        private void DisposeLists()
        {
            if (_attackers.IsCreated) _attackers.Dispose();
            if (_eaters.IsCreated) _eaters.Dispose();
            if (_eaterGenes.IsCreated) _eaterGenes.Dispose();
            if (_eaterBites.IsCreated) _eaterBites.Dispose();
            if (_eaterMeals.IsCreated) _eaterMeals.Dispose();
            if (_guts.IsCreated) _guts.Dispose();
            if (_breeders.IsCreated) _breeders.Dispose();
            if (_leavers.IsCreated) _leavers.Dispose();
        }

        private void EnsureFlight(int needed)
        {
            if (_flightAt.IsCreated && _flightAt.Length >= needed) return;
            int size = math.max(needed, 64);
            if (_flightAt.IsCreated) size = math.max(size, _flightAt.Length * 2);
            if (_flightAt.IsCreated) _flightAt.Dispose();
            _flightAt = new NativeArray<float2>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        private void ApplyGrazes(in CritterParams p, ref EnergyFlows flows)
        {
            int count = _env.TakeGrazeResults(ref _graze);
            if (count == 0) return;

            ref readonly var frame = ref SimulationRules.Frame;
            EnsureBatch(count);
            int dung = 0;
            float undigested = 0f;
            var energy = _store.Energy;
            var grazing = _store.Grazing;
            for (int k = 0; k < count; k++)
            {
                GrazeResult r = _graze[k];
                if (!_store.TryFind(r.Critter, out int i) || _store.State[i] != CritterState.Alive)
                {
                    if (!(r.Energy > 0f)) continue;
                    float kept = _env.ReturnToSoil(r.Position, r.Energy);
                    flows.SoilReturn += kept;
                    flows.CritterDeath += r.Energy - kept;
                    continue;
                }

                grazing[i] = 0;
                var genes = new CritterGenes(_store.Genome, CritterStore.GenomeOffset(i));
                float room = math.max(p.EnergyPerSize * genes.Size - energy[i], 0f);
                float gain = math.min(r.Energy * p.DigestEfficiency * genes.DietCell, room);
                energy[i] += gain;

                float loss = r.Energy - gain;
                if (loss > 0f)
                {
                    undigested += loss;
                    _batchCell[dung] = _store.Cell[i];
                    _batchA[dung] = loss;
                    dung++;
                }

                PayToxin(i, r.Dose, in frame, ref flows);
            }

            if (dung == 0) return;
            float stored = _env.ReturnToSoilBatch(_batchCell, _batchA, dung);
            flows.SoilReturn += stored;
            flows.CritterEat += undigested - stored;
        }

        private void PayToxin(int i, float dose, in SimulationRules.RulesFrame frame, ref EnergyFlows flows)
        {
            float cost = CreatureCore.ToxinCost(dose, in frame);
            if (!(cost > 0f)) return;

            var energy = _store.Energy;
            float paid = math.min(energy[i], cost);
            energy[i] -= paid;
            flows.CritterDrain += paid;
            if (paid >= cost - 1e-6f && energy[i] > 0f) return;
            var state = _store.State;
            if (state[i] == CritterState.Alive) state[i] = CritterState.DeadToxic;
        }

        private void EnsureBatch(int needed)
        {
            if (_batchCell.IsCreated && _batchCell.Length >= needed) return;
            int size = math.max(needed, 64);
            if (_batchCell.IsCreated) size = math.max(size, _batchCell.Length * 2);
            DisposeBatch();
            _batchCell = new NativeArray<int2>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _batchA = new NativeArray<float>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _batchB = new NativeArray<float>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _batchSeconds = new NativeArray<float>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _batchGround = new NativeArray<float>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _batchIndex = new NativeArray<int>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        private void DisposeBatch()
        {
            if (_batchCell.IsCreated) _batchCell.Dispose();
            if (_batchA.IsCreated) _batchA.Dispose();
            if (_batchB.IsCreated) _batchB.Dispose();
            if (_batchSeconds.IsCreated) _batchSeconds.Dispose();
            if (_batchGround.IsCreated) _batchGround.Dispose();
            if (_batchIndex.IsCreated) _batchIndex.Dispose();
        }

        // A walker out of the sample keeps the ground speed it last measured.
        private void Tread(int moved)
        {
            if (moved == 0) return;

            _env.TreadBatch(_batchCell, _batchA, _batchB, _batchSeconds, moved, _batchGround);
            var ground = _store.Ground;
            for (int k = 0; k < moved; k++) ground[_batchIndex[k]] = _batchGround[k];
        }

        private void Predation(int n, in CritterParams p, ref EnergyFlows flows)
        {
            var energy = _store.Energy;
            var state = _store.State;
            new CritterAttackersJob
            {
                Drain = _store.Drain, State = state, Intent = _store.Intent, Attackers = _attackers,
                AttackerCount = _passCounts.GetSubArray(0, 1), Drained = _drained, Count = n,
            }.Run();
            flows.CritterDrain += _drained[0];

            int attackers = _passCounts[0];
            for (int a = 0; a < attackers; a++)
            {
                int i = _attackers[a];
                if (state[i] != CritterState.Alive) continue;
                int j = _store.Target[i];
                if ((uint)j >= (uint)n || j == i || state[j] != CritterState.Alive) continue;
                if (!WithinReach(_store.Cell[i], _store.Cell[j], in p)) continue;

                Attacks++;
                var hunter = new CritterGenes(_store.Genome, CritterStore.GenomeOffset(i));
                var prey = new CritterGenes(_store.Genome, CritterStore.GenomeOffset(j));
                float chance = AttackChance(in p, hunter.Size, prey.Size);
                float tries = TriesOver(_store.LivedTicks[i], ref chance);
                float cost = math.min(energy[i], p.AttackCost * tries);
                energy[i] -= cost;
                flows.CritterDrain += cost;
                if (!(RavineRandom.RangeFloat() < chance)) continue;

                float room = math.max(p.EnergyPerSize * hunter.Size - energy[i], 0f);
                float gain = math.min(energy[j] * p.MeatEfficiency * hunter.DietMeat, room);
                energy[i] += gain;
                energy[j] -= gain;
                state[j] = CritterState.KilledCritter;
            }
        }

        // A step over several ticks holds one try per tick until the first success: the mean number of tries, and the chance of a hit in any.
        public static float TriesOver(int ticks, ref float chance)
        {
            if (ticks <= 1) return 1f;
            if (!(chance > 0f)) return ticks;
            float hit = 1f - math.pow(1f - chance, ticks);
            float tries = hit / chance;
            chance = hit;
            return tries;
        }

        // The cells at resolve time: the target may have stepped away in the same tick.
        public static bool WithinReach(int2 hunter, int2 target, in CritterParams p)
            => CritterHeading.Chebyshev(hunter, target) <= p.ReachCells;

        public static float AttackChance(in CritterParams p, float hunterSize, float preySize)
            => math.saturate(p.AttackBase + p.AttackSlope * math.log(math.max(hunterSize, 1e-3f) / math.max(preySize, 1e-3f)));

        public static float StrikeChance(in CritterParams p, float power, float size)
            => math.saturate(p.StrikeBase + p.StrikeSlope * math.log(math.max(power, 1e-3f) / math.max(size, 1e-3f)));

        private void Feeding(int n, in CritterParams p, ref EnergyFlows flows)
        {
            var energy = _store.Energy;
            var grazing = _store.Grazing;
            var gutBlock = _store.GutBlock;
            var gutTimer = _store.GutTimer;
            var gutEnergy = _store.GutEnergy;
            ref readonly var frame = ref SimulationRules.Frame;
            EnsureBatch(n);
            int dung = 0;
            float undigested = 0f;
            using (ReachMarker.Auto()) _world.RefreshReach(_env);
            int nests = _env.CopyNests(ref _nests);
            new CritterEatersJob
            {
                State = _store.State, Intent = _store.Intent, Energy = energy, Genome = _store.Genome, Pos = _store.Pos, Grazing = grazing,
                World = _world.View, FoodRows = _world.FoodRows, WoodRows = _world.WoodRows, StoneRows = _world.StoneRows,
                Nests = _nests, NestCount = nests, LivedTicks = _store.LivedTicks, SinceSearch = _store.SinceSearch,
                Eaters = _eaters, Genes = _eaterGenes, Meals = _eaterMeals, Bites = _eaterBites,
                EaterCount = _passCounts.GetSubArray(0, 1), P = p, Count = n,
            }.Run();

            int eaters = _passCounts[0];
            for (int e = 0; e < eaters; e++)
            {
                int i = _eaters[e];
                CritterGenes genes = _eaterGenes[e];
                byte meal = _eaterMeals[e];
                int bites = _eaterBites[e];
                bool food = (meal & CritterMeal.Food) != 0;
                bool plant = genes.DietPlant > 0f;
                bool fruit = genes.DietFruit > 0f;
                bool carrion = genes.DietCarrion > 0f;
                bool raid = (meal & CritterMeal.Nest) != 0;
                bool cells = (meal & CritterMeal.Cells) != 0;
                bool wood = (meal & CritterMeal.Wood) != 0;
                bool stone = (meal & CritterMeal.Stone) != 0;

                float nutrition = 0f, share = 0f;
                int origin = FruitOrigin.None;
                bool wasFruit = false;
                bool ate = food && (plant || fruit) && _env.TryEat(_store.Pos[i], plant, fruit, out nutrition, out wasFruit, out origin);
                if (ate) share = wasFruit ? genes.DietFruit : genes.DietPlant;
                else if (food && carrion && _env.TryEatCarrion(_store.Pos[i], out nutrition))
                {
                    ate = true;
                    share = genes.DietCarrion;
                }
                if (!ate && raid && (nutrition = _env.TryRaidNest(_store.Pos[i], bites)) > 0f)
                {
                    ate = true;
                    share = genes.DietPlant;
                }
                if (!ate && wood && _env.TryGnaw(_store.Pos[i], false, out float bitten, out bool felled, bites))
                {
                    ate = true;
                    share = genes.DietWood;
                    nutrition = p.WoodBiteEnergy * bitten * bites;
                    flows.WoodIntake += nutrition;
                    WoodBites += bites;
                    if (felled) WoodRemoved++;
                }
                // Stone is no food: the bite costs energy and pays only through the plants of the richer soil.
                if (!ate && stone && energy[i] > p.StoneBiteCost * bites && _env.TryGnaw(_store.Pos[i], true, out _, out bool crumbled, bites))
                {
                    energy[i] -= p.StoneBiteCost * bites;
                    flows.CritterDrain += p.StoneBiteCost * bites;
                    StoneBites += bites;
                    if (crumbled) StoneRemoved++;
                    continue;
                }
                if (!ate)
                {
                    if (cells && _env.TryQueueGraze(_store.Pos[i], _store.Id[i])) grazing[i] = 1;
                    continue;
                }

                if (_env.TryTakeEatenPayload(out ViralPayload eaten)) Infect(i, ref eaten, _store.Species[i], in p);
                float dose = origin >= 0 ? _env.ToxinOf(origin) : 0f;

                if (origin >= 0)
                {
                    var gut = new SeedGut { Block = gutBlock[i], Timer = gutTimer[i], Energy = gutEnergy[i] };
                    nutrition -= CreatureCore.TakeSeed(ref gut, _env, origin, nutrition, in frame, ref flows);
                    gutBlock[i] = gut.Block;
                    gutTimer[i] = gut.Timer;
                    gutEnergy[i] = gut.Energy;
                }

                float room = math.max(p.EnergyPerSize * genes.Size - energy[i], 0f);
                float gain = math.min(nutrition * p.DigestEfficiency * share, room);
                energy[i] += gain;
                PayToxin(i, dose, in frame, ref flows);

                float loss = nutrition - gain;
                undigested += loss;
                _batchCell[dung] = _store.Cell[i];
                _batchA[dung] = loss;
                dung++;
            }
            if (dung == 0) return;

            float stored = _env.ReturnToSoilBatch(_batchCell, _batchA, dung);
            flows.SoilReturn += stored;
            flows.CritterEat += undigested - stored;
        }

        private void Infect(int i, ref ViralPayload payload, byte host, in CritterParams p)
        {
            var load = _store.Load;
            if (payload.Codons == null || payload.Count <= 0 || load[i] > 0f || _store.State[i] != CritterState.Alive)
            {
                ViralPayloadPool.Release(ref payload);
                return;
            }
            _store.SetStrain(i, ref payload, host);
            load[i] = p.ViralStart;
            ViralTransmissions++;
        }

        private float _emergence;

        // A new strain arises anywhere with the same chance per critter: how numerous a species is, is all that decides who meets it first.
        private void EmergeStrains(int n, float dt, in CritterParams p)
        {
            _emergence += n * p.ViralEmergence * dt;
            while (_emergence >= 1f)
            {
                _emergence -= 1f;
                ProteinAction[] recipe = SimulationRules.Active.CritterViralRecipe;
                int i = RavineRandom.RangeInt(0, n);
                if (!VirologyRuntime.IsReady || recipe == null || recipe.Length == 0
                    || _store.State[i] != CritterState.Alive || _store.Load[i] > 0f) continue;

                var payload = new ViralPayload { Codons = ViralPayloadPool.Rent() };
                payload.Count = StrainComposer.Compose(recipe, payload.Codons, (uint)RavineRandom.RangeInt(1, int.MaxValue));
                payload.StrainId = payload.LineageId = ViralMutator.ComputeStrainId(payload.Codons, payload.Count);
                Infect(i, ref payload, _store.Species[i], in p);
                ViralEmergences++;
            }
        }

        // Candidates are found through the grid built at the start of the tick.
        private void Virology(int n, float dt, in CritterParams p)
        {
            EmergeStrains(n, dt, in p);
            var strain = _store.Strain;
            if (strain == null) return;

            var load = _store.Load;
            var state = _store.State;
            for (int i = 0; i < n; i++)
            {
                if (load[i] <= 0f)
                {
                    if (strain[i].Codons != null) ViralPayloadPool.Release(ref strain[i]);
                    continue;
                }
                if (state[i] != CritterState.Alive || strain[i].Codons == null) continue;

                int2 cell = _store.Cell[i];
                int2 from = (cell - p.ViralContactCells) >> 3, to = (cell + p.ViralContactCells) >> 3;
                for (int bz = from.y; bz <= to.y; bz++)
                for (int bx = from.x; bx <= to.x; bx++)
                {
                    int b = _world.View.BucketOfBlock(bx, bz);
                    if (b >= 0) PassOn(i, cell, b, n, in p);
                }
            }
        }

        private void PassOn(int i, int2 cell, int b, int n, in CritterParams p)
        {
            var strain = _store.Strain;
            var load = _store.Load;
            byte host = _store.StrainHost[i];
            int start = b == 0 ? 0 : _store.CellEnd[b - 1];
            int end = _store.CellEnd[b];
            for (int k = start; k < end; k++)
            {
                int j = _store.Items[k];
                if (j == i || (uint)j >= (uint)n || _store.State[j] != CritterState.Alive || load[j] > 0f) continue;
                if (math.cmax(math.abs(_store.Cell[j] - cell)) > p.ViralContactCells) continue;
                float chance = _store.Species[j] == host ? p.ViralContact : p.ViralContact * p.ViralCross;
                if (!(RavineRandom.RangeFloat() < chance)) continue;

                var copy = new ViralPayload
                {
                    Codons = ViralPayloadPool.Rent(), Count = strain[i].Count,
                    StrainId = strain[i].StrainId, LineageId = strain[i].LineageId,
                };
                Array.Copy(strain[i].Codons, copy.Codons, copy.Count);
                Infect(j, ref copy, _store.Species[j], in p);
            }
        }

        private void StepGuts(int count, ref EnergyFlows flows)
        {
            var block = _store.GutBlock;
            var timer = _store.GutTimer;
            var gutEnergy = _store.GutEnergy;
            for (int k = 0; k < count; k++)
            {
                int i = _guts[k];
                var gut = new SeedGut { Block = block[i], Timer = timer[i], Energy = gutEnergy[i] };
                if (CreatureCore.SeedDue(ref gut, _store.Lived[i])) CreatureCore.DropSeed(ref gut, _store.Pos[i], _env, true, ref flows);
                block[i] = gut.Block;
                timer[i] = gut.Timer;
                gutEnergy[i] = gut.Energy;
            }
        }

        private void ReleaseGut(int i, ref EnergyFlows flows)
        {
            var block = _store.GutBlock;
            if (block[i] < 0) return;
            var gut = new SeedGut { Block = block[i], Timer = _store.GutTimer[i], Energy = _store.GutEnergy[i] };
            CreatureCore.DropSeed(ref gut, _store.Pos[i], _env, false, ref flows);
            block[i] = -1;
        }

        private void Reproduction(int count, in CritterParams p, ref EnergyFlows flows)
        {
            for (int k = 0; k < count; k++)
            {
                if (_store.Count >= p.MaxPopulation) break;
                int i = _breeders[k];

                var genes = new CritterGenes(_store.Genome, CritterStore.GenomeOffset(i));
                float energy = _store.Energy[i];

                if (!_world.TryPlaceNear(_store.Cell[i], p.CellCapacity, out int2 birthCell)) continue;

                float cost = math.min(energy, p.BirthCost);
                float child = (energy - cost) * p.ChildShare;
                byte species = _store.Species[i];

                int c = _store.AddCell(birthCell, (byte)RavineRandom.RangeInt(0, 8), species, child);
                var rng = new Unity.Mathematics.Random((uint)RavineRandom.RangeInt(1, int.MaxValue));
                var genome = _store.Genome;
                CritterGenome.Mutate(genome, CritterStore.GenomeOffset(i), genome, CritterStore.GenomeOffset(c),
                    p.MutationChance, p.MutationSigma, ref rng);

                float capacity = p.EnergyPerSize * genome[CritterStore.GenomeOffset(c) + CritterGenome.IdxSize];
                var energies = _store.Energy;
                float kept = energy - cost - child;
                if (child > capacity)
                {
                    kept += child - capacity;
                    child = capacity;
                    energies[c] = child;
                }
                energies[i] = kept;
                flows.CritterBirth += cost;
                Born++;
            }
        }

        private void Finish(in CritterParams p)
        {
            ref var flows = ref _ledger.Flows;
            EnsureLists(_store.Count);
            using (LeaversMarker.Auto())
            {
                new CritterLeaversJob
                {
                    World = _world.View, State = _store.State, Pos = _store.Pos, Leavers = _leavers,
                    LeaverCount = _passCounts.GetSubArray(0, 1), Count = _store.Count,
                }.Run();

                // Backwards: a swap-back then only ever moves a row that is already settled.
                for (int k = _passCounts[0] - 1; k >= 0; k--)
                {
                    int i = _leavers[k];
                    byte state = _store.State[i];
                    if (state == CritterState.Alive) Despawned++;
                    else Tally(state);
                    ReleaseGut(i, ref flows);
                    Bury(i, in p, ref flows);
                    _store.RemoveSwapBack(i);
                }
            }
            using (RecountMarker.Auto()) Recount();
        }

        private void Tally(byte state)
        {
            switch (state)
            {
                case CritterState.DeadHunger: DiedHunger++; break;
                case CritterState.DeadAge: DiedAge++; break;
                case CritterState.KilledCritter: KilledByCritter++; break;
                case CritterState.KilledCreature: KilledByCreature++; break;
                case CritterState.DeadToxic: DiedToxic++; break;
            }
        }

        private void Bury(int i, in CritterParams p, ref EnergyFlows flows)
        {
            float2 position = _store.Pos[i];
            float energy = _store.Energy[i];
            var strain = _store.Strain;
            bool carries = strain != null && _store.Load[i] > 0f && strain[i].Codons != null;
            ViralPayload payload = default;
            if (carries)
            {
                payload = strain[i];
                strain[i] = default;
            }

            if (!(energy > 0f))
            {
                if (carries) ViralPayloadPool.Release(ref payload);
                return;
            }
            if (energy >= p.CorpseMinEnergy && _env.TryAddCorpse(position, energy, ref payload, carries)) return;
            if (carries) ViralPayloadPool.Release(ref payload);

            float stored = _env.ReturnToSoil(position, energy);
            flows.SoilReturn += stored;
            flows.CritterDeath += energy - stored;
        }

        private void Recount()
        {
            EnsureCounts(ref _chunkCount, _world.ChunkCount.Length);
            EnsureCounts(ref _chunkSpecies, _world.SpeciesCount.Length);
            int n = _store.Count;
            new CritterRecountJob
            {
                World = _world.View, Pos = _store.Pos, Species = _store.Species, Energy = _store.Energy, Load = _store.Load,
                LegTime = _store.LegTime, Genome = _store.Genome, ChunkCount = _chunkCount, ChunkSpecies = _chunkSpecies,
                SpeciesCount = _speciesTotal, Totals = _totals, Count = n,
            }.Run();

            _chunkCount.CopyTo(_world.ChunkCount);
            _chunkSpecies.CopyTo(_world.SpeciesCount);
            _speciesTotal.CopyTo(SpeciesCounts);

            CritterTotals t = _totals[0];
            _energyStock = (float)t.Energy;
            InfectedCount = t.Infected;
            float inv = n > 0 ? 1f / n : 0f;
            MeanEnergy = (float)t.Energy * inv;
            DietPlantMean = (float)t.Plant * inv;
            DietFruitMean = (float)t.Fruit * inv;
            DietMeatMean = (float)t.Meat * inv;
            SpeedMeatMean = t.Meat > 1e-9 ? (float)(t.SpeedMeat / t.Meat) : float.NaN;
            SpeedPlantMean = t.Plant > 1e-9 ? (float)(t.SpeedPlant / t.Plant) : float.NaN;
            LegShare = (float)t.Legs * inv;

            int alive = 0;
            for (int s = 0; s < CritterGenome.MaxSpecies; s++) if (SpeciesCounts[s] > 0) alive++;
            SpeciesAlive = alive;
        }

        private static void EnsureCounts(ref NativeArray<int> array, int length)
        {
            if (array.IsCreated && array.Length == length) return;
            if (array.IsCreated) array.Dispose();
            array = new NativeArray<int>(length, Allocator.Persistent, NativeArrayOptions.ClearMemory);
        }

        private void UpdateView()
        {
            var rules = SimulationRules.Active;
            bool wanted = rules.CritterViewEnabled && Application.isPlaying && !Application.isBatchMode;
            if (wanted && _view == null) _view = CritterView.Create(this, CritterLook.Build(rules));
            else if (!wanted && _view != null) DestroyView();
        }

        private void DestroyView()
        {
            if (_view != null) UnityEngine.Object.Destroy(_view.gameObject);
            _view = null;
        }

        private void EnsureGrid(in CritterParams p)
        {
            if (!_gridDirty || _store.Count == 0) return;
            _store.EnsureBuckets(_world.BucketCount);
            new CritterGridJob
            {
                Cell = _store.Cell, World = _world.View, CellEnd = _store.CellEnd, Items = _store.Items, BucketOf = _store.BucketOf,
                Count = _store.Count, Buckets = _world.BucketCount,
            }.Run();
            _gridDirty = false;
        }

        public bool TryFindNearest(float2 from, float radius, out int index, out float2 position, out float distance)
        {
            index = -1;
            position = default;
            distance = 0f;
            ref readonly var p = ref SimulationRules.Frame.Critters;
            return FindNearest(from, radius, in p, out index, out position, out distance);
        }

        public bool FindNearest(float2 from, float radius, in CritterParams p, out int index, out float2 position, out float distance)
        {
            index = -1;
            position = default;
            distance = 0f;
            if (_disposed) return false;
            CompletePending();
            if (_store.Count == 0) return false;

            EnsureGrid(in p);
            int span = math.clamp((int)math.ceil(radius / BlockUnits), 1, 3);
            int2 cell = CritterStore.CellOf(from);
            int bx = cell.x >> 3, bz = cell.y >> 3;
            var view = _world.View;
            float best = radius * radius;

            for (int dz = -span; dz <= span; dz++)
            for (int dx = -span; dx <= span; dx++)
            {
                int b = view.BucketOfBlock(bx + dx, bz + dz);
                if (b < 0) continue;

                int start = b == 0 ? 0 : _store.CellEnd[b - 1];
                int end = _store.CellEnd[b];
                for (int k = start; k < end; k++)
                {
                    int j = _store.Items[k];
                    if (_store.State[j] != CritterState.Alive) continue;
                    float sq = math.lengthsq(_store.Pos[j] - from);
                    if (sq >= best) continue;
                    best = sq;
                    index = j;
                }
            }

            if (index < 0) return false;
            position = _store.Pos[index];
            distance = math.sqrt(best);
            return true;
        }

        public bool TryStrike(float2 from, float reach, float power, out float energy)
        {
            ref readonly var p = ref SimulationRules.Frame.Critters;
            return TryStrike(from, reach, power, RavineRandom.RangeFloat(), in p, out energy);
        }

        public bool TryStrike(float2 from, float reach, float power, float roll, in CritterParams p, out float energy)
        {
            energy = 0f;
            CompletePending();
            if (!FindNearest(from, reach, in p, out int index, out float2 position, out _)) return false;

            var genes = new CritterGenes(_store.Genome, CritterStore.GenomeOffset(index));
            float size = genes.Size;
            bool spins = genes.DietWood > 0f && genes.DietWood >= p.GnawMinDiet;
            if (!(roll < StrikeChance(in p, power, size))) return false;

            energy = _store.Energy[index];
            if (_world.SlotOf(position, out int slot))
            {
                _world.ChunkCount[slot]--;
                _world.SpeciesCount[slot * CritterGenome.MaxSpecies + _store.Species[index]]--;
            }
            SpeciesCounts[_store.Species[index]]--;
            _energyStock -= energy;
            KilledByCreature++;
            ReleaseGut(index, ref _ledger.Flows);
            Bury(index, in p, ref _ledger.Flows);
            if (spins) LeaveThread(position);
            _store.RemoveSwapBack(index);
            _gridDirty = true;
            return true;
        }

        // What eats wood spins it: whoever strikes it down finds the thread, a creature as well as the player.
        private void LeaveThread(float2 position)
        {
            SimulationRules rules = SimulationRules.Active;
            if (rules.CritterThreadId > 0 && rules.CritterThreadUnits > 0 && RavineRandom.RangeFloat() < rules.CritterThreadChance)
                _env.TryLeaveObject(position, rules.CritterThreadId, rules.CritterThreadUnits);
        }

        public void Dispose()
        {
            if (_disposed) return;
            CloseTick(false);
            _disposed = true;
            DestroyView();
            _store.Dispose();
            _world.Dispose();
            _near.Dispose();
            if (_templates.IsCreated) _templates.Dispose();
            if (_observers.IsCreated) _observers.Dispose();
            DisposeBatch();
            DisposeLists();
            if (_flightAt.IsCreated) _flightAt.Dispose();
            _passCounts.Dispose();
            _drained.Dispose();
            _speciesTotal.Dispose();
            _totals.Dispose();
            _nests.Dispose();
            if (_chunkCount.IsCreated) _chunkCount.Dispose();
            if (_chunkSpecies.IsCreated) _chunkSpecies.Dispose();
        }
    }
}
