using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace TheRavine.Base
{
    // Projects world-space object extents into effective rendered pixels for both perspective and orthographic cameras.
    public static class ProjectedSizeMath
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float PixelsPerMeterAtUnitDepth(bool orthographic, float fovYDegrees, float orthoSize, float effectivePixelHeight)
        {
            float height = math.max(effectivePixelHeight, 1f);
            if (orthographic)
                return height / math.max(2f * orthoSize, 1e-4f);

            float tanHalf = math.tan(math.radians(math.clamp(fovYDegrees, 1f, 178f) * 0.5f));
            return height / math.max(2f * tanHalf, 1e-4f);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float ProjectedPixels(float worldSize, float distance, float pixelsPerMeterAtUnit,
            bool orthographic, float nearClip)
        {
            if (!(worldSize > 0f)) return 0f;
            if (orthographic) return worldSize * pixelsPerMeterAtUnit;

            float safeNear = math.max(nearClip, 1e-4f);
            if (distance <= safeNear + worldSize * 0.5f) return float.PositiveInfinity;
            return worldSize * pixelsPerMeterAtUnit / distance;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float ProjectedPixels(float worldSize, float3 objectCenter, float3 cameraPosition,
            in CameraFrustumState camera)
        {
            float ppm = PixelsPerMeterAtUnitDepth(camera.IsOrthographic, camera.FovDegrees, camera.OrthoSize, camera.EffectivePixelHeight);
            float dist = math.dot(objectCenter - cameraPosition, camera.Forward);
            return ProjectedPixels(worldSize, dist, ppm, camera.IsOrthographic, camera.NearClip);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool ShouldCull(float projectedPixels, float minPixels, float hysteresis, bool wasCulled)
        {
            if (!(minPixels > 0f)) return false;
            float threshold = wasCulled ? minPixels * (1f + math.max(hysteresis, 0f)) : minPixels;
            return projectedPixels < threshold;
        }

        // Conservative group test: scales the single-item pixel size by a group coverage boost so dense vegetation stays coherent.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool ShouldCullGroup(float maxItemWorldSize, float nearestDistance, float pixelsPerMeterAtUnit,
            bool orthographic, float nearClip, float minPixels, float hysteresis, bool wasCulled, float groupBoost = 1f)
        {
            if (!(minPixels > 0f)) return false;
            float pixels = ProjectedPixels(maxItemWorldSize * math.max(groupBoost, 1f), nearestDistance,
                pixelsPerMeterAtUnit, orthographic, nearClip);
            return ShouldCull(pixels, minPixels, hysteresis, wasCulled);
        }

        // The support point opposite the view direction gives the smallest view-space depth.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float NearestDepth(in CameraFrustumState camera, float3 min, float3 max)
        {
            float3 nearest = math.select(max, min, camera.Forward >= 0f);
            return math.max(0f, math.dot(nearest - camera.Position, camera.Forward));
        }

        // Euclidean distance to the closest point of an AABB.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float DistanceToAabb(float3 point, float3 min, float3 max)
        {
            float3 closest = math.clamp(point, min, max);
            return math.distance(point, closest);
        }

        // Suggests an adaptive LOD ring offset (0 keeps base ring, +1 steps coarser when projected size is tiny).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int AdjustedLodRing(int baseRing, int maxRing, float projectedPixels, float coarseThresholdPixels,
            float hysteresis, bool wasCoarsened)
        {
            if (baseRing <= 0 || baseRing >= maxRing || !(coarseThresholdPixels > 0f)) return baseRing;
            float threshold = wasCoarsened ? coarseThresholdPixels * (1f + math.max(hysteresis, 0f)) : coarseThresholdPixels;
            return projectedPixels < threshold ? math.min(baseRing + 1, maxRing) : baseRing;
        }
    }

    // Shared Burst-compatible per-instance frustum and projected-size culling parameters.
    public struct InstanceCullParams
    {
        public byte UseFrustum;
        public byte UseProjectedSize;
        public byte IsOrthographic;
        public Frustum6 Frustum;
        public float FrustumMargin;
        public float3 CameraPosition;
        public float3 CameraForward;
        public float PixelsPerMeterAtUnit;
        public float NearClip;
        public float MinPixels;
        public float Hysteresis;

        public static InstanceCullParams FromFrustum(in Frustum6 frustum, float margin = 0f) => new()
        {
            UseFrustum = 1,
            Frustum = frustum,
            FrustumMargin = math.max(margin, 0f)
        };

        public static InstanceCullParams FromState(in CameraFrustumState state, bool useFrustum,
            bool useProjectedSize, float frustumMargin, float minPixels, float hysteresis)
        {
            InstanceCullParams c = default;
            if (!state.Valid) return c;
            if (useFrustum)
            {
                c.UseFrustum = 1;
                c.Frustum = state.Frustum;
                c.FrustumMargin = math.max(frustumMargin, 0f);
            }
            if (useProjectedSize && minPixels > 0f)
            {
                c.UseProjectedSize = 1;
                c.IsOrthographic = (byte)(state.IsOrthographic ? 1 : 0);
                c.CameraPosition = state.Position;
                c.CameraForward = state.Forward;
                c.PixelsPerMeterAtUnit = ProjectedSizeMath.PixelsPerMeterAtUnitDepth(
                    state.IsOrthographic, state.FovDegrees, state.OrthoSize, state.EffectivePixelHeight);
                c.NearClip = state.NearClip;
                c.MinPixels = minPixels;
                c.Hysteresis = hysteresis;
            }
            return c;
        }

        public readonly bool SameAs(in InstanceCullParams other)
        {
            if (UseFrustum != other.UseFrustum || UseProjectedSize != other.UseProjectedSize)
                return false;
            if (UseFrustum != 0)
            {
                if (math.abs(FrustumMargin - other.FrustumMargin) > 1e-4f) return false;
                if (!Frustum.SameAs(in other.Frustum)) return false;
            }
            if (UseProjectedSize != 0)
            {
                if (IsOrthographic != other.IsOrthographic) return false;
                if (math.lengthsq(CameraPosition - other.CameraPosition) > 1e-4f) return false;
                if (math.dot(CameraForward, other.CameraForward) < 0.999999f) return false;
                if (math.abs(PixelsPerMeterAtUnit - other.PixelsPerMeterAtUnit) > 1e-2f) return false;
                if (math.abs(NearClip - other.NearClip) > 1e-4f) return false;
                if (math.abs(MinPixels - other.MinPixels) > 1e-4f) return false;
                if (math.abs(Hysteresis - other.Hysteresis) > 1e-4f) return false;
            }
            return true;
        }
    }
}
