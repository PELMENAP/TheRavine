using Unity.Mathematics;
using TheRavine.Generator;
using TheRavine.Extensions;

namespace TheRavine.EntitySystem.AI.Perception
{
    public sealed partial class SpatialMemory
    {
        public enum Kind : byte { Food, Fuel, Material, Stone, Warmth, Shelter }
        private struct Place
        {
            public float2 Position;
            public float Seen, Amount, Yield, Missed;
            public Kind Type;
            public byte Failures;
        }

        private readonly Place[] _places;
        private int _placeCount;
        public bool HasFood { get; private set; }
        public bool HasSupply { get; private set; }
        public bool HasRefuge { get; private set; }
        public float2 Food { get; private set; }
        public float2 Supply { get; private set; }
        public float2 Refuge { get; private set; }

        private float Value(in Place p)
        {
            ref readonly var r = ref SimulationRules.Frame;
            float life = p.Type switch
            {
                Kind.Food => r.SpatialFoodLife,
                Kind.Fuel => r.SpatialFuelLife,
                Kind.Shelter => r.SpatialShelterLife,
                Kind.Warmth => r.SpatialWarmthLife,
                _ => r.SpatialMaterialLife
            };
            if (p.Failures > 0 && SimulationClock.Time - p.Missed < r.SpatialRetrySeconds) return 0f;
            return p.Amount * Recall(p.Seen, life) / (1f + p.Failures);
        }

        public int ResourceVisits { get; internal set; }
        public Kind SupplyKind { get; private set; }
        public Kind? Objective { get; private set; }
        public float2 ExpectedAt { get; private set; }
        public bool SupplyDemand => HasSupply && Demand(SupplyKind) > 0f;
        public bool FoodDemand => _needs.Food > 0f;
        public bool SupplyTrip => Objective == Kind.Fuel || Objective == Kind.Material || Objective == Kind.Stone;

        public void Pursue(Kind kind, float2 target)
        {
            Objective = kind;
            ExpectedAt = target;
        }

        private int _tripSearches;
        public void EndTrip()
        {
            _tripSearches = 0;
            Objective = null;
            _travelling = false;
        }

        private float Demand(Kind kind) => kind switch
        {
            Kind.Food => _needs.Food + _needs.Hunger,
            Kind.Material => _needs.Material,
            Kind.Stone => _needs.Material * SimulationRules.Frame.SpatialStoneNeed,
            Kind.Fuel => _needs.Fuel,
            _ => _needs.Cold
        };

        private float Score(float2 self, in Place p, float confidence)
        {
            ref readonly var r = ref SimulationRules.Frame;
            float cost = math.distance(self, p.Position);
            if (p.Type != Kind.Warmth && p.Type != Kind.Shelter && _needs.Return)
                cost += math.distance(p.Position, _needs.Home) * r.SpatialReturnCost;
            if (Find(Key(p.Position), out int j))
                cost *= 1f + Risk(j) * r.SpatialRiskCost + _cells[j].Cost * Confidence(j) * r.SpatialEnergyCost;
            return confidence * (1f + r.SpatialDemandWeight * Demand(p.Type) + p.Yield) / (1f + math.max(0f, cost) / _size);
        }

        public float Utility(float2 self, float2 target, Kind type)
        {
            for (int i = 0; i < _placeCount; i++)
            {
                ref readonly var p = ref _places[i];
                if (p.Type != type || !p.Position.Equals(target)) continue;
                float confidence = Value(in p);
                if (confidence >= SimulationRules.Frame.SpatialMinConfidence) return Score(self, in p, confidence);
            }
            return 0f;
        }

        public bool Better(float2 self, float2 alternative, Kind type)
            => Objective == type && !alternative.Equals(ExpectedAt)
            && Utility(self, alternative, type) > Utility(self, ExpectedAt, type) * (1f + SimulationRules.Frame.SpatialSwitchMargin);

        private static bool Loaded(MapGenerator map, float2 p)
        {
            if (map == null) return true;
            long world = Position2Int.Pack((int)math.floor(p.x), (int)math.floor(p.y));
            return map.TryGetChunk(MapGenerator.WorldToChunk(world), out var chunk) && chunk != null && !chunk.EcologyPending;
        }

        private float Comfort(int2 key)
        {
            float best = 0f;
            for (int i = 0; i < _placeCount; i++)
            {
                ref readonly var p = ref _places[i];
                if ((p.Type == Kind.Shelter || p.Type == Kind.Warmth) && Key(p.Position).Equals(key))
                    best = math.max(best, Value(in p));
            }
            return best;
        }

        private void EnvironmentAt(float2 self, float heat, bool sheltered)
        {
            Remember(self, Kind.Warmth, heat);
            Remember(self, Kind.Shelter, sheltered ? 1f : 0f);
        }

        public void Remember(float2 pos, Kind kind, float amount = 1f)
        {
            float worst = float.MaxValue;
            int slot = 0;
            for (int i = 0; i < _placeCount; i++)
            {
                ref var p = ref _places[i];
                if (kind == p.Type && (kind == Kind.Warmth || kind == Kind.Shelter ? Key(p.Position).Equals(Key(pos)) : p.Position.Equals(pos)))
                {
                    p.Amount = math.saturate(amount);
                    p.Seen = SimulationClock.Time;
                    p.Position = pos;
                    p.Failures = 0;
                    return;
                }
                if (Objective == p.Type && p.Position.Equals(ExpectedAt)) continue;
                float value = Value(in p);
                if (value < worst) { worst = value; slot = i; }
            }
            if (amount <= 0f) return;
            if (_placeCount < _places.Length) slot = _placeCount++;
            else if (amount < worst) return;
            _places[slot] = new Place { Position = pos, Seen = SimulationClock.Time, Amount = math.saturate(amount), Type = kind };
        }

        public void Collected(float2 pos, float yield)
        {
            for (int i = 0; i < _placeCount; i++)
            {
                ref var p = ref _places[i];
                if (p.Position.Equals(pos) && p.Type != Kind.Shelter && p.Type != Kind.Warmth)
                    p.Yield = math.lerp(p.Yield, math.saturate(yield), math.saturate(SimulationRules.Frame.SpatialLearning));
            }
        }

        // A nearest-only sensor can disprove a closer expectation, never one behind its first hit.
        public void Select(float2 self, float foodClear, float objectClear, PointsOfInterestComponent points, MapGenerator map = null, Kind? observed = null, ChunkFoodIndex foodIndex = null)
        {
            ref readonly var r = ref SimulationRules.Frame;
            float food = 0f, supply = 0f, refuge = 0f;
            for (int i = 0; i < _placeCount; i++)
            {
                ref var p = ref _places[i];
                float confidence = Value(in p);
                if (confidence < r.SpatialMinConfidence) continue;
                float distance = math.distance(self, p.Position);
                bool edible = p.Type == Kind.Food;
                bool rest = p.Type == Kind.Warmth || p.Type == Kind.Shelter;
                if (!rest && p.Seen < SimulationClock.Time && distance < (edible ? foodClear : objectClear)
                    && (edible || ((!SupplyTrip || p.Type == Objective) && (!observed.HasValue || p.Type == observed)))
                    && Loaded(map, p.Position)
                    && (!edible || foodIndex == null || !foodIndex.TryGetKind(ChunkFoodIndex.CellOf(p.Position.x, p.Position.y), out _, out _)))
                {
                    p.Missed = SimulationClock.Time;
                    p.Failures = (byte)math.min(byte.MaxValue, p.Failures + 1);
                    Misses++;
                    if (edible) points?.ReportEmpty(in p.Position);
                    continue;
                }
                if (distance <= r.DirectionMinDistance || Rejected(p.Position)) continue;
                float score = Score(self, in p, confidence);
                if (Objective == p.Type && p.Position.Equals(ExpectedAt)) score *= 1f + r.SpatialSwitchMargin;
                if (edible)
                {
                    if (score > food) { food = score; Food = p.Position; }
                }
                else if (rest)
                {
                    if (score > refuge) { refuge = score; Refuge = p.Position; }
                }
                else if ((!SupplyTrip || p.Type == Objective) && score > supply) { supply = score; Supply = p.Position; SupplyKind = p.Type; }
            }
            HasFood = food > 0f;
            HasSupply = supply > 0f;
            HasRefuge = refuge > 0f && _needs.Cold > 0f;
        }
    }
}
