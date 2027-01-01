using Unity.Mathematics;
using Unity.Profiling;
using TheRavine.Generator;
using TheRavine.Base;

namespace TheRavine.EntitySystem.AI.Perception
{
    // Owned by one live model. Neither a colony nor a motion slot owns these indices.
    public sealed partial class SpatialMemory
    {
        private struct Region
        {
            public float2 Anchor;
            public float Seen, Traversed, Height, Difficulty, Cost, Strength, Danger, Alarm;
            public short Next, First;
            public byte Visits, Failures;
        }

        private struct Failure
        {
            public int2 From, To;
            public float Time;
            public bool Obstacle;
        }

        public struct Needs
        {
            public float Hunger, Injury, Stress, Load, Cold, Food, Fuel, Material;
            public float2 Home;
            public bool Return;
        }

        private static readonly ProfilerMarker ObserveMarker = new ProfilerMarker("SpatialMemory.Observe");
        private readonly Failure[] _failures;
        private readonly int2[] _recent;
        private readonly float _size, _retention, _curiosity, _caution;
        private int _current = -1, _history, _visits, _failureCount, _failureCursor;
        private float _nextLook, _nextTurn;
        private int _alternations, _victim;
        private float2 _lastTurn;
        private float2 _course;
        private bool _changed;
        private Needs _needs;

        public int Discoveries { get; private set; }
        public int FailedMoves { get; private set; }
        public int Misses { get; private set; }
        public int Evictions { get; private set; }
        public float Familiarity => _current < 0 ? 0f : Confidence(_current);
        public float2 Course => _course;
        public bool Looping => _alternations >= math.max(1, SimulationRules.Frame.SpatialLoopLimit);
        public int2 Key(float2 p) => (int2)math.floor(p / _size);

        public SpatialMemory(in GeneticParameters genes, Navigation scheduler = null)
        {
            ref readonly var r = ref SimulationRules.Frame;
            _size = math.max(MapGenerator.TerrainScale, r.SpatialCellSize);
            _retention = Trait(genes.PlanPatience, r.SpatialVariation);
            _curiosity = Trait(genes.DetectionRadiusMul, r.SpatialVariation);
            _caution = Trait(genes.HomeDrive, r.SpatialVariation);
            int n = math.clamp((int)math.round(r.SpatialCapacity * (r.SpatialAdaptiveCapacity ? _retention : 1f)), 1, PopulationSnapshot.MaxRegions);
            Capacity = n;
            _scheduler = scheduler;
            _recent = new int2[math.clamp(r.SpatialHistory, 1, PopulationSnapshot.MaxLandmarks)];
            _failures = new Failure[_recent.Length];
            _places = new Place[math.clamp(r.SpatialLandmarks, 1, PopulationSnapshot.MaxLandmarks)];

        }

        private static float Trait(float gene, float variation)
            => 1f + math.saturate(variation) * (gene - 1f) / (1f + math.abs(gene - 1f));

        public static float Decay(float age, float halfLife)
            => age <= 0f ? 1f : halfLife > 0f ? math.exp(-math.log(2f) * age / halfLife) : 0f;

        public float RetentionBonus = 1f;
        private float Recall(float time, float life) => Decay(SimulationClock.Time - time, life * _retention * RetentionBonus);
        private float Terrain(int i) => Recall(_cells[i].Seen, SimulationRules.Frame.SpatialTerrainLife);
        private float Risk(int i) => _cells[i].Danger * Recall(_cells[i].Alarm, SimulationRules.Frame.SpatialDangerLife);

        private float Confidence(int i)
        {
            ref readonly var r = ref SimulationRules.Frame;
            ref readonly var c = ref _cells[i];
            return math.max(Recall(c.Seen, r.SpatialHalfLife), c.Strength * Recall(c.Traversed, r.SpatialRouteLife));
        }

        public float Known(float2 p) => Find(Key(p), out int i) ? Confidence(i) : 0f;

        private static int2 Offset(int d)
        {
            int k = d < 4 ? d : d + 1;
            return new int2(k % 3 - 1, k / 3 - 1);
        }

        private static int Bit(int2 delta)
        {
            int k = delta.y * 3 + delta.x + 4;
            return 1 << (k < 4 ? k : k - 1);
        }

        private void Disconnect(int slot, int2 key)
        {
            ClearEdges(slot);
            for (int d = 0; d < 8; d++)
                if (Find(key - Offset(d), out int neighbor))
                    ForgetEdge(neighbor, 1 << d);
        }

        private int Insert(int2 key)
        {
            int slot = Count;
            if (slot == Capacity)
            {
                float lowest = float.MaxValue;
                int samples = math.min(Count, math.max(2, SimulationRules.Frame.SpatialEvictionSamples));
                for (int j = 0; j < samples; j++)
                {
                    int i = _victim;
                    _victim = (_victim + 1) % Count;
                    if (i == _current && Capacity > 1) continue;
                    float value = Confidence(i) + Terrain(i) + Risk(i) + _cells[i].Strength * Recall(_cells[i].Traversed, SimulationRules.Frame.SpatialRouteLife);
                    if (value < lowest) { lowest = value; slot = i; }
                }
                int2 old = Key(_cells[slot].Anchor);
                RemoveIndex(old, slot);
                Disconnect(slot, old);
                Invalidate();
                Evictions++;
            }
            else
            {
                Reserve(Count + 1);
                Count++;
            }
            _cells[slot] = default;
            AddIndex(key, slot);
            return slot;
        }

        public void Observe(float2 self, in TerrainSample terrain, float danger, float heat, bool sheltered, in Needs needs, float height = 0f)
        {
            using var scope = ObserveMarker.Auto();
            ref readonly var r = ref SimulationRules.Frame;
            if (math.abs(_needs.Load - needs.Load) + math.abs(_needs.Injury - needs.Injury) + math.abs(_needs.Cold - needs.Cold) > r.SpatialChangeThreshold)
                _changed = true;
            _needs = needs;
            float now = SimulationClock.Time;
            int2 key = Key(self);
            if (key.Equals(_rejected)) _retry = 0f;
            bool entered = _current < 0 || !Key(_cells[_current].Anchor).Equals(key);
            bool sample = entered || now >= _nextLook;
            if (entered && terrain.IsValid)
            {
                int prev = _current;
                int2 from = prev >= 0 ? Key(_cells[prev].Anchor) : key;
                if (!Find(key, out int slot))
                {
                    slot = Insert(key);
                    Discoveries++;
                    _changed = true;
                }
                _current = slot;
                ref var c = ref _cells[_current];
                if (c.Visits > 0 && Terrain(_current) < r.SpatialMinConfidence && Confidence(_current) < r.SpatialMinConfidence)
                {
                    Disconnect(slot, key);
                    c = new Region { Next = c.Next };
                }
                int previous = (_history - 2 + _recent.Length) % _recent.Length;
                bool reversal = _visits >= 2 && _recent[previous].Equals(key);
                _alternations = reversal ? _alternations + 1 : 0;
                if (prev >= 0 && prev != _current && math.cmax(math.abs(key - from)) == 1)
                {
                    Witness(prev, key - from, reversal);
                    ClearFailure(from, key);
                }
                if (!reversal && (prev >= 0 || c.Visits == 0))
                {
                    if (c.Visits > 0)
                    {
                        Revisits++;
                        if (r.SpatialReinforcement)
                            c.Strength = math.lerp(c.Strength * Recall(c.Traversed, r.SpatialRouteLife), 1f, math.saturate(r.SpatialLearning * _retention));
                    }
                    c.Traversed = now;
                    c.Visits = (byte)math.min(byte.MaxValue, c.Visits + 1);
                }
                c.Anchor = self;
                if (_alternations >= math.max(1, r.SpatialLoopLimit))
                {
                    _nextTurn = 0f;
                    _lastTurn = self - _cells[prev].Anchor;
                    _changed = true;
                }
                _recent[_history] = key;
                _history = (_history + 1) % _recent.Length;
                _visits = math.min(_visits + 1, _recent.Length);
            }
            if (_current < 0 || !Key(_cells[_current].Anchor).Equals(key)) return;
            ref var cell = ref _cells[_current];
            if (terrain.IsValid && (sample || math.abs(cell.Difficulty - terrain.MoveCost - terrain.Slope) > r.SpatialChangeThreshold))
            {
                float difficulty = terrain.MoveCost + terrain.Slope;
                if (math.abs(cell.Difficulty - difficulty) > r.SpatialChangeThreshold
                    || math.abs(cell.Height - height) > r.AgentStepUp) _changed = true;
                cell.Difficulty = difficulty;
                cell.Height = height;
                cell.Seen = now;
                _nextLook = now + r.SpatialObservationInterval;
                EnvironmentAt(self, heat, sheltered);
            }
            if (danger > 0f) NoteDanger(self, danger);
            Survey(self);
        }

        public void NoteDanger(float2 self, float danger)
        {
            ref readonly var r = ref SimulationRules.Frame;
            if (Find(Key(self), out int i))
            {
                ref var cell = ref _cells[i];
                float now = SimulationClock.Time;
                float old = Risk(i);
                if (danger > old + r.SpatialChangeThreshold) _changed = true;
                if (danger >= old)
                {
                    cell.Danger = math.saturate(danger);
                    cell.Alarm = now;
                }
            }
        }

        private void ClearFailure(int2 from, int2 to)
        {
            for (int i = _failureCount - 1; i >= 0; i--)
                if (_failures[i].From.Equals(from) && _failures[i].To.Equals(to))
                    _failures[i] = _failures[--_failureCount];
        }

        public bool Avoid(float2 self, float2 target)
        {
            int2 from = Key(self);
            int2 delta = math.clamp(Key(target) - from, new int2(-1), new int2(1));
            if (delta.Equals(int2.zero)) delta = (int2)math.round(math.normalizesafe(target - self));
            return Block(from, from + delta) >= SimulationRules.Frame.SpatialFamiliar;
        }

        public float Block(int2 from, int2 to)
        {
            ref readonly var r = ref SimulationRules.Frame;
            for (int i = 0; i < _failureCount; i++)
            {
                ref readonly var f = ref _failures[i];
                if (f.From.Equals(from) && f.To.Equals(to))
                    return Recall(f.Time, f.Obstacle ? r.SpatialObstacleLife : r.SpatialBlockLife);
            }
            return 0f;
        }

        public void Stuck(float2 self, float2 target)
            => Outcome(self, self, target, new MoveResult(0f, 0f, 0f, false, true));

        public void Outcome(float2 start, float2 self, float2 target, in MoveResult result)
        {
            ref readonly var r = ref SimulationRules.Frame;
            if (result.Unavailable) return;
            int2 from = Key(self);
            if (!Find(from, out int i)) return;
            ref var c = ref _cells[i];
            if (!result.Blocked && (math.distance(start, self) >= r.SpatialProgress || math.distance(target, self) <= r.DirectionMinDistance))
            {
                if (result.Distance > 0f)
                {
                    float cost = math.max(0f, result.CostPerUnit - 1f);
                    c.Cost = math.lerp(c.Cost, cost, math.saturate(r.SpatialLearning));
                    int2 delta = from - Key(start);
                    if (math.cmax(math.abs(delta)) == 1 && Find(Key(start), out int origin))
                    {
                        int n = EdgeAt(origin, Bit(delta));
                        if (n != 0) _edges[n - 1].Cost = math.lerp(_edges[n - 1].Cost, cost, math.saturate(r.SpatialLearning));
                    }
                }
                return;
            }
            int2 to = from + math.clamp(Key(target) - from, new int2(-1), new int2(1));
            if (to.Equals(from)) to = from + (int2)math.round(math.normalizesafe(target - self));
            bool physical = result.Obstacle;
            if (Block(from, to) >= r.SpatialMinConfidence) RepeatedFailures++;
            for (int j = 0; j < _failureCount; j++)
            {
                ref readonly var known = ref _failures[j];
                if (known.From.Equals(from) && known.To.Equals(to) && known.Obstacle && !physical
                    && Recall(known.Time, r.SpatialObstacleLife) >= r.SpatialFamiliar)
                {
                    FailedMoves++;
                    Invalidate();
                    return;
                }
            }
            ClearFailure(from, to);
            int at = _failureCount < _failures.Length ? _failureCount++ : _failureCursor;
            _failureCursor = (at + 1) % _failures.Length;
            _failures[at] = new Failure { From = from, To = to, Time = SimulationClock.Time, Obstacle = result.Obstacle };
            if (physical && !to.Equals(from)) ForgetEdge(i, Bit(to - from));
            c.Failures = (byte)math.min(byte.MaxValue, c.Failures + 1);
            FailedMoves++;
            _nextTurn = 0f;
            Invalidate();
        }

        private bool Recent(int2 key)
        {
            for (int i = 0; i < _visits; i++) if (_recent[i].Equals(key)) return true;
            return false;
        }

        public float2 Escape(float2 self, float2 away)
        {
            ref readonly var r = ref SimulationRules.Frame;
            float2 direction = math.normalizesafe(away);
            float best = float.MinValue;
            float2 pick = direction;
            int2 here = Key(self);
            for (int d = 0; d < 8; d++)
            {
                int2 k = here + Offset(d);
                float2 dir = math.normalize((float2)Offset(d));
                float alignment = math.dot(dir, direction);
                if (alignment <= 0f) continue;
                float score = alignment * r.SpatialEscapeWeight - Block(here, k) * r.SpatialFailureCost;
                if (Usable(k, out int i)) score += Reliability(i) * r.SpatialUnknownCost - Risk(i) * r.SpatialRiskCost;
                if (score > best) { best = score; pick = dir; }
            }
            return pick;
        }

        public float2 Explore(float2 self, float2 heading, float2 preferred = default)
        {
            ref readonly var r = ref SimulationRules.Frame;
            if (SimulationClock.Time < _nextTurn && math.lengthsq(_course) > 0f && math.lengthsq(preferred) == 0f) return _course;
            int2 here = Key(self);
            float best = float.MinValue;
            float2 desire = math.normalizesafe(heading + _course) * r.SpatialPersistence + math.normalizesafe(preferred);
            if (HasFood) desire += math.normalizesafe(Food - self) * _needs.Hunger;
            if (HasSupply) desire += math.normalizesafe(Supply - self) * math.max(_needs.Material, _needs.Fuel);
            if (HasRefuge) desire += math.normalizesafe(Refuge - self) * _needs.Cold;
            if (_alternations >= math.max(1, r.SpatialLoopLimit)) desire += math.normalizesafe(_lastTurn);
            for (int d = 0; d < 8; d++)
            {
                int2 delta = Offset(d);
                int2 k = here + delta;
                float2 dir = math.normalize((float2)delta);
                float novelty = 1f, cost = 0f;
                if (Find(k, out int i))
                {
                    novelty -= Confidence(i);
                    cost = Risk(i) * r.SpatialRiskCost * _caution + Terrain(i) * _cells[i].Difficulty * r.SpatialEnergyCost * (1f + _needs.Load);
                }
                float gain = 0f;
                for (int j = 0; j < 8; j++)
                    if (!Find(k + Offset(j), out int n) || Confidence(n) < r.SpatialMinConfidence) gain++;
                float score = math.dot(desire, dir) + r.SpatialNovelty * _curiosity * (novelty + gain / 8f) - cost
                    - (Recent(k) ? r.SpatialRecentPenalty : 0f) - r.SpatialFailureCost * Block(here, k)
                    + RavineRandom.RangeFloat(-r.SpatialJitter, r.SpatialJitter);
                if (score > best) { best = score; _course = dir; }
            }
            _nextTurn = SimulationClock.Time + r.SpatialIntentSeconds;
            return _course;
        }
    }
}
