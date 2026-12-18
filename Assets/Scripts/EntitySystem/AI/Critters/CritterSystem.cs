using System;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;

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

        private readonly ICritterEnvironment _env;
        private readonly EnergyLedger _ledger;
        private readonly SimulationRules.CritterSpeciesRule[] _species;
        private readonly int _speciesCount;
        private readonly CritterStore _store;
        private readonly CritterWorld _world;
        private readonly NativeArray<float> _templates;
        private NativeArray<float2> _observers;
        private readonly float[] _weights;
        private readonly int[] _seen = new int[25];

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
        public long Seeded { get; private set; }
        public long Despawned { get; private set; }

        public int Count => _store.Count;
        public float EnergyStock { get; private set; }
        public float MeanEnergy { get; private set; }
        public float DietPlantMean { get; private set; }
        public float DietFruitMean { get; private set; }
        public float DietMeatMean { get; private set; }
        public int SpeciesAlive { get; private set; }
        public int[] SpeciesCounts { get; }
        public int TickCount { get; private set; }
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
            for (int s = 0; s < _speciesCount; s++) CritterGenome.WriteTemplate(in species[s], _templates, s * CritterGenome.Count);
            _observers = new NativeArray<float2>(math.max(maxObservers, 1), Allocator.Persistent, NativeArrayOptions.ClearMemory);
            _weights = new float[CritterGenome.MaxSpecies];
            SpeciesCounts = new int[CritterGenome.MaxSpecies];
        }

        public ICritterObserverSource Observers { get; set; }

        // True: Step schedules the chain and returns; CompletePending closes the tick. False: Step closes it at once.
        public bool Deferred { get; set; }
        public bool IsPending => _pending;

        // The ecology tick ran: the next critter tick refreshes its food snapshot.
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
            using (SyncMarker.Auto()) _world.Sync(_env, refreshFood);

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
                using (ScheduleMarker.Auto())
                {
                    int observers = 0;
                    if (Observers != null) observers = math.clamp(Observers.CollectObservers(_observers, _observers.Length), 0, _observers.Length);
                    _handle = ScheduleChain(n, dt, in p, observers);
                }
                _pending = true;
                _pendingCount = n;
                _pendingDt = dt;
                _pendingParams = p;
                if (!Deferred) CompletePending();
                return;
            }

            using (FinishMarker.Auto()) Finish(in p);
            using (ViewMarker.Auto()) UpdateView();
            _gridDirty = true;
            TickCount++;
        }

        // Closes the tick that Step scheduled: waits for the chain, then books the managed resolution.
        // Every reader of the store outside the chain calls it first; with nothing pending it does nothing.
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

        private JobHandle ScheduleChain(int n, float dt, in CritterParams p, int observers)
        {
            float invCell = 1f / p.SenseRadius;
            uint seed = (uint)RavineRandom.RangeInt(1, int.MaxValue);
            var view = _world.View;

            var grid = new CritterGridJob
            {
                Pos = _store.Pos, CellEnd = _store.CellEnd, Items = _store.Items, BucketOf = _store.BucketOf,
                Count = n, Mask = _store.Mask, InvCell = invCell,
            }.Schedule();

            var sense = new CritterSenseJob
            {
                Pos = _store.Pos, Heading = _store.Heading, Energy = _store.Energy, Age = _store.Age,
                Species = _store.Species, Genome = _store.Genome, CellEnd = _store.CellEnd, Items = _store.Items,
                Observers = _observers, World = view, Sense = _store.Sense, Target = _store.Target, TargetDist = _store.TargetDist,
                P = p, ObserverCount = observers, Mask = _store.Mask, InvCell = invCell,
            }.Schedule(n, 64, grid);

            var decide = new CritterDecideJob
            {
                Genome = _store.Genome, Sense = _store.Sense, Output = _store.Output,
            }.Schedule(n, 64, sense);

            var act = new CritterActJob
            {
                Genome = _store.Genome, Sense = _store.Sense, Output = _store.Output, Target = _store.Target,
                TargetDist = _store.TargetDist, Energy = _store.Energy, World = view, Pos = _store.Pos,
                Heading = _store.Heading, Speed = _store.Speed, Intent = _store.Intent, P = p, Dt = dt, Seed = seed,
            }.Schedule(n, 64, decide);

            return new CritterMetabolismJob
            {
                Genome = _store.Genome, Speed = _store.Speed, Energy = _store.Energy, Age = _store.Age,
                Drain = _store.Drain, State = _store.State, P = p, Dt = dt,
            }.Schedule(n, 64, act);
        }

        private void Resolve(int n, float dt, in CritterParams p)
        {
            ref var flows = ref _ledger.Flows;

            float drained = 0f;
            for (int i = 0; i < n; i++) drained += _store.Drain[i];
            flows.CritterDrain += drained;

            Predation(n, in p, ref flows);
            Feeding(n, in p, ref flows);
            Reproduction(n, in p, ref flows);
        }

        private void Predation(int n, in CritterParams p, ref EnergyFlows flows)
        {
            var energy = _store.Energy;
            var state = _store.State;
            for (int i = 0; i < n; i++)
            {
                if (state[i] != CritterState.Alive || (_store.Intent[i] & CritterIntent.Attack) == 0) continue;
                int j = _store.Target[i];
                if ((uint)j >= (uint)n || j == i || state[j] != CritterState.Alive) continue;

                float cost = math.min(energy[i], p.AttackCost);
                energy[i] -= cost;
                flows.CritterDrain += cost;

                var hunter = new CritterGenes(_store.Genome, CritterStore.GenomeOffset(i));
                var prey = new CritterGenes(_store.Genome, CritterStore.GenomeOffset(j));
                if (!(RavineRandom.RangeFloat() < AttackChance(in p, hunter.Size, prey.Size))) continue;

                float room = math.max(p.EnergyPerSize * hunter.Size - energy[i], 0f);
                float gain = math.min(energy[j] * p.MeatEfficiency * hunter.DietMeat, room);
                energy[i] += gain;
                energy[j] -= gain;
                state[j] = CritterState.KilledCritter;
            }
        }

        public static float AttackChance(in CritterParams p, float hunterSize, float preySize)
            => math.saturate(p.AttackBase + p.AttackSlope * math.log(math.max(hunterSize, 1e-3f) / math.max(preySize, 1e-3f)));

        public static float StrikeChance(in CritterParams p, float power, float size)
            => math.saturate(p.StrikeBase + p.StrikeSlope * math.log(math.max(power, 1e-3f) / math.max(size, 1e-3f)));

        private void Feeding(int n, in CritterParams p, ref EnergyFlows flows)
        {
            var energy = _store.Energy;
            for (int i = 0; i < n; i++)
            {
                if (_store.State[i] != CritterState.Alive || (_store.Intent[i] & CritterIntent.Eat) == 0) continue;

                var genes = new CritterGenes(_store.Genome, CritterStore.GenomeOffset(i));
                bool plant = genes.DietPlant > 0f;
                bool fruit = genes.DietFruit > 0f;
                if (!plant && !fruit) continue;
                if (!_env.TryEat(_store.Pos[i], plant, fruit, out float nutrition, out bool wasFruit)) continue;

                float share = wasFruit ? genes.DietFruit : genes.DietPlant;
                float room = math.max(p.EnergyPerSize * genes.Size - energy[i], 0f);
                float gain = math.min(nutrition * p.DigestEfficiency * share, room);
                energy[i] += gain;
                flows.CritterEat += nutrition - gain;
            }
        }

        private void Reproduction(int n, in CritterParams p, ref EnergyFlows flows)
        {
            for (int i = 0; i < n; i++)
            {
                if (_store.Count >= p.MaxPopulation) break;
                if (_store.State[i] != CritterState.Alive || (_store.Intent[i] & CritterIntent.Reproduce) == 0) continue;

                var genes = new CritterGenes(_store.Genome, CritterStore.GenomeOffset(i));
                float energy = _store.Energy[i];
                if (energy < genes.LitterEnergy) continue;

                float cost = math.min(energy, p.BirthCost);
                float child = (energy - cost) * p.ChildShare;
                float2 position = _store.Pos[i];
                byte species = _store.Species[i];

                int c = _store.Add(position, RavineRandom.RangeFloat(0f, math.PI * 2f), species, child);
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
            for (int i = _store.Count - 1; i >= 0; i--)
            {
                byte state = _store.State[i];
                if (state == CritterState.Alive)
                {
                    if (_world.SlotOf(_store.Pos[i], out _)) continue;
                    Despawned++;
                }
                else Tally(state);
                Bury(_store.Pos[i], _store.Energy[i], in p, ref flows);
                _store.RemoveSwapBack(i);
            }
            Recount();
        }

        private void Tally(byte state)
        {
            switch (state)
            {
                case CritterState.DeadHunger: DiedHunger++; break;
                case CritterState.DeadAge: DiedAge++; break;
                case CritterState.KilledCritter: KilledByCritter++; break;
                case CritterState.KilledCreature: KilledByCreature++; break;
            }
        }

        private void Bury(float2 position, float energy, in CritterParams p, ref EnergyFlows flows)
        {
            if (!(energy > 0f)) return;
            if (energy >= p.CorpseMinEnergy && _env.TryAddCorpse(position, energy)) return;

            float stored = _env.ReturnToSoil(position, energy);
            flows.SoilReturn += stored;
            flows.CritterDeath += energy - stored;
        }

        private void Recount()
        {
            _world.ClearCounts();
            Array.Clear(SpeciesCounts, 0, SpeciesCounts.Length);

            double energy = 0.0, plant = 0.0, fruit = 0.0, meat = 0.0;
            int n = _store.Count;
            for (int i = 0; i < n; i++)
            {
                if (_world.SlotOf(_store.Pos[i], out int slot))
                {
                    _world.ChunkCount[slot]++;
                    _world.SpeciesCount[slot * CritterGenome.MaxSpecies + _store.Species[i]]++;
                }
                SpeciesCounts[_store.Species[i]]++;
                energy += _store.Energy[i];

                var genes = new CritterGenes(_store.Genome, CritterStore.GenomeOffset(i));
                plant += genes.DietPlant;
                fruit += genes.DietFruit;
                meat += genes.DietMeat;
            }

            EnergyStock = (float)energy;
            float inv = n > 0 ? 1f / n : 0f;
            MeanEnergy = (float)energy * inv;
            DietPlantMean = (float)plant * inv;
            DietFruitMean = (float)fruit * inv;
            DietMeatMean = (float)meat * inv;

            int alive = 0;
            for (int s = 0; s < CritterGenome.MaxSpecies; s++) if (SpeciesCounts[s] > 0) alive++;
            SpeciesAlive = alive;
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
            new CritterGridJob
            {
                Pos = _store.Pos, CellEnd = _store.CellEnd, Items = _store.Items, BucketOf = _store.BucketOf,
                Count = _store.Count, Mask = _store.Mask, InvCell = 1f / p.SenseRadius,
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
            float invCell = 1f / p.SenseRadius;
            int span = math.clamp((int)math.ceil(radius * invCell), 1, 2);
            int2 cell = (int2)math.floor(from * invCell);
            float best = radius * radius;
            int seenCount = 0;

            for (int dy = -span; dy <= span; dy++)
            for (int dx = -span; dx <= span; dx++)
            {
                int b = BoidHash.Bucket(cell + new int2(dx, dy), _store.Mask);
                bool dup = false;
                for (int k = 0; k < seenCount; k++) if (_seen[k] == b) { dup = true; break; }
                if (dup) continue;
                if (seenCount < _seen.Length) _seen[seenCount++] = b;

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

            float size = new CritterGenes(_store.Genome, CritterStore.GenomeOffset(index)).Size;
            if (!(roll < StrikeChance(in p, power, size))) return false;

            energy = _store.Energy[index];
            if (_world.SlotOf(position, out int slot))
            {
                _world.ChunkCount[slot]--;
                _world.SpeciesCount[slot * CritterGenome.MaxSpecies + _store.Species[index]]--;
            }
            SpeciesCounts[_store.Species[index]]--;
            EnergyStock -= energy;
            KilledByCreature++;
            Bury(position, energy, in p, ref _ledger.Flows);
            _store.RemoveSwapBack(index);
            _gridDirty = true;
            return true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            CloseTick(false);
            _disposed = true;
            DestroyView();
            _store.Dispose();
            _world.Dispose();
            if (_templates.IsCreated) _templates.Dispose();
            if (_observers.IsCreated) _observers.Dispose();
        }
    }
}
