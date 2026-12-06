using System.Runtime.CompilerServices;
using Unity.Mathematics;
using TheRavine.Extensions;

namespace TheRavine.Generator
{
    public static class SoilGrid
    {
        public const int Side = 16;
        public const int Cells = Side * Side;
        public const int CellShift = 2;
        public const int ChunkSide = MapGenerator.TerrainSide;
        private const int LocalMask = ChunkSide - 1;
        private const float InvTerrainScale = MapGenerator.InvTerrainScale;
        public const float Floor = 1f / 1024f;
        private const float Quantum = 255f;

        private const int LayoutCheck = 1 / (ChunkSide == Side << CellShift ? 1 : 0);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int OfLocalCell(int localX, int localZ)
            => ((localZ >> CellShift) << 4) | (localX >> CellShift);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int OfCellIndex(int cellIdx)
            => OfLocalCell(cellIdx & LocalMask, cellIdx >> MapGenerator.TerrainRowShift);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int OfWorld(float wx, float wz)
            => OfLocalCell((int)math.floor(wx * InvTerrainScale) & LocalMask, (int)math.floor(wz * InvTerrainScale) & LocalMask);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long ChunkOfWorld(float wx, float wz)
            => Position2Int.Pack((int)math.floor(wx * InvTerrainScale) >> MapGenerator.TerrainRowShift, (int)math.floor(wz * InvTerrainScale) >> MapGenerator.TerrainRowShift);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte Quantize(float value) => (byte)(math.saturate(value) * Quantum + 0.5f);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Dequantize(byte value) => value * (1f / Quantum);
    }
}
