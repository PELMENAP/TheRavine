using System;
using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace TheRavine.Base
{
    // Provides opaque terrain heights only (never water, foliage, grass, or props).
    // Must return false for missing/unloaded terrain so uncertain regions remain visible.
    public interface ITerrainHeightSampler
    {
        bool TrySampleOpaqueHeight(float worldX, float worldZ, out float minConservativeHeight);
    }

    // Optional extension that returns a conservative minimum height over an entire world-space segment.
    public interface IConservativeArcSampler : ITerrainHeightSampler
    {
        bool TrySampleOpaqueSpan(float x0, float z0, float x1, float z1, out float minConservativeHeight);
    }

    // Conservative radial-shell angular horizon occlusion buffer.
    // A bin slope is raised ONLY when a continuous opaque terrain segment covers the entire angular
    // interval of that bin (evaluated as the minimum height over endpoints and arc subsamples,
    // minus heightMargin). Isolated peaks, narrow valleys, and missing chunks never falsely occlude.
    public sealed class TerrainHorizonOcclusion
    {
        private const float TwoPi = math.PI * 2f;
        private const float SlopeEpsilon = 1e-4f;

        private float[] _ringRadii = Array.Empty<float>();
        private float[] _slopes = Array.Empty<float>();
        private float[] _ringVertexHeights = Array.Empty<float>();
        private bool[] _ringVertexValid = Array.Empty<bool>();

        private int _binCount;
        private int _ringCount;
        private float3 _builtCamPos;
        private float _builtHeightMargin;
        private float _anglePadding;
        private float _horizontalShift;
        private float _verticalShift;
        private float _maxDistance;
        private float _minDistance;
        private float _cellStep;
        private int _terrainVersion;
        private int _builtTerrainVersion = -1;
        private bool _valid;
        private int _lastSamplesUsed;

        public int BinCount => _binCount;
        public int RingCount => _ringCount;
        public bool IsValid => _valid;
        public int Revision { get; private set; }
        public float3 BuiltCameraPosition => _builtCamPos;
        public int SampleBudget { get; private set; }
        public int SampledRings { get; private set; }
        public int LastSamplesUsed => _lastSamplesUsed;
        public float MinDistance => _minDistance;
        public float MaxDistance => _maxDistance;

        public float[] RawSlopes => _slopes;
        public float[] RawRingRadii => _ringRadii;

#if UNITY_EDITOR
        // IsOccluded reads only the slopes, radii and scalar view parameters. The gameplay
        // horizon can rebuild its arrays in place while the capture visits successive rings.
        public TerrainHorizonOcclusion CopyForCapture()
        {
            var copy = (TerrainHorizonOcclusion)MemberwiseClone();
            copy._slopes = (float[])_slopes.Clone();
            copy._ringRadii = (float[])_ringRadii.Clone();
            copy._ringVertexHeights = Array.Empty<float>();
            copy._ringVertexValid = Array.Empty<bool>();
            return copy;
        }
#endif

        public void Invalidate()
        {
            _terrainVersion++;
            _valid = false;
        }

        public float GetRingRadius(int ring) => (uint)ring < (uint)_ringCount ? _ringRadii[ring] : 0f;

        public float GetHorizonSlope(int ring, int bin)
        {
            if ((uint)ring >= (uint)_ringCount || (uint)bin >= (uint)_binCount) return float.NegativeInfinity;
            return _slopes[ring * _binCount + bin];
        }

        public bool NeedsRebuild(float3 camPos, int bins, int rings, float minDist, float maxDist,
            float moveThreshold, float heightMargin, int maxSamples)
        {
            if (SampleBudget != math.max(64, maxSamples)) return true;
            // A budget below one complete ring cannot yield an occluder, even with full terrain.
            if (!_valid && SampleBudget >= bins) return true;
            if (_builtTerrainVersion != _terrainVersion) return true;
            if (_binCount != bins || _ringCount != rings) return true;
            if (math.abs(_maxDistance - maxDist) > 1e-2f || math.abs(_minDistance - minDist) > 1e-2f) return true;
            if (math.abs(_builtHeightMargin - heightMargin) > 1e-2f) return true;

            float moveSq = math.lengthsq(camPos.xz - _builtCamPos.xz);
            float vert = math.abs(camPos.y - _builtCamPos.y);
            return moveSq > moveThreshold * moveThreshold || vert > math.max(0.5f, heightMargin * 0.5f);
        }

        // A ray from the current camera can cross a cached ring to either side of the
        // original ray. Bound its angular and height displacement at the closest ring.
        public void SetViewPosition(float3 position)
        {
            _horizontalShift = math.distance(position.xz, _builtCamPos.xz);
            _verticalShift = math.abs(position.y - _builtCamPos.y);
            _anglePadding = math.asin(math.saturate(_horizontalShift / math.max(_minDistance, 1f)));
        }

        public bool Rebuild<TSampler>(ref TSampler sampler, float3 camPos, int binCount, int ringCount,
            float minDistance, float maxDistance, float cellStep, float heightMargin, int maxSamples)
            where TSampler : struct, ITerrainHeightSampler
        {
            binCount = math.clamp(binCount, 36, 720);
            ringCount = math.clamp(ringCount, 2, 16);
            minDistance = math.max(8f, minDistance);
            maxDistance = math.max(minDistance * 2f, maxDistance);
            cellStep = math.max(2f, cellStep);
            heightMargin = math.max(0f, heightMargin);
            maxSamples = math.max(64, maxSamples);

            EnsureStorage(binCount, ringCount);

            SampleBudget = maxSamples;
            SampledRings = 0;
            _builtCamPos = camPos;
            _horizontalShift = _verticalShift = _anglePadding = 0f;
            _builtHeightMargin = heightMargin;
            _minDistance = minDistance;
            _maxDistance = maxDistance;
            _cellStep = cellStep;
            _builtTerrainVersion = _terrainVersion;

            float invBins = TwoPi / binCount;
            float ratio = math.pow(maxDistance / minDistance, 1f / math.max(ringCount - 1, 1));
            for (int r = 0; r < ringCount; r++)
                _ringRadii[r] = r == ringCount - 1 ? maxDistance : minDistance * math.pow(ratio, r);

            for (int i = 0; i < ringCount * binCount; i++)
                _slopes[i] = float.NegativeInfinity;

            int samplesUsed = 0;
            bool anyValid = false;

            // Sample concentric rings front-to-back. Each bin stores the guaranteed lower-bound continuous occluder slope
            // at or in front of ring r. If the sample budget runs out or terrain is missing, remaining bins stay unoccluded.
            for (int r = 0; r < ringCount; r++)
            {
                float radius = _ringRadii[r];
                float arc = radius * invBins;
                // Scale the effective sampling step conservatively with ring radius so outer rings
                // are sampled rather than discarded when a fine near-field cellStep is passed.
                float effectiveStep = math.max(cellStep, arc * 0.25f);
                int innerSteps = math.clamp((int)math.ceil(arc / effectiveStep) - 1, 0, 3);
                int ringCost = binCount * (1 + innerSteps);
                int rowOffset = r * binCount;
                int prevRowOffset = (r - 1) * binCount;

                // Reserve the entire ring including inner arc subsamples atomically so a ring is never partially sampled.
                if (samplesUsed + ringCost > maxSamples)
                {
                    if (r > 0) Array.Copy(_slopes, prevRowOffset, _slopes, rowOffset, binCount);
                    continue;
                }

                SampledRings++;
                for (int b = 0; b < binCount; b++)
                {
                    float angle = b * invBins;
                    math.sincos(angle, out float s, out float c);
                    float wx = camPos.x + s * radius;
                    float wz = camPos.z + c * radius;
                    bool ok = sampler.TrySampleOpaqueHeight(wx, wz, out float h);
                    _ringVertexValid[b] = ok;
                    _ringVertexHeights[b] = h;
                    samplesUsed++;
                }

                for (int b = 0; b < binCount; b++)
                {
                    float inherited = r > 0 ? _slopes[prevRowOffset + b] : float.NegativeInfinity;
                    int nextB = b + 1 == binCount ? 0 : b + 1;

                    if (!_ringVertexValid[b] || !_ringVertexValid[nextB])
                    {
                        _slopes[rowOffset + b] = inherited;
                        continue;
                    }

                    float minY = math.min(_ringVertexHeights[b], _ringVertexHeights[nextB]);
                    bool segOk = true;
                    if (innerSteps > 0)
                    {
                        float a0 = b * invBins;
                        for (int sIdx = 1; sIdx <= innerSteps; sIdx++)
                        {
                            float frac = sIdx / (float)(innerSteps + 1);
                            float a = a0 + frac * invBins;
                            math.sincos(a, out float si, out float co);
                            samplesUsed++;
                            if (!sampler.TrySampleOpaqueHeight(camPos.x + si * radius, camPos.z + co * radius, out float sh))
                            {
                                segOk = false;
                                break;
                            }
                            if (sh < minY) minY = sh;
                        }
                    }

                    if (!segOk)
                    {
                        _slopes[rowOffset + b] = inherited;
                        continue;
                    }

                    // Underestimate positive slopes by dividing by outer chord distance, overestimate negative slopes by dividing by inner chord.
                    float dy = (minY - heightMargin) - camPos.y;
                    float chordMin = radius * math.cos(invBins * 0.5f);
                    float refDist = dy >= 0f ? radius : math.max(chordMin, 1e-3f);
                    float segSlope = dy / math.max(refDist, 1e-3f);

                    float merged = math.max(inherited, segSlope);
                    _slopes[rowOffset + b] = merged;
                    if (merged > float.NegativeInfinity) anyValid = true;
                }
            }

            _lastSamplesUsed = samplesUsed;
            _valid = anyValid;
            Revision++;
            return _valid;
        }

        // Rebuilds using one conservative segment query per angular bin so outer LOD rings never drop
        // due to fixed cellStep and narrow gaps inside an arc are never skipped.
        public bool RebuildSpan<TSampler>(ref TSampler sampler, float3 camPos, int binCount, int ringCount,
            float minDistance, float maxDistance, float cellStep, float heightMargin, int maxSamples)
            where TSampler : struct, IConservativeArcSampler
        {
            binCount = math.clamp(binCount, 36, 720);
            ringCount = math.clamp(ringCount, 2, 16);
            minDistance = math.max(8f, minDistance);
            maxDistance = math.max(minDistance * 2f, maxDistance);
            cellStep = math.max(2f, cellStep);
            heightMargin = math.max(0f, heightMargin);
            maxSamples = math.max(64, maxSamples);

            EnsureStorage(binCount, ringCount);

            SampleBudget = maxSamples;
            SampledRings = 0;
            _builtCamPos = camPos;
            _horizontalShift = _verticalShift = _anglePadding = 0f;
            _builtHeightMargin = heightMargin;
            _minDistance = minDistance;
            _maxDistance = maxDistance;
            _cellStep = cellStep;
            _builtTerrainVersion = _terrainVersion;

            float invBins = TwoPi / binCount;
            float ratio = math.pow(maxDistance / minDistance, 1f / math.max(ringCount - 1, 1));
            for (int r = 0; r < ringCount; r++)
                _ringRadii[r] = r == ringCount - 1 ? maxDistance : minDistance * math.pow(ratio, r);

            for (int i = 0; i < ringCount * binCount; i++)
                _slopes[i] = float.NegativeInfinity;

            int samplesUsed = 0;
            bool anyValid = false;

            for (int r = 0; r < ringCount; r++)
            {
                int rowOffset = r * binCount;
                int prevRowOffset = (r - 1) * binCount;
                if (samplesUsed + binCount > maxSamples)
                {
                    if (r > 0) Array.Copy(_slopes, prevRowOffset, _slopes, rowOffset, binCount);
                    continue;
                }

                float radius = _ringRadii[r];
                float chordMin = radius * math.cos(invBins * 0.5f);
                SampledRings++;

                for (int b = 0; b < binCount; b++)
                {
                    float inherited = r > 0 ? _slopes[prevRowOffset + b] : float.NegativeInfinity;
                    float a0 = b * invBins;
                    float a1 = (b + 1 == binCount ? 0 : b + 1) * invBins;
                    math.sincos(a0, out float s0, out float c0);
                    math.sincos(a1, out float s1, out float c1);
                    samplesUsed++;

                    if (!sampler.TrySampleOpaqueSpan(
                        camPos.x + s0 * radius, camPos.z + c0 * radius,
                        camPos.x + s1 * radius, camPos.z + c1 * radius, out float minY))
                    {
                        _slopes[rowOffset + b] = inherited;
                        continue;
                    }

                    float dy = (minY - heightMargin) - camPos.y;
                    float refDist = dy >= 0f ? radius : math.max(chordMin, 1e-3f);
                    float segSlope = dy / math.max(refDist, 1e-3f);
                    float merged = math.max(inherited, segSlope);
                    _slopes[rowOffset + b] = merged;
                    if (merged > float.NegativeInfinity) anyValid = true;
                }
            }

            _lastSamplesUsed = samplesUsed;
            _valid = anyValid;
            Revision++;
            return _valid;
        }

        // Returns true ONLY when the entire conservative AABB is strictly hidden behind continuous terrain
        // in front of its nearest horizontal corner. Uncertain or missing data always returns false (visible).
        public bool IsOccluded(float3 min, float3 max, float extraTopMargin = 0f)
        {
            if (!_valid || _horizontalShift >= _minDistance || _ringCount <= 0 || _binCount <= 0) return false;

            float camX = _builtCamPos.x;
            float camY = _builtCamPos.y;
            float camZ = _builtCamPos.z;

            // Camera inside or directly over/under the XZ footprint -> never occluded.
            if (camX >= min.x && camX <= max.x && camZ >= min.z && camZ <= max.z) return false;

            float closestX = math.clamp(camX, min.x, max.x) - camX;
            float closestZ = math.clamp(camZ, min.z, max.z) - camZ;
            float nearDist = math.sqrt(closestX * closestX + closestZ * closestZ);
            if (nearDist <= _minDistance) return false;

            float farX = math.max(math.abs(min.x - camX), math.abs(max.x - camX));
            float farZ = math.max(math.abs(min.z - camZ), math.abs(max.z - camZ));
            float farDist = math.sqrt(farX * farX + farZ * farZ);

            // Pick the furthest ring strictly closer than nearDist (with a 1-metre safety guard).
            int ring = -1;
            float limit = nearDist - 1f;
            for (int r = 0; r < _ringCount; r++)
            {
                if (_ringRadii[r] < limit) ring = r;
                else break;
            }
            if (ring < 0) return false;

            float topY = max.y + math.max(extraTopMargin, 0f);
            float dy = topY - camY;
            float refDist = dy >= 0f ? math.max(nearDist, 1e-3f) : math.max(farDist, 1e-3f);
            float objSlope = dy / refDist;

            // Compute minimal angular span of the 4 XZ corners around the camera.
            float a0 = AngleOf(min.x - camX, min.z - camZ);
            float a1 = AngleOf(max.x - camX, min.z - camZ);
            float a2 = AngleOf(max.x - camX, max.z - camZ);
            float a3 = AngleOf(min.x - camX, max.z - camZ);

            float minDelta = 0f;
            float maxDelta = 0f;
            ExtendSpan(a0, a1, ref minDelta, ref maxDelta);
            ExtendSpan(a0, a2, ref minDelta, ref maxDelta);
            ExtendSpan(a0, a3, ref minDelta, ref maxDelta);

            minDelta -= _anglePadding;
            maxDelta += _anglePadding;

            // Wide or ambiguous angular span -> keep visible conservatively.
            if (maxDelta - minDelta >= math.PI * 0.99f) return false;

            float start = WrapAngle(a0 + minDelta);
            float end = start + (maxDelta - minDelta);
            float binsPerRad = _binCount / TwoPi;

            int firstBin = (int)math.floor(start * binsPerRad);
            int lastBin = (int)math.floor(end * binsPerRad);
            int span = lastBin - firstBin + 1;
            if (span >= _binCount) return false;

            int rowOffset = ring * _binCount;
            float requiredSlope = objSlope + SlopeEpsilon +
                (_verticalShift + math.abs(objSlope) * _horizontalShift) / _minDistance;
            for (int k = 0; k < span; k++)
            {
                int b = (firstBin + k) % _binCount;
                if (b < 0) b += _binCount;
                float horizonSlope = _slopes[rowOffset + b];
                if (horizonSlope == float.NegativeInfinity || requiredSlope >= horizonSlope)
                    return false;
            }

            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float AngleOf(float dx, float dz)
        {
            float a = math.atan2(dx, dz);
            return a < 0f ? a + TwoPi : a;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float WrapAngle(float a)
        {
            a -= TwoPi * math.floor(a / TwoPi);
            return a >= TwoPi ? 0f : a;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ExtendSpan(float reference, float angle, ref float minDelta, ref float maxDelta)
        {
            float d = angle - reference;
            if (d > math.PI) d -= TwoPi;
            else if (d < -math.PI) d += TwoPi;
            if (d < minDelta) minDelta = d;
            if (d > maxDelta) maxDelta = d;
        }

        private void EnsureStorage(int binCount, int ringCount)
        {
            int total = binCount * ringCount;
            if (_binCount == binCount && _ringCount == ringCount && _slopes.Length == total) return;

            _binCount = binCount;
            _ringCount = ringCount;
            _ringRadii = new float[ringCount];
            _slopes = new float[total];
            _ringVertexHeights = new float[binCount];
            _ringVertexValid = new bool[binCount];
        }
    }
}
