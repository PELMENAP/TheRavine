using System.Runtime.CompilerServices;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace TheRavine.Generator
{
    public readonly unsafe struct RavineProfile
    {
        private const float InvCell = 1f / RavineRidge.CellSize;

        public readonly float HalfWidth;
        public readonly float InvRun;
        public readonly float Height;

        // Owned by RavineRidge; without it the wall is a plain slope.
        [NativeDisableUnsafePtrRestriction] private readonly float* ridge;
        [NativeDisableUnsafePtrRestriction] private readonly float2* rowRange;
        private readonly int rows;

        public RavineProfile(float halfWidth, float wallRun, float wallHeight)
        {
            HalfWidth = math.max(halfWidth, 0f);
            InvRun = math.rcp(math.max(wallRun, 1e-3f));
            Height = math.max(wallHeight, 0f);
            ridge = null;
            rowRange = null;
            rows = 0;
        }

        private RavineProfile(in RavineProfile plain, RavineRidge range) : this(plain.HalfWidth, math.rcp(plain.InvRun), plain.Height)
        {
            ridge = range.Heights;
            rowRange = range.RowRange;
            rows = range.Rows;
        }

        public static RavineProfile From(ChunkGenerationSettings settings) =>
            new(settings.ravineHalfWidth, (RavineRidge.RowsOf(settings.ravineRidgeRun) - 1) * RavineRidge.CellSize, settings.ravineWallHeight);

        public RavineProfile With(RavineRidge range) => range == null || IsFlat ? this : new RavineProfile(in this, range);

        public RavineProfile WithoutRidge() => new(HalfWidth, math.rcp(InvRun), Height);

        public bool IsFlat => Height <= 0f;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float Blend(float z) =>
            math.select(math.saturate((math.abs(z) - HalfWidth) * InvRun), 0f, Height <= 0f);

        // The plain slope between the valley and the plateau. The ground on the wall is Surface.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float Elevation(float z) => Height * Blend(z);

        // Ground under the relief: 0 in the valley, the mountain range on the wall, the wall height on the plateau.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float Surface(float x, float z)
        {
            float t = Blend(z);
            return ridge == null || !IsWall(t) ? Height * t : Ridge(x, z);
        }

        // Water stands at the level of the valley up to the plateau: the foot of the range is a shore like any other.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float WaterBase(float z) => math.select(0f, Height, IsPlateau(Blend(z)));

        // Uniform cubic B-spline, the same kernel as RavineRidgeHeight in RavineProfile.hlsl. The other side is half a period away.
        private float Ridge(float x, float z)
        {
            float u = x * InvCell + math.select(0f, RavineRidge.Columns / 2, z < 0f);
            float v = (math.abs(z) - HalfWidth) * InvCell;
            float fu = math.floor(u);
            float fv = math.floor(v);
            float4 a = SplineWeights(u - fu);
            float4 b = SplineWeights(v - fv);
            int column = (int)fu;
            int row = (int)fv;

            float sum = 0f;
            for (int j = 0; j < 4; j++)
            {
                float* line = ridge + math.clamp(row + j - 1, 0, rows - 1) * RavineRidge.Columns;
                float4 h = new(line[Wrap(column - 1)], line[Wrap(column)], line[Wrap(column + 1)], line[Wrap(column + 2)]);
                sum += math.dot(a, h) * b[j];
            }
            return sum;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Wrap(int column)
        {
            column %= RavineRidge.Columns;
            return column + math.select(0, RavineRidge.Columns, column < 0);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float4 SplineWeights(float t)
        {
            float s = 1f - t;
            float t2 = t * t;
            float t3 = t2 * t;
            return new float4(s * s * s, 3f * t3 - 6f * t2 + 4f, -3f * t3 + 3f * t2 + 3f * t + 1f, t3) * (1f / 6f);
        }

        public float2 ElevationRange(float z0, float z1)
        {
            if (rowRange != null) return RidgeRange(z0, z1);

            float a = Elevation(z0);
            float b = Elevation(z1);
            float low = math.select(math.min(a, b), 0f, z0 <= 0f && z1 >= 0f);
            return new float2(low, math.max(a, b));
        }

        private float2 RidgeRange(float z0, float z1)
        {
            float near = math.select(math.min(math.abs(z0), math.abs(z1)), 0f, z0 <= 0f && z1 >= 0f) - HalfWidth;
            float far = math.max(math.abs(z0), math.abs(z1)) - HalfWidth;
            if (far <= 0f) return float2.zero;

            int first = math.clamp((int)math.floor(near * InvCell) - 1, 0, rows - 1);
            int last = math.clamp((int)math.floor(far * InvCell) + 2, 0, rows - 1);
            float2 range = rowRange[first];
            for (int i = first + 1; i <= last; i++)
                range = new float2(math.min(range.x, rowRange[i].x), math.max(range.y, rowRange[i].y));
            return range;
        }

        // How far from the axis of the valley the air at this height is still free of the wall.
        public float FaceZ(float height)
        {
            if (rowRange == null)
                return HalfWidth + (Height > 0f ? math.saturate(height / Height) : 1f) * math.rcp(InvRun);

            int highest = 0;
            for (int i = 0; i < rows; i++)
            {
                if (rowRange[i].y >= height) return HalfWidth + math.max(i - 1, 0) * RavineRidge.CellSize;
                if (rowRange[i].y > rowRange[highest].y) highest = i;
            }
            return HalfWidth + highest * RavineRidge.CellSize;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsValley(float t) => t <= 0f;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsWall(float t) => t > 0f && t < 1f;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsPlateau(float t) => t >= 1f;
    }
}
