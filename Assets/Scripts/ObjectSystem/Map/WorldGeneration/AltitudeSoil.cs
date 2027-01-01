using System;
using System.Runtime.CompilerServices;
using Unity.Mathematics;
using UnityEngine;

namespace TheRavine.Generator
{
    // The law of thin soil: how much of the richness of low ground the soil holds at a world height.
    // Plants, trees, their seeds and cells all read this one curve; a default value leaves the soil as it is.
    [Serializable]
    public struct AltitudeSoil
    {
        [Tooltip("World height where the soil starts to thin, metres")]
        public float from;
        [Tooltip("World height where it is the poorest, metres")]
        public float to;
        [Tooltip("Share of the richness left there")]
        [Range(0f, 1f)] public float floor;

        public static AltitudeSoil Default => new() { from = 60f, to = 260f, floor = 0.08f };

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly float ShareAt(float height)
            => to > from ? math.lerp(1f, floor, math.smoothstep(from, to, height)) : 1f;
    }
}
