using System;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.Base;
using TheRavine.Generator;

/// <summary>
/// Immutable overhead trolleybus loop linking colony stops via a non-self-intersecting simple closed cycle
/// subdivided into catenary spans sampled with <see cref="MenuCatenaryMath"/>.
/// Built once from colony sites or restored from a <see cref="TransitSave"/> contract so future codex/parliament
/// laws can swap in a new validated contract without rewriting simulation or persistence code.
/// </summary>
public sealed class TransitNetwork
{
    public const int MaxTwoOptIterations = 512;
    public const int DefaultRingFallbacks = 4;
    private const float CollinearEpsilon = 1e-4f;
    private const float LengthImproveEpsilon = 1e-3f;

    public readonly struct Stop
    {
        public readonly int ColonyId;
        public readonly Vector3 Position;
        public readonly int LoopOrder;
        public readonly float ArcDistance;
        public readonly int PoleIndex;

        public Stop(int colonyId, Vector3 position, int loopOrder, float arcDistance, int poleIndex)
        {
            ColonyId = colonyId;
            Position = position;
            LoopOrder = loopOrder;
            ArcDistance = arcDistance;
            PoleIndex = poleIndex;
        }

        public float2 XZ => new(Position.x, Position.z);
    }

    public readonly struct Pole
    {
        public readonly Vector3 BasePosition;
        public readonly Vector3 WireAnchor;
        public readonly float Height;
        public readonly bool IsStopPole;
        public readonly int StopIndex;

        public Pole(Vector3 basePosition, Vector3 wireAnchor, float height, bool isStopPole, int stopIndex)
        {
            BasePosition = basePosition;
            WireAnchor = wireAnchor;
            Height = height;
            IsStopPole = isStopPole;
            StopIndex = stopIndex;
        }
    }

    public readonly struct Span
    {
        public readonly int StartPole;
        public readonly int EndPole;
        public readonly Vector3 Start;
        public readonly Vector3 End;
        public readonly float StartArc;
        public readonly float Length;
        public readonly float Sag;
        public readonly bool IsReverseDuplicate;

        public Span(int startPole, int endPole, Vector3 start, Vector3 end, float startArc, float length, float sag, bool isReverseDuplicate)
        {
            StartPole = startPole;
            EndPole = endPole;
            Start = start;
            End = end;
            StartArc = startArc;
            Length = length;
            Sag = sag;
            IsReverseDuplicate = isReverseDuplicate;
        }

        public Vector3 Evaluate(float u) => MenuCatenaryMath.Evaluate(Start, End, Sag, u);
        public void Sample(Vector3[] destination) => MenuCatenaryMath.SampleLine(Start, End, Sag, destination);
        internal Span WithEndpoints(Vector3 start, Vector3 end)
            => new(StartPole, EndPole, start, end, StartArc, Length, Sag, IsReverseDuplicate);
    }

    private readonly Stop[] _stops;
    private readonly Pole[] _poles;
    private readonly Span[] _spans;
    private readonly float[] _spanEndArc;

    public int StopCount => _stops.Length;
    public int PoleCount => _poles.Length;
    public int SpanCount => _spans.Length;
    public float TotalLength { get; }
    public float WireSag { get; }
    public float PoleHeight { get; }
    public float LineHeightMultiplier { get; }
    public float LinePoleHeight => PoleHeight * LineHeightMultiplier;
    public float PoleSpacing { get; }
    public float PoleBaseClearance { get; }
    public float PoleEmbedDepth { get; }
    public bool HasLoop => _stops.Length >= 2 && _spans.Length > 0 && TotalLength > 0f;

    public ref readonly Stop GetStop(int index) => ref _stops[index];
    public ref readonly Pole GetPole(int index) => ref _poles[index];
    public ref readonly Span GetSpan(int index) => ref _spans[index];

    private TransitNetwork(Stop[] stops, Pole[] poles, Span[] spans, float totalLength, float wireSag, float poleHeight, float lineHeightMultiplier, float poleSpacing, float poleBaseClearance, float poleEmbedDepth)
    {
        _stops = stops;
        _poles = poles;
        _spans = spans;
        TotalLength = totalLength;
        WireSag = wireSag;
        PoleHeight = poleHeight;
        LineHeightMultiplier = math.max(lineHeightMultiplier, 1f);
        PoleSpacing = poleSpacing;
        PoleBaseClearance = poleBaseClearance;
        PoleEmbedDepth = math.max(poleEmbedDepth, 0f);
        _spanEndArc = new float[spans.Length];
        for (int i = 0; i < spans.Length; i++) _spanEndArc[i] = spans[i].StartArc + spans[i].Length;
    }

    /// <summary>
    /// Adjusts a pole's ground/seabed base elevation (and connected stop platform / wire span endpoints) to match true
    /// loaded terrain height without altering arc distances. Pole masts extend down to the ground/seabed minus
    /// <see cref="PoleEmbedDepth"/>, while stop platforms and wire anchors remain safely above water.
    /// Returns true when elevation changed meaningfully.
    /// </summary>
    public bool UpdatePoleGroundY(int poleIndex, float groundY, float waterY, float minChange = 0.02f)
    {
        if ((uint)poleIndex >= (uint)_poles.Length || !math.isfinite(groundY)) return false;
        Pole oldPole = _poles[poleIndex];
        float aboveWaterHeight = oldPole.IsStopPole ? PoleHeight : LinePoleHeight;
        float surfaceY = math.isfinite(waterY) ? math.max(groundY, waterY + PoleBaseClearance * 0.5f) : groundY;
        float baseY = math.min(groundY, surfaceY) - PoleEmbedDepth;
        float anchorY = surfaceY + aboveWaterHeight;
        if (math.abs(baseY - oldPole.BasePosition.y) <= minChange &&
            math.abs(anchorY - oldPole.WireAnchor.y) <= minChange) return false;

        Vector3 newBase = new(oldPole.BasePosition.x, baseY, oldPole.BasePosition.z);
        Vector3 newAnchor = new(oldPole.WireAnchor.x, anchorY, oldPole.WireAnchor.z);
        float mastHeight = anchorY - baseY;
        _poles[poleIndex] = new Pole(newBase, newAnchor, mastHeight, oldPole.IsStopPole, oldPole.StopIndex);

        if (oldPole.IsStopPole && (uint)oldPole.StopIndex < (uint)_stops.Length)
        {
            Stop oldStop = _stops[oldPole.StopIndex];
            Vector3 stopPos = new(oldStop.Position.x, surfaceY, oldStop.Position.z);
            _stops[oldPole.StopIndex] = new Stop(oldStop.ColonyId, stopPos, oldStop.LoopOrder, oldStop.ArcDistance, oldStop.PoleIndex);
        }

        for (int s = 0; s < _spans.Length; s++)
        {
            Span span = _spans[s];
            bool startMatch = span.StartPole == poleIndex;
            bool endMatch = span.EndPole == poleIndex;
            if (!startMatch && !endMatch) continue;
            _spans[s] = span.WithEndpoints(startMatch ? newAnchor : span.Start, endMatch ? newAnchor : span.End);
        }
        return true;
    }

    public int FindStopByColony(int colonyId)
    {
        for (int i = 0; i < _stops.Length; i++)
            if (_stops[i].ColonyId == colonyId) return i;
        return -1;
    }

    public float WrapArc(float s)
    {
        if (TotalLength <= 0f) return 0f;
        float r = s % TotalLength;
        return r < 0f ? r + TotalLength : r;
    }

    // Shortest forward distance from arc a to arc b around the loop.
    public float ForwardDistance(float fromArc, float toArc)
    {
        if (TotalLength <= 0f) return 0f;
        float d = WrapArc(toArc) - WrapArc(fromArc);
        return d < 0f ? d + TotalLength : d;
    }

    // Binary search without allocation for the span containing arc distance s.
    public void LocateArc(float arcDistance, out int spanIndex, out float u)
    {
        if (_spans.Length == 0 || TotalLength <= 0f)
        {
            spanIndex = 0;
            u = 0f;
            return;
        }
        float s = WrapArc(arcDistance);
        int lo = 0, hi = _spans.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (s < _spanEndArc[mid]) hi = mid;
            else lo = mid + 1;
        }
        spanIndex = lo;
        ref readonly Span span = ref _spans[lo];
        u = span.Length > 1e-5f ? math.saturate((s - span.StartArc) / span.Length) : 0f;
    }

    public Vector3 EvaluateArc(float arcDistance)
    {
        if (_spans.Length == 0)
            return _stops.Length > 0 ? _stops[0].Position + Vector3.up * PoleHeight : Vector3.zero;
        LocateArc(arcDistance, out int spanIndex, out float u);
        return _spans[spanIndex].Evaluate(u);
    }

    public Vector3 EvaluateSpan(int spanIndex, float u)
    {
        if ((uint)spanIndex >= (uint)_spans.Length) return Vector3.zero;
        return _spans[spanIndex].Evaluate(u);
    }

    public Vector3 SpanDirectionXZ(int spanIndex)
    {
        if ((uint)spanIndex >= (uint)_spans.Length) return Vector3.forward;
        ref readonly Span span = ref _spans[spanIndex];
        Vector3 d = new(span.End.x - span.Start.x, 0f, span.End.z - span.Start.z);
        float m = d.magnitude;
        return m > 1e-5f ? d / m : Vector3.forward;
    }

    public TransitSave ToContract(bool seeded = true)
    {
        var stops = new TransitStopSave[_stops.Length];
        for (int i = 0; i < _stops.Length; i++)
        {
            stops[i] = new TransitStopSave
            {
                colonyId = _stops[i].ColonyId,
                x = _stops[i].Position.x,
                y = _stops[i].Position.y,
                z = _stops[i].Position.z,
                loopOrder = _stops[i].LoopOrder,
            };
        }
        return new TransitSave
        {
            version = TransitSave.CurrentVersion,
            seeded = seeded,
            stops = stops,
        };
    }

    /// <summary>
    /// Builds a validated immutable network from a saved contract without re-sorting stops.
    /// </summary>
    public static TransitNetwork FromContract(
        TransitSave save,
        float poleSpacing,
        float poleHeight,
        float poleBaseClearance,
        float wireSag,
        Func<float2, float> sampleGroundY,
        Func<float2, float> sampleWaterY,
        float lineHeightMultiplier = 4f,
        float poleEmbedDepth = 0f)
    {
        if (save == null || save.version != TransitSave.CurrentVersion || save.stops == null || save.stops.Length == 0)
            return Empty(wireSag, poleHeight, poleSpacing, poleBaseClearance, lineHeightMultiplier, poleEmbedDepth);

        int count = math.min(save.stops.Length, SimulationRules.MaxTransitStops);
        var sorted = new TransitStopSave[count];
        int valid = 0;
        for (int i = 0; i < save.stops.Length && valid < count; i++)
        {
            var entry = save.stops[i];
            if (entry == null || entry.colonyId <= 0 || !math.isfinite(entry.x) || !math.isfinite(entry.y) || !math.isfinite(entry.z))
                continue;
            sorted[valid++] = entry;
        }
        if (valid == 0) return Empty(wireSag, poleHeight, poleSpacing, poleBaseClearance, lineHeightMultiplier, poleEmbedDepth);
        if (valid < sorted.Length) Array.Resize(ref sorted, valid);
        Array.Sort(sorted, (a, b) =>
        {
            int c = a.loopOrder.CompareTo(b.loopOrder);
            return c != 0 ? c : a.colonyId.CompareTo(b.colonyId);
        });

        var ids = new int[valid];
        var positions = new Vector3[valid];
        for (int i = 0; i < valid; i++)
        {
            ids[i] = sorted[i].colonyId;
            positions[i] = new Vector3(sorted[i].x, sorted[i].y, sorted[i].z);
        }
        return BuildFromOrderedStops(ids, positions, poleSpacing, poleHeight, lineHeightMultiplier, poleBaseClearance, poleEmbedDepth, wireSag, sampleGroundY, sampleWaterY, trustStopY: true);
    }

    public static TransitNetwork Empty(float wireSag = 3.5f, float poleHeight = 14f, float poleSpacing = 100f, float poleBaseClearance = 2f, float lineHeightMultiplier = 4f, float poleEmbedDepth = 0f)
        => new(Array.Empty<Stop>(), Array.Empty<Pole>(), Array.Empty<Span>(), 0f, wireSag, poleHeight, lineHeightMultiplier, poleSpacing, poleBaseClearance, poleEmbedDepth);

    /// <summary>
    /// Places one stop at distance <paramref name="stopDistance"/> from each colony nest, computes a simple closed cycle
    /// over all stops, and subdivides edges into catenary spans of length at most <paramref name="poleSpacing"/>.
    /// </summary>
    public static TransitNetwork BuildFromColonies(
        int[] colonyIds,
        float2[] nestPositions,
        float stopDistance,
        int stopCandidates,
        float poleSpacing,
        float poleHeight,
        float poleBaseClearance,
        float wireSag,
        Func<float2, bool> isValidGround,
        Func<float2, float> sampleGroundY,
        Func<float2, float> sampleWaterY,
        float lineHeightMultiplier = 4f,
        float poleEmbedDepth = 0f)
    {
        if (colonyIds == null || nestPositions == null || colonyIds.Length == 0 || colonyIds.Length != nestPositions.Length)
            return Empty(wireSag, poleHeight, poleSpacing, poleBaseClearance, lineHeightMultiplier, poleEmbedDepth);

        int count = math.min(colonyIds.Length, SimulationRules.MaxTransitStops);
        float2 centroid = float2.zero;
        for (int i = 0; i < count; i++) centroid += nestPositions[i];
        centroid /= count;

        var rawPos = new float2[count];
        for (int i = 0; i < count; i++)
            rawPos[i] = ChooseStopPosition(nestPositions[i], centroid, stopDistance, stopCandidates, isValidGround);

        int[] order = BuildSimpleCycleOrder(rawPos);
        var orderedIds = new int[count];
        var orderedPositions = new Vector3[count];
        for (int i = 0; i < count; i++)
        {
            int idx = order[i];
            float2 xz = rawPos[idx];
            float ground = sampleGroundY != null ? sampleGroundY(xz) : 0f;
            float water = sampleWaterY != null ? sampleWaterY(xz) : float.MinValue;
            if (!math.isfinite(ground)) ground = math.isfinite(water) ? water : 0f;
            float y = math.isfinite(water) ? math.max(ground, water) : ground;
            orderedIds[i] = colonyIds[idx];
            orderedPositions[i] = new Vector3(xz.x, y, xz.y);
        }

        return BuildFromOrderedStops(orderedIds, orderedPositions, poleSpacing, poleHeight, lineHeightMultiplier, poleBaseClearance, poleEmbedDepth, wireSag, sampleGroundY, sampleWaterY, trustStopY: false);
    }

    /// <summary>
    /// Chooses a valid stop position at <paramref name="stopDistance"/> from a nest, trying angles starting toward
    /// <paramref name="centroid"/> and falling back to progressively closer rings if all candidates fail.
    /// </summary>
    public static float2 ChooseStopPosition(
        float2 nest,
        float2 centroid,
        float stopDistance,
        int candidates,
        Func<float2, bool> isValidGround)
    {
        float2 toCentroid = centroid - nest;
        float baseAngle = math.lengthsq(toCentroid) > 1e-4f ? math.atan2(toCentroid.y, toCentroid.x) : 0f;
        int tries = math.max(candidates, 1);
        float step = math.PI * 2f / tries;

        for (int ring = 0; ring < DefaultRingFallbacks; ring++)
        {
            float dist = ring == 0 ? stopDistance : stopDistance * (1f - ring * 0.25f);
            if (dist < 1f) break;
            for (int k = 0; k < tries; k++)
            {
                // Alternate +k/-k around the direction toward the centroid.
                int signed = k == 0 ? 0 : ((k & 1) == 1 ? ((k + 1) >> 1) : -(k >> 1));
                float a = baseAngle + signed * step;
                float2 p = nest + new float2(math.cos(a), math.sin(a)) * dist;
                if (isValidGround == null || isValidGround(p)) return p;
            }
        }
        return nest;
    }

    /// <summary>
    /// Orders all points into a single non-self-intersecting closed cycle using centroid polar sort
    /// followed by a bounded 2-opt uncrossing and shortening pass.
    /// </summary>
    public static int[] BuildSimpleCycleOrder(float2[] points)
    {
        if (points == null || points.Length == 0) return Array.Empty<int>();
        int n = points.Length;
        var order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;
        if (n <= 2) return order;

        float2 centroid = float2.zero;
        for (int i = 0; i < n; i++) centroid += points[i];
        centroid /= n;

        if (AreCollinear(points))
        {
            // Sort monotonically along the principal axis so consecutive edges never fold across each other.
            float2 axis = PrincipalAxis(points, centroid);
            Array.Sort(order, (a, b) =>
            {
                float da = math.dot(points[a] - centroid, axis);
                float db = math.dot(points[b] - centroid, axis);
                int c = da.CompareTo(db);
                return c != 0 ? c : a.CompareTo(b);
            });
            return order;
        }

        // Polar sort around centroid, tie-break by distance so collinear rays keep deterministic outward order.
        Array.Sort(order, (a, b) =>
        {
            float2 va = points[a] - centroid;
            float2 vb = points[b] - centroid;
            float aa = math.atan2(va.y, va.x);
            float ab = math.atan2(vb.y, vb.x);
            int cmp = aa.CompareTo(ab);
            if (cmp != 0) return cmp;
            cmp = math.lengthsq(va).CompareTo(math.lengthsq(vb));
            return cmp != 0 ? cmp : a.CompareTo(b);
        });

        if (n == 3) return order;

        // Bounded 2-opt pass removes crossings and strictly shortens total cycle length.
        int maxIterations = math.max(MaxTwoOptIterations, n * 16);
        for (int iter = 0; iter < maxIterations; iter++)
        {
            bool changed = false;
            for (int i = 0; i < n; i++)
            {
                int iNext = (i + 1) % n;
                float2 a = points[order[i]];
                float2 b = points[order[iNext]];
                float lenAB = math.distance(a, b);

                for (int j = i + 2; j < n; j++)
                {
                    if (i == 0 && j == n - 1) continue; // adjacent across wrap
                    int jNext = (j + 1) % n;
                    float2 c = points[order[j]];
                    float2 d = points[order[jNext]];

                    bool crosses = SegmentsIntersect(a, b, c, d);
                    float currentLen = lenAB + math.distance(c, d);
                    float swappedLen = math.distance(a, c) + math.distance(b, d);
                    bool shorter = swappedLen + LengthImproveEpsilon < currentLen;

                    if (!crosses && !shorter) continue;
                    // Reverse sub-chain [i+1 .. j] to uncross/shorten.
                    ReverseRange(order, i + 1, j);
                    changed = true;
                    break;
                }
                if (changed) break;
            }
            if (!changed) break;
        }
        return order;
    }

    public static bool HasSelfIntersection(float2[] points, int[] order)
    {
        if (points == null || order == null || order.Length < 4) return false;
        int n = order.Length;
        for (int i = 0; i < n; i++)
        {
            float2 a = points[order[i]];
            float2 b = points[order[(i + 1) % n]];
            for (int j = i + 2; j < n; j++)
            {
                if (i == 0 && j == n - 1) continue;
                float2 c = points[order[j]];
                float2 d = points[order[(j + 1) % n]];
                if (SegmentsIntersect(a, b, c, d)) return true;
            }
        }
        return false;
    }

    public static bool SegmentsIntersect(float2 a, float2 b, float2 c, float2 d)
    {
        float o1 = Cross(b - a, c - a);
        float o2 = Cross(b - a, d - a);
        float o3 = Cross(d - c, a - c);
        float o4 = Cross(d - c, b - c);

        bool proper = ((o1 > CollinearEpsilon && o2 < -CollinearEpsilon) || (o1 < -CollinearEpsilon && o2 > CollinearEpsilon)) &&
                      ((o3 > CollinearEpsilon && o4 < -CollinearEpsilon) || (o3 < -CollinearEpsilon && o4 > CollinearEpsilon));
        if (proper) return true;

        if (math.abs(o1) <= CollinearEpsilon && OnSegment(a, b, c)) return true;
        if (math.abs(o2) <= CollinearEpsilon && OnSegment(a, b, d)) return true;
        if (math.abs(o3) <= CollinearEpsilon && OnSegment(c, d, a)) return true;
        if (math.abs(o4) <= CollinearEpsilon && OnSegment(c, d, b)) return true;
        return false;
    }

    private static float Cross(float2 u, float2 v) => u.x * v.y - u.y * v.x;

    private static bool OnSegment(float2 a, float2 b, float2 p)
        => p.x >= math.min(a.x, b.x) - CollinearEpsilon && p.x <= math.max(a.x, b.x) + CollinearEpsilon &&
           p.y >= math.min(a.y, b.y) - CollinearEpsilon && p.y <= math.max(a.y, b.y) + CollinearEpsilon;

    private static void ReverseRange(int[] array, int left, int right)
    {
        while (left < right)
        {
            (array[left], array[right]) = (array[right], array[left]);
            left++;
            right--;
        }
    }

    private static bool AreCollinear(float2[] points)
    {
        if (points.Length < 3) return true;
        float2 a = points[0];
        float2 dir = float2.zero;
        for (int i = 1; i < points.Length; i++)
        {
            float2 d = points[i] - a;
            if (math.lengthsq(d) > CollinearEpsilon * CollinearEpsilon) { dir = d; break; }
        }
        float len = math.length(dir);
        if (len <= CollinearEpsilon) return true;
        for (int i = 2; i < points.Length; i++)
            if (math.abs(Cross(dir, points[i] - a)) > CollinearEpsilon * len) return false;
        return true;
    }

    private static float2 PrincipalAxis(float2[] points, float2 centroid)
    {
        float2 best = new(1f, 0f);
        float bestD2 = -1f;
        for (int i = 0; i < points.Length; i++)
        {
            float2 d = points[i] - centroid;
            float d2 = math.lengthsq(d);
            if (d2 > bestD2) { bestD2 = d2; best = d; }
        }
        return bestD2 > 1e-8f ? math.normalize(best) : new float2(1f, 0f);
    }

    private static TransitNetwork BuildFromOrderedStops(
        int[] colonyIds,
        Vector3[] stopPositions,
        float poleSpacing,
        float poleHeight,
        float lineHeightMultiplier,
        float poleBaseClearance,
        float poleEmbedDepth,
        float wireSag,
        Func<float2, float> sampleGroundY,
        Func<float2, float> sampleWaterY,
        bool trustStopY)
    {
        poleSpacing = math.max(poleSpacing, 5f);
        poleHeight = math.max(poleHeight, 2f);
        lineHeightMultiplier = math.max(lineHeightMultiplier, 1f);
        float linePoleHeight = poleHeight * lineHeightMultiplier;
        poleBaseClearance = math.max(poleBaseClearance, 0f);
        poleEmbedDepth = math.max(poleEmbedDepth, 0f);
        wireSag = math.max(wireSag, 0f);

        int stopCount = stopPositions.Length;
        if (stopCount == 0) return Empty(wireSag, poleHeight, poleSpacing, poleBaseClearance, lineHeightMultiplier, poleEmbedDepth);

        if (stopCount == 1)
        {
            Pole p = MakePole(stopPositions[0], poleHeight, poleBaseClearance, poleEmbedDepth, true, 0, trustStopY ? null : sampleGroundY, sampleWaterY, out float stopSurfaceY);
            var singleStop = new[] { new Stop(colonyIds[0], new Vector3(p.BasePosition.x, stopSurfaceY, p.BasePosition.z), 0, 0f, 0) };
            return new TransitNetwork(singleStop, new[] { p }, Array.Empty<Span>(), 0f, wireSag, poleHeight, lineHeightMultiplier, poleSpacing, poleBaseClearance, poleEmbedDepth);
        }

        // First create poles at each stop (at boarding height), then subdivide every cycle edge into spans <= poleSpacing
        // with intermediate poles raised to linePoleHeight so wires climb away from stops and descend at arrival.
        var poles = new System.Collections.Generic.List<Pole>(stopCount * 4);
        var spans = new System.Collections.Generic.List<Span>(stopCount * 4);
        var stops = new Stop[stopCount];
        var stopPoleIndices = new int[stopCount];
        var stopSurfaceYs = new float[stopCount];

        for (int i = 0; i < stopCount; i++)
        {
            stopPoleIndices[i] = poles.Count;
            poles.Add(MakePole(stopPositions[i], poleHeight, poleBaseClearance, poleEmbedDepth, true, i, trustStopY ? null : sampleGroundY, sampleWaterY, out float stopSurfaceY));
            stopSurfaceYs[i] = stopSurfaceY;
        }

        float arc = 0f;
        int edgeCount = stopCount; // N=2 creates two directed edges (0->1 and 1->0) sharing the same intermediate poles.
        var forwardPoleChain = stopCount == 2 ? new System.Collections.Generic.List<int>(8) : null;

        for (int e = 0; e < edgeCount; e++)
        {
            int fromStop = e;
            int toStop = (e + 1) % stopCount;
            int startPoleIdx = stopPoleIndices[fromStop];
            int endPoleIdx = stopPoleIndices[toStop];
            Vector3 startBase = poles[startPoleIdx].BasePosition;
            stops[fromStop] = new Stop(colonyIds[fromStop], new Vector3(startBase.x, stopSurfaceYs[fromStop], startBase.z), fromStop, arc, startPoleIdx);

            if (stopCount == 2 && e == 1)
            {
                // Reverse traversal along the exact same physical poles/wires so the trolleybus loops back cleanly.
                for (int k = forwardPoleChain.Count - 1; k > 0; k--)
                {
                    int p0 = forwardPoleChain[k];
                    int p1 = forwardPoleChain[k - 1];
                    Vector3 a = poles[p0].WireAnchor;
                    Vector3 b = poles[p1].WireAnchor;
                    float len = Vector3.Distance(a, b);
                    spans.Add(new Span(p0, p1, a, b, arc, len, wireSag, true));
                    arc += len;
                }
                continue;
            }

            Vector3 pStart = new(poles[startPoleIdx].BasePosition.x, stopSurfaceYs[fromStop], poles[startPoleIdx].BasePosition.z);
            Vector3 pEnd = new(poles[endPoleIdx].BasePosition.x, stopSurfaceYs[toStop], poles[endPoleIdx].BasePosition.z);
            float horizDist = Vector2.Distance(new Vector2(pStart.x, pStart.z), new Vector2(pEnd.x, pEnd.z));
            int segments = math.max(1, (int)math.ceil(horizDist / poleSpacing));

            int prevPoleIdx = startPoleIdx;
            forwardPoleChain?.Add(startPoleIdx);

            for (int seg = 1; seg <= segments; seg++)
            {
                int nextPoleIdx;
                if (seg == segments)
                {
                    nextPoleIdx = endPoleIdx;
                }
                else
                {
                    float t = seg / (float)segments;
                    Vector3 pos = Vector3.Lerp(pStart, pEnd, t);
                    nextPoleIdx = poles.Count;
                    poles.Add(MakePole(pos, linePoleHeight, poleBaseClearance, poleEmbedDepth, false, -1, sampleGroundY, sampleWaterY, out _));
                }

                forwardPoleChain?.Add(nextPoleIdx);
                Vector3 a = poles[prevPoleIdx].WireAnchor;
                Vector3 b = poles[nextPoleIdx].WireAnchor;
                float len = Vector3.Distance(a, b);
                spans.Add(new Span(prevPoleIdx, nextPoleIdx, a, b, arc, len, wireSag, false));
                arc += len;
                prevPoleIdx = nextPoleIdx;
            }
        }

        return new TransitNetwork(stops, poles.ToArray(), spans.ToArray(), arc, wireSag, poleHeight, lineHeightMultiplier, poleSpacing, poleBaseClearance, poleEmbedDepth);
    }

    private static Pole MakePole(
        Vector3 hintPosition,
        float poleHeight,
        float poleBaseClearance,
        float poleEmbedDepth,
        bool isStopPole,
        int stopIndex,
        Func<float2, float> sampleGroundY,
        Func<float2, float> sampleWaterY,
        out float surfaceY)
    {
        float2 xz = new(hintPosition.x, hintPosition.z);
        float ground = sampleGroundY != null ? sampleGroundY(xz) : hintPosition.y;
        float water = sampleWaterY != null ? sampleWaterY(xz) : float.MinValue;
        if (!math.isfinite(ground)) ground = math.isfinite(water) ? water : hintPosition.y;
        surfaceY = math.isfinite(water) ? math.max(ground, water + poleBaseClearance * 0.5f) : ground;
        float baseY = math.min(ground, surfaceY) - math.max(poleEmbedDepth, 0f);
        float anchorY = surfaceY + poleHeight;
        Vector3 basePos = new(xz.x, baseY, xz.y);
        Vector3 wireAnchor = new(xz.x, anchorY, xz.y);
        return new Pole(basePos, wireAnchor, anchorY - baseY, isStopPole, stopIndex);
    }

    /// <summary>
    /// Fast, non-blocking terrain height lookup: loaded MapGenerator height when present, otherwise RavineProfile.Surface
    /// clamped above local water level. Avoids triggering synchronous 64x64 ChunkGenerator.SampleFar jobs per pole.
    /// </summary>
    public static float SampleWorldGroundY(MapGenerator map, float2 xz)
    {
        if (map == null) return 0f;
        if (map.TrySampleHeightBilinear(xz.x, xz.y, out float loaded))
            return loaded;

        float surface = map.Ravine.Surface(xz.x, xz.y);
        float water = map.WaterSurfaceY(xz.y);
        return math.isfinite(water) ? math.max(surface, water) : surface;
    }

    public static float SampleWorldWaterY(MapGenerator map, float2 xz)
    {
        if (map == null) return float.MinValue;
        return map.WaterSurfaceY(xz.y);
    }

    public static bool IsValidDryNonMountain(MapGenerator map, float2 xz)
    {
        if (map == null) return true;
        if (RavineProfile.IsWall(map.Ravine.Blend(xz.y))) return false;
        if (!map.TrySampleHeightBilinear(xz.x, xz.y, out float height)) return true;
        if (MapGenerator.AboveWater(map.Ravine, height, xz.y, map.WaterLevel) <= 0f) return false;
        var settings = map.Settings;
        int mountain = settings.mountainRegionIndex;
        if (settings.regions != null && mountain >= 0 && mountain < settings.regions.Length)
        {
            float relief = (height - map.Ravine.Surface(xz.x, xz.y)) / MapGenerator.maxTerrainHeight;
            if (relief >= settings.regions[mountain].height) return false;
        }
        return true;
    }
}
