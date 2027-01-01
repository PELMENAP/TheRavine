using System;
using Unity.Mathematics;

using TheRavine.ViewControl;

namespace TheRavine.Generator
{
    // Blocks outside the view whose shadow can still fall near the viewer. A sun below the horizon counts the same way:
    // its rays rise through the ground, and the ground on the way has to stop them.
    public readonly struct SunReach : IEquatable<SunReach>
    {
        public const float BlockWorld = MapGenerator.WindowSide * MapGenerator.chunkSize;
        private const float ReachStep = BlockWorld * 0.25f;

        public readonly float2 Toward;
        public readonly float Length;
        public readonly float Radius;

        private SunReach(float2 toward, float length, float radius)
        {
            Toward = toward;
            Length = length;
            Radius = radius;
        }

        // height: the tallest thing that can cast; radius: how far from the window centre shadows are seen.
        // Direction and length are rounded, so a moving sun changes the value only now and then.
        public static SunReach From(float3 toSun, float height, float radius, float limit)
        {
            float flat = math.length(toSun.xz);
            if (!(flat > 1e-3f) || !(height > 0f) || !(limit > 0f)) return default;

            float length = math.min(height * flat / math.max(math.abs(toSun.y), 1e-3f), limit);
            math.sincos(math.radians(math.round(math.degrees(math.atan2(toSun.x, toSun.z)))), out float s, out float c);
            return new SunReach(new float2(s, c), math.ceil(length / ReachStep) * ReachStep, radius);
        }

        public bool Contains(int bx, int bz)
        {
            if (Length <= 0f) return false;

            float2 at = new float2(bx, bz) * BlockWorld;
            float near = Radius + 0.5f * BlockWorld * math.csum(math.abs(Toward));
            float along = math.dot(at, Toward);
            float across = math.abs(at.x * Toward.y - at.y * Toward.x);
            return across <= near && along >= -near && along <= Length + near;
        }

        // Appends the casting blocks outside the wedge after the first `count` entries, nearest ring first.
        public int Append(ViewSector sector, int ringCount, ViewBlock[] output, int count)
        {
            if (Length <= 0f) return count;

            ringCount = math.min(ringCount, ViewWedge.MaxBlockRadius);
            for (int ring = 1; ring <= ringCount; ring++)
            for (int bz = -ring; bz <= ring; bz++)
            for (int bx = -ring; bx <= ring; bx++)
            {
                if (ViewWedge.Ring(bx, bz) != ring || ViewWedge.Contains(sector, bx, bz) || !Contains(bx, bz)) continue;
                output[count++] = new ViewBlock { X = bx, Z = bz, Ring = ring };
            }
            return count;
        }

        public static int BlocksInRings(int ringCount)
        {
            int side = 2 * math.clamp(ringCount, 0, ViewWedge.MaxBlockRadius) + 1;
            return side * side - 1;
        }

        public bool Equals(SunReach other) => Toward.Equals(other.Toward) && Length == other.Length && Radius == other.Radius;
        public override bool Equals(object obj) => obj is SunReach other && Equals(other);
        public override int GetHashCode() => (int)math.hash(new float4(Toward, Length, Radius));
    }
}
