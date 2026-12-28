using Unity.Mathematics;

namespace TheRavine.EntitySystem.AI.Perception
{
    public sealed partial class SpatialMemory
    {
        // Sparse list per origin. Zero terminates a chain, slots are one-based.
        private struct EdgeRecord
        {
            public float Time, Cost;
            public short Next;
            public byte Bit, Strength;
        }

        private Buffer<EdgeRecord> _edges;
        private int _edgeCount, _freeEdge;
        public int Connections { get; private set; }
        public int Revisits { get; private set; }

        private int EdgeAt(int origin, int bit)
        {
            for (int n = _cells[origin].First; n != 0; n = _edges[n - 1].Next)
                if (_edges[n - 1].Bit == bit) return n;
            return 0;
        }

        private void ForgetEdge(int origin, int bit)
        {
            ref short link = ref _cells[origin].First;
            while (link != 0)
            {
                int n = link;
                ref var edge = ref _edges[n - 1];
                if (edge.Bit == bit)
                {
                    link = edge.Next;
                    edge.Next = (short)_freeEdge;
                    _freeEdge = n;
                    Connections--;
                    return;
                }
                link = ref edge.Next;
            }
        }

        private void ClearEdges(int origin)
        {
            while (_cells[origin].First != 0)
                ForgetEdge(origin, _edges[_cells[origin].First - 1].Bit);
        }

        private void AddEdge(int origin, int bit, float time, byte strength, float cost)
        {
            int n = _freeEdge;
            if (n != 0) _freeEdge = _edges[n - 1].Next;
            else { n = ++_edgeCount; _edges.Ensure(n); }
            _edges[n - 1] = new EdgeRecord { Bit = (byte)bit, Time = time, Strength = strength, Cost = cost, Next = _cells[origin].First };
            _cells[origin].First = (short)n;
            Connections++;
        }

        private void Witness(int origin, int2 delta, bool loop)
        {
            ref readonly var r = ref SimulationRules.Frame;
            int bit = Bit(delta);
            int n = EdgeAt(origin, bit);
            if (n == 0)
            {
                AddEdge(origin, bit, SimulationClock.Time, 0, 0f);
                _changed = true;
                return;
            }
            if (loop) return;
            ref var edge = ref _edges[n - 1];
            bool remembered = Link(origin, delta) >= r.SpatialMinConfidence;
            if (!remembered) edge.Cost = 0f;
            float retained = remembered ? edge.Strength / (float)byte.MaxValue * Recall(edge.Time, r.SpatialRouteLife) : 0f;
            float gain = r.SpatialReinforcement && remembered ? math.saturate(r.SpatialLearning * _retention) : 0f;
            edge.Strength = (byte)math.round(byte.MaxValue * math.lerp(retained, 1f, gain));
            edge.Time = SimulationClock.Time;
        }

        private float Link(int origin, int2 delta)
        {
            int n = EdgeAt(origin, Bit(delta));
            if (n == 0) return 0f;
            ref readonly var e = ref _edges[n - 1];
            ref readonly var r = ref SimulationRules.Frame;
            return math.max(Recall(e.Time, r.SpatialHalfLife), e.Strength / (float)byte.MaxValue * Recall(e.Time, r.SpatialRouteLife));
        }

        public float Experience(float2 from, float2 to)
        {
            int2 delta = Key(to) - Key(from);
            return math.cmax(math.abs(delta)) == 1 && Find(Key(from), out int i) ? Link(i, delta) : 0f;
        }
    }
}
