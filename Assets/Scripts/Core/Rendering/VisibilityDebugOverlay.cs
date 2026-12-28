using System;
using Unity.Mathematics;
using UnityEngine;

namespace TheRavine.Base
{
    public struct VisibilityDebugEntry
    {
        public float3 Min;
        public float3 Max;
        public VisibilityCullReason Reason;
        public VisibilityCategory Category;
        public int Count;
    }

    // Bounded zero-allocation collector for developer visibility visualization.
    // Disabled by default: every caller checks IsEnabled first so there is zero traversal cost when off.
    public static class VisibilityDebugOverlay
    {
        public const int MaxEntries = 2048;

        private static bool enabled;
        private static readonly VisibilityDebugEntry[] Entries = new VisibilityDebugEntry[MaxEntries];
        private static int count;
        private static int lastFrame = -1;

        public static bool IsEnabled => enabled;
        public static int Count => count;
        public static VisibilityDebugEntry[] Buffer => Entries;

        public static void SetEnabled(bool value)
        {
            if (enabled == value) return;
            enabled = value;
            if (!value)
            {
                count = 0;
                lastFrame = -1;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset()
        {
            enabled = false;
            count = 0;
            lastFrame = -1;
        }

        public static void BeginFrame(int frame)
        {
            if (!enabled || frame == lastFrame) return;
            lastFrame = frame;
            count = 0;
        }

        public static void Record(float3 min, float3 max, VisibilityCullReason reason, VisibilityCategory category, int itemCount = 1)
        {
            if (!enabled || count >= MaxEntries) return;
            Entries[count++] = new VisibilityDebugEntry
            {
                Min = min,
                Max = max,
                Reason = reason,
                Category = category,
                Count = itemCount
            };
        }

        public static Color ColorFor(VisibilityCullReason reason) => reason switch
        {
            VisibilityCullReason.Visible => new Color(0.15f, 0.9f, 0.25f, 0.9f),
            VisibilityCullReason.Intersecting => new Color(0.95f, 0.9f, 0.15f, 0.9f),
            VisibilityCullReason.FrustumCulled => new Color(0.55f, 0.55f, 0.55f, 0.6f),
            VisibilityCullReason.TerrainOccluded => new Color(0.95f, 0.2f, 0.2f, 0.95f),
            VisibilityCullReason.ShadowOnly => new Color(0.2f, 0.5f, 1f, 0.9f),
            VisibilityCullReason.ProjectedSizeCulled => new Color(0.75f, 0.25f, 0.95f, 0.9f),
            VisibilityCullReason.UncertainRetained => new Color(1f, 0.55f, 0.1f, 0.9f),
            _ => Color.cyan
        };
    }
}
