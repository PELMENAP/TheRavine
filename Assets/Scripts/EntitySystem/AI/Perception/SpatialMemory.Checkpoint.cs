using TheRavine.Base;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.AI.Perception
{
    public sealed partial class SpatialMemory
    {
        public void Capture(ref PopulationSnapshot.Agent saved)
        {
            float now = SimulationClock.Time;
            saved.RegionSize = _size;
            saved.Regions = Count > 0 ? new PopulationSnapshot.Region[Count] : null;
            for (int i = 0; i < Count; i++)
            {
                ref readonly var c = ref _cells[i];
                saved.Regions[i] = new PopulationSnapshot.Region
                {
                    X = c.Anchor.x, Z = c.Anchor.y, SeenAge = now - c.Seen, TraversalAge = now - c.Traversed,
                    Height = c.Height, Difficulty = c.Difficulty, Cost = c.Cost, Strength = c.Strength,
                    Danger = c.Danger, AlarmAge = now - c.Alarm, Links = c.Links, Visits = c.Visits, Failures = c.Failures
                };
            }
            saved.Landmarks = _placeCount > 0 ? new PopulationSnapshot.Landmark[_placeCount] : null;
            for (int i = 0; i < _placeCount; i++)
            {
                ref readonly var p = ref _places[i];
                saved.Landmarks[i] = new PopulationSnapshot.Landmark
                {
                    X = p.Position.x, Z = p.Position.y, Age = now - p.Seen, Amount = p.Amount, Yield = p.Yield,
                    MissAge = now - p.Missed, Kind = (byte)p.Type, Failures = p.Failures
                };
            }
            saved.Blockages = _failureCount > 0 ? new PopulationSnapshot.Blockage[_failureCount] : null;
            for (int i = 0; i < _failureCount; i++)
            {
                ref readonly var f = ref _failures[i];
                saved.Blockages[i] = new PopulationSnapshot.Blockage
                {
                    X = f.From.x, Z = f.From.y, Dx = (sbyte)(f.To.x - f.From.x), Dz = (sbyte)(f.To.y - f.From.y),
                    Age = now - f.Time, Obstacle = f.Obstacle
                };
            }
        }

        public void Restore(in PopulationSnapshot.Agent saved)
        {
            Invalidate();
            _index.Clear();
            _current = -1;
            _victim = _alternations = 0;
            _course = _lastTurn = default;
            _nextLook = _nextTurn = 0f;
            _history = _visits = _failureCursor = _failureCount = _placeCount = 0;
            HasFood = HasSupply = HasRefuge = false;
            float now = SimulationClock.Time;
            if (saved.Landmarks != null)
                foreach (var m in saved.Landmarks)
                {
                    if (_placeCount == _places.Length) break;
                    _places[_placeCount++] = new Place
                    {
                        Position = new float2(m.X, m.Z), Type = (Kind)m.Kind, Seen = now - m.Age,
                        Amount = m.Amount, Yield = m.Yield, Missed = now - m.MissAge, Failures = m.Failures
                    };
                }
            if (_size != saved.RegionSize) return;
            if (saved.Regions != null)
                foreach (var m in saved.Regions)
                {
                    if (Count == Capacity) break;
                    float2 pos = new float2(m.X, m.Z);
                    if (_index.ContainsKey(Key(pos))) continue;
                    int i = Insert(Key(pos));
                    _cells[i] = new Region
                    {
                        Anchor = pos, Seen = now - m.SeenAge, Traversed = now - m.TraversalAge, Height = m.Height,
                        Difficulty = m.Difficulty, Cost = m.Cost, Strength = m.Strength, Danger = m.Danger,
                        Alarm = now - m.AlarmAge, Links = m.Links, Visits = m.Visits, Failures = m.Failures
                    };
                }
            if (saved.Blockages != null)
                foreach (var m in saved.Blockages)
                {
                    if (_failureCount == _failures.Length) break;
                    int2 from = new int2(m.X, m.Z);
                    _failures[_failureCount++] = new Failure
                    {
                        From = from, To = from + new int2(m.Dx, m.Dz), Time = now - m.Age, Obstacle = m.Obstacle
                    };
                }
        }
    }
}
