using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace TheRavine.Generator
{
    // Noise and sizes of the local relief, baked once per generator; lengths are in cells, heights in shares of maxTerrainHeight.
    public struct LocalReliefField
    {
        public FastNoiseLite Detail;
        public FastNoiseLite Patch;
        public FastNoiseLite SeaNoise;
        public SeaParams Sea;
        public float HillRcp, CragRcp, MesaRcp, DuneRcp, GullyRcp, PoolRcp, PatchRcp;
        public float IslandRcp, ArchipelagoRcp;
        public float PatchFrom, PatchFull;
        public float ArchipelagoFrom, ArchipelagoFull;
        public float IslandHeight;
        public float PlainCalm;
        // The ravine wall takes no local relief: its cliff must stay closed, see docs/map/ravine.md.
        public float WallFrom, WallTo, WallMarginRcp;

        public static LocalReliefField From(ChunkGenerationSettings settings, in RavineProfile ravine, int seed)
        {
            LocalReliefSettings s = settings.localRelief;
            return new LocalReliefField
            {
                Detail = Noise.BuildNoise(s.detailNoise, seed * 13),
                Patch = Noise.BuildNoise(s.patchNoise, seed * 14),
                SeaNoise = Noise.BuildNoise(settings.seaNoiseSettings, seed * 12),
                Sea = SeaParams.From(settings),
                HillRcp = PerCell(s.hillSize),
                CragRcp = PerCell(s.cragSize),
                MesaRcp = PerCell(s.mesaSize),
                DuneRcp = PerCell(s.duneSize),
                GullyRcp = PerCell(s.gullySize),
                PoolRcp = PerCell(s.poolSize),
                PatchRcp = PerCell(s.patchSize),
                IslandRcp = PerCell(s.islandSize),
                ArchipelagoRcp = PerCell(s.archipelagoSize),
                PatchFrom = s.patch.x,
                PatchFull = s.patch.y,
                ArchipelagoFrom = s.archipelago.x,
                ArchipelagoFull = s.archipelago.y,
                IslandHeight = s.islandHeight / MapGenerator.maxTerrainHeight,
                PlainCalm = s.plainCalm,
                WallFrom = ravine.IsFlat ? float.MaxValue : ravine.HalfWidth,
                WallTo = ravine.IsFlat ? float.MaxValue : ravine.HalfWidth + 1f / ravine.InvRun,
                WallMarginRcp = 1f / math.max(s.wallMargin, 1f)
            };
        }

        private static float PerCell(float metres) => MapGenerator.TerrainScale / math.max(metres, 1f);

        // 0 on the ravine wall, 1 beyond the margin from it.
        public readonly float OffWall(float y)
        {
            float z = math.abs(y) * MapGenerator.TerrainScale;
            return math.saturate(math.max(WallFrom - z, z - WallTo) * WallMarginRcp);
        }

        // 0..1 share of a kind of relief at the place: every kind has patches of its own.
        public float PatchOf(float x, float y, float kind)
            => math.smoothstep(PatchFrom, PatchFull, Patch.GetNoise(x * PatchRcp + kind * 37.3f, y * PatchRcp - kind * 17.9f) * 0.5f + 0.5f);

        public float DetailAt(float x, float y, float rcp, float kind)
            => Detail.GetNoise(x * rcp + kind * 53.1f, y * rcp + kind * 29.7f);
    }

    // Relief of the size of a walk, by the rules of the biome: crags, frequent hills, mesas, dunes, gullies, pools; islands in the ocean.
    // Runs after BiomeModifierJob, on its heights and climate.
    [BurstCompile(FloatPrecision.Low, FloatMode.Fast, DisableSafetyChecks = true)]
    public struct LocalReliefJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<float2> climate;
        [ReadOnly] public NativeArray<float> riverBlend;
        [ReadOnly] public NativeArray<float> biomeCentersT;
        [ReadOnly] public NativeArray<float> biomeCentersM;
        [ReadOnly] public NativeArray<BiomeRelief> biomeRelief;
        [ReadOnly] public LocalReliefField field;
        public NativeArray<float> heights;
        public int worldX;
        public int worldY;
        public int step;
        // For the land seen from afar: what is smaller than its samples is left out.
        public bool islandsOnly;
        public float blendRadiusRcp2;

        private const int side = MapGenerator.TerrainSide;
        private const float MinShare = 0.001f;
        private const float MinWeight = 1e-5f;

        private const float ShoreFrom = 0.05f, ShoreFull = 0.22f;
        private const float HighFrom = 1.3f, HighFull = 2.2f;
        private const float GullyFloor = 0.075f;
        private const float PoolBed = 0.03f, MarshGround = 0.065f, MarshTussock = 0.03f, MarshFrom = 0.35f, MarshTo = 0.6f;

        private const float Hills = 1f, Crags = 2f, Mesas = 3f, Dunes = 4f, Gullies = 5f, Pools = 6f, Islands = 7f, Archipelagos = 8f;

        public void Execute(int idx)
        {
            float x = worldX + idx % side * step;
            float y = worldY + idx / side * step;
            float offWall = field.OffWall(y);
            if (offWall <= 0f) return;

            float h = heights[idx];
            float start = field.Sea.StartLand(x, y);
            field.Sea.Evaluate(field.SeaNoise.GetNoise(x, y) * 0.5f + 0.5f, start, out float ocean, out float plain);

            if (ocean > 0f && field.IslandHeight > 0f) h = RaiseIslands(h, x, y, ocean * offWall);
            if (islandsOnly)
            {
                heights[idx] = h;
                return;
            }

            float share = offWall * (1f - start) * (1f - field.PlainCalm * plain) * (1f - math.saturate(riverBlend[idx] * 2f))
                * math.smoothstep(ShoreFrom, ShoreFull, h) * (1f - math.smoothstep(HighFrom, HighFull, h));
            if (share > MinShare) h = AddRelief(h, x, y, share, ReliefOf(climate[idx]));

            heights[idx] = h;
        }

        private float RaiseIslands(float h, float x, float y, float ocean)
        {
            float group = math.smoothstep(field.ArchipelagoFrom, field.ArchipelagoFull,
                field.Patch.GetNoise(x * field.ArchipelagoRcp + Archipelagos, y * field.ArchipelagoRcp - Archipelagos) * 0.5f + 0.5f) * ocean;
            if (group <= MinShare) return h;

            float n = field.DetailAt(x, y, field.IslandRcp, Islands) * 0.5f + 0.5f;
            float island = math.smoothstep(0.42f, 0.72f, n) * group;
            return math.max(h, math.lerp(h, field.IslandHeight * (0.5f + n), island));
        }

        // The cube keeps the character of the nearest biome: a plain mean of neighbours evens all of them out.
        private BiomeRelief ReliefOf(float2 place)
        {
            BiomeRelief sum = default;
            float total = MinWeight;
            for (int b = 0; b < biomeCentersT.Length; b++)
            {
                float dt = place.x - biomeCentersT[b];
                float dm = place.y - biomeCentersM[b];
                float w = math.saturate(1f - (dt * dt + dm * dm) * blendRadiusRcp2);
                w = w * w * w;
                BiomeRelief r = biomeRelief[b];
                total += w;
                sum.hills += w * r.hills;
                sum.crags += w * r.crags;
                sum.mesas += w * r.mesas;
                sum.dunes += w * r.dunes;
                sum.gullies += w * r.gullies;
                sum.pools += w * r.pools;
            }

            float rcp = 1f / total;
            sum.hills *= rcp;
            sum.crags *= rcp;
            sum.mesas *= rcp;
            sum.dunes *= rcp;
            sum.gullies *= rcp;
            sum.pools *= rcp;
            return sum;
        }

        private float AddRelief(float h, float x, float y, float share, in BiomeRelief relief)
        {
            float ground = h;

            if (relief.hills > MinShare)
            {
                float n = math.saturate(field.DetailAt(x, y, field.HillRcp, Hills) * 0.6f + 0.4f);
                h += relief.hills * share * field.PatchOf(x, y, Hills) * n * n * (3f - 2f * n);
            }

            if (relief.crags > MinShare)
            {
                float patch = field.PatchOf(x, y, Crags) * share;
                if (patch > MinShare)
                {
                    float n = field.DetailAt(x, y, field.CragRcp, Crags) * 0.5f + 0.5f;
                    float wall = math.smoothstep(0.54f, 0.68f, n);
                    float top = 0.55f + 0.9f * math.saturate((n - 0.54f) * 3f);
                    h += relief.crags * patch * wall * top;
                }
            }

            if (relief.mesas > MinShare)
            {
                float patch = field.PatchOf(x, y, Mesas) * share;
                if (patch > MinShare)
                {
                    // Two flat steps with steep sides.
                    float n = field.DetailAt(x, y, field.MesaRcp, Mesas) * 0.5f + 0.5f;
                    h += relief.mesas * patch * (0.6f * math.smoothstep(0.52f, 0.56f, n) + 0.4f * math.smoothstep(0.64f, 0.67f, n));
                }
            }

            if (relief.dunes > MinShare)
            {
                float patch = field.PatchOf(x, y, Dunes) * share;
                if (patch > MinShare)
                {
                    // Long gentle windward side, short lee side; the crests wander with the noise.
                    float t = math.frac((x * 0.8f + y * 0.6f) * field.DuneRcp + field.DetailAt(x, y, field.HillRcp, Dunes) * 1.3f);
                    float wave = t < 0.7f ? t / 0.7f : (1f - t) / 0.3f;
                    float crest = field.PatchOf(x * 6f, y * 6f, Dunes);
                    h += relief.dunes * patch * wave * wave * (3f - 2f * wave) * (0.35f + 0.65f * crest);
                }
            }

            if (relief.gullies > MinShare)
            {
                float patch = field.PatchOf(x, y, Gullies) * share;
                if (patch > MinShare)
                {
                    float n = 1f - math.abs(field.DetailAt(x, y, field.GullyRcp, Gullies));
                    float cut = math.smoothstep(0.86f, 0.97f, n) * patch;
                    h = math.lerp(h, math.max(h - relief.gullies, math.min(h, GullyFloor)), cut);
                }
            }

            if (relief.pools > MinShare)
            {
                // Low ground of the biome sinks to a flat marsh just above the water, pools lie in it.
                float marsh = math.smoothstep(0.15f, 0.45f, relief.pools * share * (1f - math.smoothstep(MarshFrom, MarshTo, ground)));
                float n = field.DetailAt(x, y, field.PoolRcp, Pools) * 0.5f + 0.5f;
                h = math.lerp(h, MarshGround + MarshTussock * n, marsh);
                h = math.lerp(h, PoolBed, marsh * math.smoothstep(0.52f, 0.62f, n));
            }

            return h;
        }
    }
}
