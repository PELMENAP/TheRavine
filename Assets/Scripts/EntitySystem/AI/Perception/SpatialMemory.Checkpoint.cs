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
                    Danger = c.Danger, AlarmAge = now - c.Alarm, Visits = c.Visits, Failures = c.Failures
                };
            }
            saved.Connections = Connections == 0 ? null : new PopulationSnapshot.Connection[Connections];
            int cursor = 0;
            for (int i = 0; i < Count; i++)
                for (int n = _cells[i].First; n != 0; n = _edges[n - 1].Next)
                {
                    ref readonly var e = ref _edges[n - 1];
                    saved.Connections[cursor++] = new PopulationSnapshot.Connection
                    {
                        Origin = (ushort)i, Direction = (byte)math.tzcnt((uint)e.Bit), Strength = e.Strength,
                        Age = now - e.Time, Cost = e.Cost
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

        private float LandmarkScore(PopulationSnapshot.Landmark m)
        {
            var p = new Place { Seen = SimulationClock.Time - m.Age, Amount = m.Amount, Type = (Kind)m.Kind,
                Failures = m.Failures, Missed = SimulationClock.Time - m.MissAge };
            return Value(in p) * (1f + m.Yield);
        }

        private float Value(PopulationSnapshot.Region m)
        {
            ref readonly var r = ref SimulationRules.Frame;
            return Decay(m.SeenAge, r.SpatialHalfLife * _retention) + m.Strength * Decay(m.TraversalAge, r.SpatialRouteLife * _retention)
                + m.Danger * Decay(m.AlarmAge, r.SpatialDangerLife * _retention);
        }

        public void Restore(in PopulationSnapshot.Agent saved)
        {
            EndTrip();
            Invalidate();
            Connections = 0;
            HasFrontier = false;
            _survey = 0;
            _retry = _surveyAt = 0f;
            _heads.Clear();
            Count = _edgeCount = _freeEdge = 0;
            _current = -1;
            _victim = _alternations = 0;
            _course = _lastTurn = default;
            _nextLook = _nextTurn = 0f;
            _history = _visits = _failureCursor = _failureCount = _placeCount = 0;
            HasFood = HasSupply = HasRefuge = false;
            float now = SimulationClock.Time;
            var landmarks = saved.Landmarks;
            if (landmarks != null && landmarks.Length > _places.Length)
            {
                landmarks = (PopulationSnapshot.Landmark[])landmarks.Clone();
                System.Array.Sort(landmarks, (a, b) => LandmarkScore(b).CompareTo(LandmarkScore(a)));
            }
            if (landmarks != null)
                foreach (var m in landmarks)
                {
                    if (_placeCount == _places.Length) break;
                    _places[_placeCount++] = new Place
                    {
                        Position = new float2(m.X, m.Z), Type = (Kind)m.Kind, Seen = now - m.Age,
                        Amount = m.Amount, Yield = m.Yield, Missed = now - m.MissAge, Failures = m.Failures
                    };
                }
            if (_size != saved.RegionSize) return;
            var regions = saved.Regions;
            if (regions != null && regions.Length > Capacity)
            {
                regions = (PopulationSnapshot.Region[])regions.Clone();
                System.Array.Sort(regions, (a, b) => Value(b).CompareTo(Value(a)));
            }
            if (regions != null)
                foreach (var m in regions)
                {
                    if (Count == Capacity) break;
                    float2 pos = new float2(m.X, m.Z);
                    if (Find(Key(pos), out _)) continue;
                    int i = Insert(Key(pos));
                    _cells[i] = new Region
                    {
                        Next = _cells[i].Next, Anchor = pos, Seen = now - m.SeenAge, Traversed = now - m.TraversalAge, Height = m.Height,
                        Difficulty = m.Difficulty, Cost = m.Cost, Strength = m.Strength, Danger = m.Danger,
                        Alarm = now - m.AlarmAge, Visits = m.Visits, Failures = m.Failures
                    };
                }
            // v15 had no per-exit timestamp. Keep adjacency speculative until witnessed again.
            if (saved.Connections != null && saved.Regions != null)
                foreach (var e in saved.Connections)
                {
                    if (e.Origin >= saved.Regions.Length || e.Direction >= 8) continue;
                    var m = saved.Regions[e.Origin];
                    int2 key = Key(new float2(m.X, m.Z));
                    int bit = 1 << e.Direction;
                    if (Find(key, out int i) && Find(key + Offset(e.Direction), out _) && EdgeAt(i, bit) == 0)
                        AddEdge(i, bit, now - e.Age, e.Strength, e.Cost);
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
