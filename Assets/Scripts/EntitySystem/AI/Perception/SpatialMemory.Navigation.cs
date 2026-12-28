using System;
using System.Diagnostics;
using Unity.Mathematics;
using Unity.Profiling;

namespace TheRavine.EntitySystem.AI.Perception
{
    public sealed partial class SpatialMemory
    {
        private sealed class Workspace : IDisposable
        {
            public Buffer<Node> Nodes;
            public Buffer<int> Heap;
            public uint Generation;

            public void Prepare(int size)
            {
                Nodes.Ensure(size);
                Heap.Ensure(size);
                if (++Generation == 0) { Nodes.Clear(); Generation++; }
            }

            public void Dispose()
            {
                Nodes.Dispose();
                Heap.Dispose();
            }
        }

        private sealed class Requests
        {
            public SpatialMemory First, Last;
            public int Count;

            public void Add(SpatialMemory m)
            {
                m._previous = Last;
                m._queue = this;
                if (Last != null) Last._next = m;
                else First = m;
                Last = m;
                Count++;
            }

            public void Remove(SpatialMemory m)
            {
                if (m._previous == null) First = m._next;
                else m._previous._next = m._next;
                if (m._next == null) Last = m._previous;
                else m._next._previous = m._previous;
                m._previous = m._next = null;
                m._queue = null;
                Count--;
            }
        }

        // One owner per MovePlanner. Requests are intrusive: swap-back never changes ownership.
        public sealed class Navigation : IDisposable
        {
            // Wall-clock instrumentation only. Neither ordering nor credits depend on this timer.
            private readonly struct Timing : IDisposable
            {
                private readonly Navigation _owner;
                private readonly long _start;
                public Timing(Navigation owner)
                {
                    _owner = owner;
                    _start = SchedulingCounters.Enabled ? Stopwatch.GetTimestamp() : 0;
                }
                public void Dispose()
                {
                    if (_start != 0) _owner.ScheduleTicks += Stopwatch.GetTimestamp() - _start;
                }
            }

            private long ScheduleTicks;
            public double ScheduleMs => 1000d * ScheduleTicks / Stopwatch.Frequency;

            public struct Totals
            {
                public long Discoveries, Revisits, Evictions, Searches, Replans, Hits, Failures, Repeated, Visits, Misses;
                public void Add(SpatialMemory m)
                {
                    Discoveries += m.Discoveries;
                    Revisits += m.Revisits;
                    Evictions += m.Evictions;
                    Searches += m.Searches;
                    Replans += m.Replans;
                    Hits += m.CacheHits;
                    Failures += m.FailedMoves;
                    Repeated += m.RepeatedFailures;
                    Visits += m.ResourceVisits;
                    Misses += m.Misses;
                }
            }

            public Totals Retired;
            public long FamiliarArrivals, BlockedLegs, ConsecutiveBlocks;
            public double FamiliarDistance, FamiliarEnergy;
            public long Arrivals, Failed, Interrupted, Food, Fuel, Materials, Built, BudgetViolations;
            public double Distance, Energy, IdleSeconds;
            public int MaxUsed;
            private static readonly ProfilerMarker Scheduling = new ProfilerMarker("SpatialMemory.Schedule");
            private readonly Requests _urgent = new(), _ordinary = new(), _active = new();
            private readonly Workspace[] _free;
            private int _available, _burst;
            private bool _disposed;
            public int Used { get; private set; }
            public int Limit { get; private set; }
            public int Pending => _urgent.Count + _ordinary.Count;
            public int Active => _active.Count;
            public int Slots => _free.Length;
            public int Peak { get; private set; }
            public long Windows, Expansions, Allowance;
            public double QueueSeconds, WaitingSeconds;
            public void Wait(float dt) => WaitingSeconds += dt;
            public int Bytes { get; private set; }

            public Navigation()
            {
                _available = math.max(1, SimulationRules.Frame.SpatialWorkspaces);
                _free = new Workspace[_available];
                for (int i = 0; i < _available; i++) _free[i] = new Workspace();
            }

            public void BeginWindow()
            {
                using var scope = Scheduling.Auto();
                using var timing = new Timing(this);
                if (_disposed) return;
                Used = 0;
                ref readonly var r = ref SimulationRules.Frame;
                Limit = r.SpatialMemoryEnabled ? math.max(1, r.SpatialWindowBudget) : 0;
                if (Limit == 0) { CancelAll(); return; }
                Windows++;
                Allowance += Limit;
                // Rotate a suspended search to the tail even if it consumed the last credit.
                int turns = Active;
                while (turns-- > 0 && Used < Limit) Run(_active.First);
                Admit();
            }

            private void Admit()
            {
                while (_available > 0 && Pending > 0 && Used < Limit)
                {
                    bool urgent = _urgent.Count > 0 && (_ordinary.Count == 0 || _burst < SimulationRules.Frame.SpatialUrgentBurst);
                    var m = urgent ? _urgent.First : _ordinary.First;
                    _burst = urgent ? _burst + 1 : 0;
                    QueueSeconds += SimulationClock.TimeD - m._queuedAt;
                    m._work = _free[--_available];
                    Peak = math.max(Peak, Slots - _available);
                    Run(m);
                }
            }

            private void Run(SpatialMemory m)
            {
                m._queue.Remove(m);
                int before = m.Expansions;
                int bytes = m._work.Nodes.Length;
                m.Slice(math.min(Limit - Used, math.max(1, SimulationRules.Frame.SpatialExpansions)));
                Bytes += (m._work.Nodes.Length - bytes) * (Unity.Collections.LowLevel.Unsafe.UnsafeUtility.SizeOf<Node>() + sizeof(int));
                Used += m.Expansions - before;
                Expansions += m.Expansions - before;
                MaxUsed = math.max(MaxUsed, Used);
                if (Used > Limit) BudgetViolations++;
                if (m._open > 0) _active.Add(m);
                else Release(m);
            }

            internal void Request(SpatialMemory m)
            {
                using var scope = Scheduling.Auto();
                using var timing = new Timing(this);
                if (_disposed) throw new ObjectDisposedException(nameof(Navigation));
                m._queuedAt = SimulationClock.TimeD;
                (m._urgentRequest ? _urgent : _ordinary).Add(m);
                Admit();
            }

            internal void Release(SpatialMemory m)
            {
                if (m._queue != null && m._work == null) QueueSeconds += SimulationClock.TimeD - m._queuedAt;
                m._queue?.Remove(m);
                if (m._work == null) return;
                _free[_available++] = m._work;
                m._work = null;
            }

            public void CancelAll()
            {
                while (Active > 0) _active.First.Invalidate();
                while (Pending > 0) (_urgent.First ?? _ordinary.First).Invalidate();
            }

            public void Dispose()
            {
                if (_disposed) return;
                CancelAll();
                _disposed = true;
                foreach (var w in _free) w.Dispose();
            }
        }

        private readonly Navigation _scheduler;
        private Workspace _work;
        private Requests _queue;
        private SpatialMemory _previous, _next;
        private bool _urgentRequest;
        private double _queuedAt;
        public bool Queued => _queue != null && _work == null;
        public bool Searching => _queue != null || _open > 0;
        public bool HasWorkspace => _work != null;
        private ref Buffer<Node> _nodes => ref _work.Nodes;
        private ref Buffer<int> _heap => ref _work.Heap;
        private uint _generation => _work.Generation;

        private void Slice(int budget)
        {
            using var scope = SearchMarker.Auto();
            if (_open == 0)
            {
                _work.Prepare(Capacity);
                Push(_start, -1, 0f, Heuristic(Cell(_start)));
            }
            Search(budget);
        }
    }
}
