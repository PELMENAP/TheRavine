using Unity.Burst;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Jobs;

namespace TheRavine.Generator
{
    [BurstCompile(FloatPrecision.Low, FloatMode.Fast, DisableSafetyChecks = true)]
    public struct TerrainFinalizeJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<float> heightValues;
        [ReadOnly] public NativeArray<float2> climateValues;
        [ReadOnly] public NativeArray<float> regionThresholds;
        [ReadOnly] public NativeArray<float> biomeCentersT;
        [ReadOnly] public NativeArray<float> biomeCentersM;
        [ReadOnly] public int mountainRegionIndex;
        [ReadOnly] public RavineProfile ravine;
        [ReadOnly] public float2 origin;
        private const float cellWorldDist = 1f / (MapGenerator.TerrainScale * 2f);

        [WriteOnly] public NativeArray<int> regionMap;
        [WriteOnly] public NativeArray<ushort> biomeMap;
        [WriteOnly] public NativeArray<byte> moveCost;

        private const float MaxGradient = 2.7475f;
        private const float InvMaxGradient = 1f / MaxGradient;

        public void Execute(int index)
        {
            float2 cell = ChunkGenerator.CellWorld(origin, index);
            bool wall = RavineProfile.IsWall(ravine.Blend(cell.y));

            float h = heightValues[index];
            int regionIndex = 0;
            for (int i = 0; i < regionThresholds.Length; i++)
            {
                if (h >= regionThresholds[i]) regionIndex = i;
                else break;
            }
            if (wall) regionIndex = mountainRegionIndex;
            regionMap[index] = regionIndex;

            if (regionIndex == mountainRegionIndex)
            {
                biomeMap[index] = 0;
            }
            else
            {
                float2 climate = climateValues[index];
                float temp = climate.x;
                float moist = climate.y;
                int best = 0;
                float bestD2 = float.MaxValue;
                for (int b = 0; b < biomeCentersT.Length; b++)
                {
                    float dt = temp - biomeCentersT[b];
                    float dm = moist - biomeCentersM[b];
                    float d2 = dt * dt + dm * dm;
                    if (d2 < bestD2) { bestD2 = d2; best = b; }
                }
                biomeMap[index] = (ushort)best;
            }

            int x = index % MapGenerator.TerrainSide;
            int z = index / MapGenerator.TerrainSide;

            int x0 = math.max(0, x - 1);
            int x1 = math.min(MapGenerator.TerrainSide - 1, x + 1);
            int z0 = math.max(0, z - 1);
            int z1 = math.min(MapGenerator.TerrainSide - 1, z + 1);

            float scale = MapGenerator.maxTerrainHeight * cellWorldDist;
            float dx = (heightValues[z * MapGenerator.TerrainSide + x1] - heightValues[z * MapGenerator.TerrainSide + x0]) * scale;
            float dz = (heightValues[z1 * MapGenerator.TerrainSide + x]  - heightValues[z0 * MapGenerator.TerrainSide + x])  * scale;

            if (wall)
            {
                const float step = MapGenerator.TerrainScale;
                dx += (ravine.Surface(cell.x + step, cell.y) - ravine.Surface(cell.x - step, cell.y)) * cellWorldDist;
                dz += (ravine.Surface(cell.x, cell.y + step) - ravine.Surface(cell.x, cell.y - step)) * cellWorldDist;
            }

            float gradient = math.sqrt(dx * dx + dz * dz);
            if (gradient >= MaxGradient)
            {
                moveCost[index] = 0;
                return;
            }
            moveCost[index] = (byte)math.clamp((1f - gradient * InvMaxGradient) * 255f, 0f, 255f);
        }
    }
}

