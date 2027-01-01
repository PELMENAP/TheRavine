using Unity.Mathematics;
using Unity.Profiling;

namespace TheRavine.EntitySystem.AI.Perception
{
    public sealed partial class SpatialMemory
    {
        private struct Node
        {
            public uint Generation;
            public int Parent, Heap;
            public float Distance, Priority;
        }

        public enum Result { Local, Searching, Waypoint, Unreachable }
        private static readonly ProfilerMarker SearchMarker = new ProfilerMarker("SpatialMemory.Route");
        private int _open, _length, _start, _closest;
        private int2 _goal;
        private MoveIntent _intent;
        private float _replanAt, _weight;
        private bool _cached, _goalKnown;
        private int2 _rejected;
        private float _retry;
        public bool Rejected(float2 target) => _retry > SimulationClock.Time && Key(target).Equals(_rejected);
        public void Reject(float2 target)
        {
            if (Rejected(target)) return;
            if (HasFrontier && Key(Frontier).Equals(Key(target))) HasFrontier = false;
            _rejected = Key(target);
            _retry = SimulationClock.Time + SimulationRules.Frame.SpatialRetrySeconds;
            Invalidate();
        }

        public int CacheHits, Replans, RepeatedFailures;
        private float2 _destination;
        private bool _travelling, _exploring;

        internal void Aim(float2 target, bool explore)
        {
            _destination = target;
            _travelling = true;
            _exploring = explore;
        }

        public int Searches { get; private set; }
        public int Expansions { get; private set; }
        public int PartialRoutes { get; private set; }
        public int Waypoints => _length;

        public void Invalidate()
        {
            _scheduler?.Release(this);
            _cached = false;
            _length = _open = 0;
        }

        private void Put(int pos, int i)
        {
            _heap[pos] = i;
            _nodes[i].Heap = pos;
        }

        private void Push(int i, int parent, float distance, float h)
        {
            ref var node = ref _nodes[i];
            int pos = node.Generation == _generation ? node.Heap : _open++;
            node = new Node { Generation = _generation, Parent = parent, Distance = distance, Priority = distance + h * _weight };
            while (pos > 0)
            {
                int up = (pos - 1) / 2;
                if (_nodes[_heap[up]].Priority <= node.Priority) break;
                Put(pos, _heap[up]);
                pos = up;
            }
            Put(pos, i);
        }

        private int Pop()
        {
            int best = _heap[0], last = _heap[--_open];
            int pos = 0;
            while (2 * pos + 1 < _open)
            {
                int child = 2 * pos + 1;
                if (child + 1 < _open && _nodes[_heap[child + 1]].Priority < _nodes[_heap[child]].Priority) child++;
                if (_nodes[last].Priority <= _nodes[_heap[child]].Priority) break;
                Put(pos, _heap[child]);
                pos = child;
            }
            if (_open > 0) Put(pos, last);
            _nodes[best].Heap = -1;
            return best;
        }

        private float Heuristic(int2 k) => math.length((float2)(_goal - k));
        private int2 Cell(int i) => Key(_cells[i].Anchor);

        private bool Usable(int2 k, out int i)
            => Find(k, out i) && math.max(Terrain(i), Confidence(i)) >= SimulationRules.Frame.SpatialMinConfidence;

        private bool Direct(int a, int b, int2 delta, out float failure)
        {
            ref readonly var r = ref SimulationRules.Frame;
            int2 from = Cell(a);
            failure = Block(from, from + delta);
            if (failure >= r.SpatialFamiliar) return false;
            if (Link(a, delta) >= r.SpatialMinConfidence) return true;
            float rise = math.abs(_cells[a].Height - _cells[b].Height);
            return rise <= math.distance(_cells[a].Anchor, _cells[b].Anchor) * math.tan(math.radians(r.SlopeMaxDeg));
        }

        private bool Edge(int a, int b, int2 delta, out float failure)
        {
            if (!Direct(a, b, delta, out failure)) return false;
            if (delta.x == 0 || delta.y == 0) return true;
            int2 x = new int2(delta.x, 0), y = delta - x;
            float minimum = SimulationRules.Frame.SpatialMinConfidence;
            return SimulationRules.Frame.SpatialDiagonal
                && Link(a, delta) >= minimum && Link(a, x) >= minimum && Link(a, y) >= minimum
                && Usable(Cell(a) + x, out int ix) && Usable(Cell(a) + y, out int iy)
                && Link(ix, y) >= minimum && Link(iy, x) >= minimum
                && Direct(a, ix, x, out float ax) && ax < minimum
                && Direct(a, iy, y, out float ay) && ay < minimum
                && Direct(ix, b, y, out float xb) && xb < minimum
                && Direct(iy, b, x, out float yb) && yb < minimum;
        }

        private float Reliability(int i)
        {
            ref readonly var r = ref SimulationRules.Frame;
            return math.saturate((Confidence(i) - r.SpatialUnfamiliar) / math.max(math.EPSILON, r.SpatialFamiliar - r.SpatialUnfamiliar));
        }

        private float Cost(int a, int b, int2 delta, float failure)
        {
            ref readonly var r = ref SimulationRules.Frame;
            ref readonly var dest = ref _cells[b];
            float slope = math.abs(dest.Height - _cells[a].Height) / _size;
            float terrain = Terrain(b) * (r.SpatialTerrainCost * dest.Difficulty + r.SpatialSlopeCost * slope);
            float energy = r.SpatialEnergyCost * (1f + _needs.Load + _needs.Hunger) * (terrain + dest.Cost * Confidence(b));
            float danger = r.SpatialRiskCost * Risk(b) * _caution * (1f + _needs.Injury + _needs.Stress);
            float cold = _needs.Cold > 0f ? r.SpatialColdCost * _needs.Cold * (1f - Comfort(Cell(b))) : 0f;
            float evidence = Link(a, delta);
            if (evidence < r.SpatialMinConfidence) evidence = 0f;
            int n = EdgeAt(a, Bit(delta));
            if (n != 0) energy += r.SpatialEnergyCost * (1f + _needs.Load) * evidence * _edges[n - 1].Cost;
            float reliability = Reliability(b) * evidence;
            float uncertainty = r.SpatialUnknownCost * (1f - reliability) * _caution;
            if (_intent == MoveIntent.Wander) uncertainty /= 1f + _curiosity;
            else uncertainty *= 1f + _needs.Hunger;
            return math.length((float2)delta) * (1f + math.max(0f, energy + terrain + danger + cold + uncertainty + r.SpatialFailureCost * failure));
        }

        private void Search(int budget)
        {
            ref readonly var r = ref SimulationRules.Frame;
            while (_open > 0 && budget-- > 0)
            {
                int a = Pop();
                Expansions++;
                int2 k = Cell(a);
                if (Heuristic(k) < Heuristic(Cell(_closest))) _closest = a;
                if (k.Equals(_goal)) { _open = 0; break; }
                bool closer = false;
                for (int d = 0; d < 8; d++)
                {
                    int2 delta = Offset(d);
                    if (!Usable(k + delta, out int b)) continue;
                    if (!_goalKnown && Heuristic(k + delta) < Heuristic(k)) closer = true;
                    ref readonly var node = ref _nodes[b];
                    if (node.Generation == _generation && node.Heap < 0) continue;
                    if (!Edge(a, b, delta, out float failure)) continue;
                    float g = _nodes[a].Distance + Cost(a, b, delta, failure);
                    if (node.Generation != _generation || g < node.Distance) Push(b, a, g, Heuristic(k + delta));
                }
                // A frontier facing an unknown destination is a useful local exit.
                if (!_goalKnown && !closer && a == _closest && r.SpatialPartialPaths) _open = 0;
            }
            if (_open != 0) return;
            _cached = true;
            _replanAt = SimulationClock.Time + r.SpatialReplanSeconds;
            if (!Cell(_closest).Equals(_goal))
            {
                if (!r.SpatialPartialPaths || _closest == _start) return;
                PartialRoutes++;
            }
            for (int i = _closest; i != _start; i = _nodes[i].Parent)
            {
                _path.Ensure(_length + 1);
                _path[_length++] = i;
            }
        }

        // A longer straight leg may only follow the same sequence of witnessed cardinal edges.
        // Bound deviations from the observed track by the normal movement tolerance.
        private int StraightLeg(float2 self, int current, int first)
        {
            ref readonly var r = ref SimulationRules.Frame;
            int2 step = Cell(first) - Cell(current);
            float2 direction = step;
            float2 side = new float2(-direction.y, direction.x);
            if (math.csum(math.abs(step)) != 1 || Link(current, step) < r.SpatialFamiliar
                || Reliability(current) < 1f || Reliability(first) < 1f
                || Block(Cell(current), Cell(first)) >= r.SpatialMinConfidence
                || math.abs(math.dot(_cells[first].Anchor - self, side)) > r.DirectionMinDistance)
                return first;
            int pick = first;
            for (int n = 1; n < math.min(r.SpatialSmoothingSteps, _length); n++)
            {
                int next = _path[_length - 1 - n];
                if (!(Cell(next) - Cell(pick)).Equals(step) || Link(pick, step) < r.SpatialFamiliar
                    || Reliability(next) < 1f || !Direct(pick, next, step, out float penalty) || penalty >= r.SpatialMinConfidence) break;
                float2 offset = _cells[next].Anchor - self;
                if (math.abs(math.dot(offset, side)) > r.DirectionMinDistance
                    || math.length(offset) > r.PlannerRadiusMax) break;
                pick = next;
            }
            return pick;
        }

        public Result Route(float2 self, float2 target, MoveIntent intent, out float2 waypoint, bool urgent = false)
        {
            using var scope = SearchMarker.Auto();
            ref readonly var r = ref SimulationRules.Frame;
            if (_disposed) throw new System.ObjectDisposedException(nameof(SpatialMemory));
            Aim(target, intent == MoveIntent.Wander);
            waypoint = target;
            int2 here = Key(self), goal = Key(target);
            if (Rejected(target) && !here.Equals(goal))
            {
                Invalidate();
                return Result.Unreachable;
            }
            if (!Usable(here, out int current) || here.Equals(goal))
            {
                Invalidate();
                return Result.Local;
            }
            if (!goal.Equals(_goal) || intent != _intent || (Searching && current != _start)
                || (_cached && _changed && SimulationClock.Time >= _replanAt)) Invalidate();
            if (_length > 0 && current != _start)
            {
                for (int n = 1; n <= math.min(_length, math.max(2, r.SpatialSmoothingSteps)); n++)
                    if (current == _path[_length - n]) { _length -= n; break; }
            }
            if (_length > 0)
            {
                int next = _path[_length - 1];
                int2 delta = Cell(next) - here;
                if (math.cmax(math.abs(delta)) != 1 || !Usable(Cell(next), out _) || !Edge(current, next, delta, out _)) Invalidate();
            }
            if (_cached && _length == 0 && (current != _start || SimulationClock.Time >= _replanAt)) Invalidate();
            if (_cached && _length > 0) CacheHits++;
            if (!_cached)
            {
                if (!Searching)
                {
                    _changed = false;
                    _goal = goal;
                    _goalKnown = Usable(goal, out int end);
                    _intent = intent;
                    _start = _closest = current;
                    if (_tripSearches++ > 0) Replans++;
                    Searches++;
                    _weight = math.lerp(math.max(1f, r.SpatialMaxHeuristic), math.clamp(r.SpatialHeuristic, 1f, math.max(1f, r.SpatialMaxHeuristic)), _goalKnown ? Reliability(end) : 0f);
                    _urgentRequest = urgent || intent == MoveIntent.Flee;
                    _scheduler?.Request(this);
                }
                if (_scheduler == null)
                {
                    _work ??= new Workspace();
                    Slice(math.max(1, r.SpatialExpansions));
                }
                if (Searching) return Result.Searching;
            }
            if (_length == 0) return _goalKnown ? Result.Unreachable : Result.Local;
            int pick = _path[_length - 1];
            // Only shortcut across an independently witnessed adjacent connection.
            if (r.SpatialSmoothing && _length > 1)
            {
                int skip = _path[_length - 2];
                int2 delta = Cell(skip) - here;
                if (math.cmax(math.abs(delta)) == 1 && Link(current, delta) >= r.SpatialFamiliar
                    && Reliability(current) > 0f && Edge(current, skip, delta, out float penalty) && penalty < r.SpatialMinConfidence)
                    pick = skip;
                else pick = StraightLeg(self, current, pick);
            }
            if (Cell(pick).Equals(goal) && (_length == 1 || math.distance(target, _cells[pick].Anchor) <= r.DirectionMinDistance))
                return Result.Local;
            waypoint = _cells[pick].Anchor;
            return Result.Waypoint;
        }
    }
}
