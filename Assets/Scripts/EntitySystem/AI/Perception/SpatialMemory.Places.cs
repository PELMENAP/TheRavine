using Unity.Mathematics;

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

        public bool Expected(float2 target, bool food)
        {
            for (int i = 0; i < _placeCount; i++)
            {
                ref readonly var p = ref _places[i];
                if (p.Type == Kind.Warmth || p.Type == Kind.Shelter || (p.Type == Kind.Food) != food) continue;
                if (p.Position.Equals(target) && Value(in p) >= SimulationRules.Frame.SpatialMinConfidence) return true;
            }
            return false;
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
        public void Select(float2 self, float foodClear, float objectClear, PointsOfInterestComponent points)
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
                if (!rest && p.Seen < SimulationClock.Time && distance < (edible ? foodClear : objectClear))
                {
                    p.Missed = SimulationClock.Time;
                    p.Failures = (byte)math.min(byte.MaxValue, p.Failures + 1);
                    Misses++;
                    if (edible) points?.ReportEmpty(in p.Position);
                    continue;
                }
                if (distance <= r.DirectionMinDistance) continue;
                float need = edible ? _needs.Food + _needs.Hunger : rest ? _needs.Cold : p.Type == Kind.Fuel ? _needs.Fuel : _needs.Material;
                float cost = distance;
                if (!rest && _needs.Return) cost += math.distance(p.Position, _needs.Home) * r.SpatialReturnCost;
                if (_index.TryGetValue(Key(p.Position), out int j))
                    cost *= 1f + Risk(j) * r.SpatialRiskCost + _cells[j].Cost * Confidence(j) * r.SpatialEnergyCost;
                float score = confidence * (1f + need + p.Yield) / (1f + math.max(0f, cost) / _size);
                if (edible)
                {
                    if (score > food) { food = score; Food = p.Position; }
                }
                else if (rest)
                {
                    if (score > refuge) { refuge = score; Refuge = p.Position; }
                }
                else if (score > supply) { supply = score; Supply = p.Position; }
            }
            HasFood = food > 0f;
            HasSupply = supply > 0f;
            HasRefuge = refuge > 0f && _needs.Cold > 0f;
        }
    }
}
