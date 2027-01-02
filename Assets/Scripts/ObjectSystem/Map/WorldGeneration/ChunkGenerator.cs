using System;
using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Events;

using TheRavine.Extensions;

namespace TheRavine.Generator
{
    public sealed class ErosionBudget
    {
        public long LimitTicks;

        private int frame = -1;
        private long spent;

        public bool CanStart()
        {
            int now = Time.frameCount;
            if (now != frame)
            {
                frame = now;
                spent = 0L;
            }
            return spent < LimitTicks;
        }

        public void Spend(long ticks) => spent += ticks;
    }

    public sealed class ChunkGenerator : IDisposable
    {
        private const int terrainSide    = MapGenerator.TerrainSide;
        private const int terrainScale   = MapGenerator.TerrainScale;
        private const int totalCells     = terrainSide * terrainSide;
        private const float maxTerrainHeight = MapGenerator.maxTerrainHeight;
        private const float chunkWorld = MapGenerator.chunkSize;

        private readonly ChunkGenerationSettings settings;
        private readonly RavineProfile ravine;
        private readonly Noise noise;
        private NativeArray<float> noiseMap;
        private NativeArray<float> deltaMap;
        private readonly NativeArray<float> riverMap, temperatureMap, moistureMap;
        private NativeArray<float> biomeHeightMap;
        private NativeArray<float2> climateMap;
        private readonly NativeArray<float> riverBlendMap;
        private readonly NativeArray<float2> riverShapeMap;
        private readonly NativeArray<float> erosionScaleMap;
        private NativeArray<LandformParams> landforms;
        private readonly NativeArray<int>   heightResult;
        private readonly NativeArray<ushort> biomeResult;
        private readonly NativeArray<float> biomeCentersT, biomeCentersM, regionThresholds;

        private readonly NativeArray<float> biomeHeightScale;
        private readonly NativeArray<float> biomeHeightOffset;
        private readonly NativeArray<BiomeRelief> biomeRelief;
        private readonly NativeArray<float> biomeRocks;
        private readonly LocalReliefField localRelief;

        private readonly NativeArray<byte> biomeHasRiver, noRiver;

        private readonly NativeArray<float> riverCenter;
        private readonly NativeArray<float> riverRadiusRcp;
        private readonly NativeArray<float> riverBedHeight;

        private readonly NativeArray<byte> moveCost;
        private NativeArray<ObjectSpawnConfig> spawnConfigs;
        private NativeArray<ObjectInstInfo> spawnOutput;
        private NativeReference<int> spawnCount;
        private NativeArray<byte> spawnGridBuffer;
        private NativeArray<float> waterPad;
        private readonly int[] ringConfigEnd;
        private readonly Vector2Int[][] spawnFootprints;
        private readonly bool spawnEnabled;
        private readonly int worldSeed;
        private readonly AltitudeSoil altitudeSoil;
        private readonly StructureTable structures;
        private StructureCollapse structureCollapse;
        private NativeArray<StructurePlacement> structureOutput;
        private NativeReference<int> structureCount;
#if UNITY_ASSERTIONS
        private bool inFlight;
#endif
                
        public UnityAction<Vector2Int, int, int, Vector2Int> onSpawnPoint;

        public ChunkGenerator(
            ChunkGenerationSettings settings,
            RavineProfile ravine,
            int seed,
            AltitudeSoil altitudeSoil = default)
        {
            this.altitudeSoil = altitudeSoil;
            this.settings     = settings;
            this.ravine       = ravine;
            worldSeed         = seed;
            spawnEnabled      = settings.endlessFlag != null && settings.endlessFlag.Length > 2 && settings.endlessFlag[2];
            noise = new(settings, seed);

            int landformCount = settings.landforms?.Length ?? 0;
            landforms = new NativeArray<LandformParams>(landformCount, Allocator.Persistent);
            for (int i = 0; i < landformCount; i++)
                landforms[i] = LandformParams.From(settings.landforms[i]);

            noiseMap       = new NativeArray<float>(totalCells, Allocator.Persistent);
            deltaMap       = new NativeArray<float>(totalCells, Allocator.Persistent);

            riverMap       = new NativeArray<float>(totalCells, Allocator.Persistent);
            riverShapeMap  = new NativeArray<float2>(totalCells, Allocator.Persistent);
            erosionScaleMap = new NativeArray<float>(totalCells, Allocator.Persistent);
            temperatureMap = new NativeArray<float>(totalCells, Allocator.Persistent);
            moistureMap    = new NativeArray<float>(totalCells, Allocator.Persistent);

            heightResult = new NativeArray<int>(totalCells, Allocator.Persistent);
            biomeResult  = new NativeArray<ushort>(totalCells, Allocator.Persistent);

            int biomeCount = settings.biomesSettings?.Length ?? 0;

            biomeCentersT     = new NativeArray<float>(biomeCount, Allocator.Persistent);
            biomeCentersM     = new NativeArray<float>(biomeCount, Allocator.Persistent);

            for (int i = 0; i < biomeCount; i++)
            {
                Vector2 center = settings.biomesSettings[i].Center;
                biomeCentersT[i] = center.x;
                biomeCentersM[i] = center.y;
            }

            regionThresholds = new NativeArray<float>(settings.regions.Length, Allocator.Persistent);
            for (int i = 0; i < settings.regions.Length; i++)
                regionThresholds[i] = settings.regions[i].height;

            biomeHeightMap = new NativeArray<float>(totalCells, Allocator.Persistent);
            climateMap     = new NativeArray<float2>(totalCells, Allocator.Persistent);
            riverBlendMap  = new NativeArray<float>(totalCells, Allocator.Persistent);

            biomeHeightScale = new NativeArray<float>(biomeCount, Allocator.Persistent);
            biomeHeightOffset = new NativeArray<float>(biomeCount, Allocator.Persistent);
            biomeRelief = new NativeArray<BiomeRelief>(biomeCount, Allocator.Persistent);
            biomeRocks = new NativeArray<float>(biomeCount, Allocator.Persistent);
            localRelief = LocalReliefField.From(settings, ravine, worldSeed);

            biomeHasRiver = new NativeArray<byte>(biomeCount, Allocator.Persistent);
            noRiver = new NativeArray<byte>(biomeCount, Allocator.Persistent);

            riverCenter = new NativeArray<float>(biomeCount, Allocator.Persistent);
            riverRadiusRcp = new NativeArray<float>(biomeCount, Allocator.Persistent);

            riverBedHeight = new NativeArray<float>(biomeCount, Allocator.Persistent);

            for (int i = 0; i < biomeCount; i++)
            {
                var biome = settings.biomesSettings[i];

                biomeHeightScale[i] = biome.heightScale;
                biomeHeightOffset[i] = biome.heightOffset;
                biomeRelief[i] = biome.relief.InShares(MapGenerator.maxTerrainHeight);
                biomeRocks[i] = biome.rocks;

                biomeHasRiver[i] =
                    biome.hasRivers
                        ? (byte)1
                        : (byte)0;

                RiverBlendSettings rs = biome.riverBlend;

                float center =
                    (rs.riverMin + rs.riverMax) * 0.5f;

                float radius =
                    (rs.riverMax - rs.riverMin) * 0.5f +
                    rs.influenceWidth;

                riverCenter[i] = center;
                riverRadiusRcp[i] =
                    radius > 0f
                        ? math.rcp(radius)
                        : 0f;

                riverBedHeight[i] =
                    rs.riverBedHeight;
            }

            moveCost = new NativeArray<byte>(totalCells, Allocator.Persistent);

            spawnOutput     = new NativeArray<ObjectInstInfo>(math.max(1, settings.maxObjectsPerChunk), Allocator.Persistent);
            spawnCount      = new NativeReference<int>(0, Allocator.Persistent);
            spawnGridBuffer = new NativeArray<byte>(totalCells, Allocator.Persistent);
            spawnConfigs    = SpawnConfigBaker.BakeSpawnConfigs(settings.spawnProfiles, Allocator.Persistent, out ringConfigEnd, out ObjectInfo[] spawnInfos);
            spawnFootprints = BakeSpawnFootprints(spawnInfos);

            if (spawnEnabled && settings.structurePresets != null && settings.structurePresets.Length > 0)
            {
                structures = StructureTable.Bake(settings.structurePresets, Allocator.Persistent);
                structureCollapse = StructureCollapse.Create(Allocator.Persistent);
                structureOutput = new NativeArray<StructurePlacement>(math.max(1, settings.maxStructurePlacements), Allocator.Persistent);
                structureCount = new NativeReference<int>(0, Allocator.Persistent);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint ChunkSeed(int x, int z) => math.hash(new int3(x, z, worldSeed));

        public int Generate(ChunkData chunkData, long centre, int ring, int baseEpochs, int catchUpEpochs, ErosionBudget budget, out bool budgetHit)
        {
#if UNITY_ASSERTIONS
            Debug.Assert(!inFlight, "[ChunkGenerator] Generate must not overlap another Generate, CatchUpTerrain or SampleFar call on the same instance.");
            inFlight = true;
            try
            {
#endif
            ring = math.clamp(ring, 0, ObjectInfo.MaxVisibleRings);
            baseEpochs = math.max(baseEpochs, 1);
            int2 chunkOrigin = new(Position2Int.GetX(centre), Position2Int.GetY(centre));
            uint hash = ChunkSeed(chunkOrigin.x, chunkOrigin.y);
            float2 origin = (float2)chunkOrigin * chunkWorld;

            JobHandle biomeHandle = ScheduleLand(
                chunkOrigin.x * MapGenerator.TerrainSide, chunkOrigin.y * MapGenerator.TerrainSide, 1, false);

            if (CrossesWall(origin.y))
                biomeHandle = new RangeCalmJob
                {
                    heights = biomeHeightMap,
                    ravine = ravine,
                    origin = origin,
                    keptShare = settings.ravineReliefShare
                }.Schedule(totalCells, 64, biomeHandle);

            JobHandle erosionHandle = ScheduleErosion(hash, 0, biomeHandle);
            for (int epoch = 1; epoch < baseEpochs; epoch++)
                erosionHandle = ScheduleErosion(hash, epoch, erosionHandle);

            int applied = 0;
            budgetHit = false;
            if (catchUpEpochs > 0)
            {
                erosionHandle.Complete();
                applied = RunEpochs(hash, baseEpochs, catchUpEpochs, budget, out budgetHit);
            }

            JobHandle finalizeHandle = new TerrainFinalizeJob
            {
                heightValues = biomeHeightMap,

                climateValues = climateMap,

                regionThresholds = regionThresholds,

                biomeCentersT = biomeCentersT,
                biomeCentersM = biomeCentersM,

                mountainRegionIndex = settings.mountainRegionIndex,
                ravine = ravine,
                origin = origin,

                regionMap = heightResult,
                biomeMap = biomeResult,
                moveCost = moveCost
            }.Schedule(totalCells, 64, erosionHandle);

            JobHandle fillHandle = new FillChunkArraysJob
            {
                height = biomeHeightMap,
                biome = biomeResult,
                moveCostIn = moveCost,
                climateIn = climateMap,
                riverIn = riverBlendMap,
                heightScale = maxTerrainHeight,
                ravine = ravine,
                origin = origin,
                heightRaw = chunkData.HeightRaw,
                biomeMap = chunkData.BiomeMap,
                moveCostOut = chunkData.MoveCost,
                climateOut = chunkData.Climate,
                riverOut = chunkData.RiverBlend
            }.ScheduleParallel(totalCells, 256, finalizeHandle);

            if (spawnEnabled)
            {
                fillHandle.Complete();
                RunStructures(chunkData, chunkOrigin, hash);
                RunSpawn(chunkData, chunkOrigin, hash, 0, ringConfigEnd[ring]);
                chunkData.DetailLevel = (byte)ring;
            }
            else
            {
                fillHandle.Complete();
                chunkData.DetailLevel = 0;
            }

            chunkData.CommitGeneration(false);
            chunkData.CommitErosion(baseEpochs + applied);
            return applied;
#if UNITY_ASSERTIONS
            }
            finally { inFlight = false; }
#endif
        }

        /// <summary>
        /// Samples large-scale land shapes before erosion, one sample for every <paramref name="step"/> cells (oceans, plains, hills, massifs, islands).
        /// Rivers and local relief are omitted. Main thread only: must not be called while <see cref="Generate"/> or <see cref="CatchUpTerrain"/> is running
        /// on this instance; the returned read-only views remain valid only until the next call to this generator.
        /// </summary>
        public void SampleFar(int worldX, int worldY, int step, out NativeArray<float>.ReadOnly heights, out NativeArray<float2>.ReadOnly climate)
        {
#if UNITY_ASSERTIONS
            Debug.Assert(!inFlight, "[ChunkGenerator] SampleFar must not be called while Generate, CatchUpTerrain or another SampleFar is in flight on the same instance.");
            inFlight = true;
            try
            {
#endif
            ScheduleLand(worldX, worldY, step, true).Complete();
            heights = biomeHeightMap.AsReadOnly();
            climate = climateMap.AsReadOnly();
#if UNITY_ASSERTIONS
            }
            finally { inFlight = false; }
#endif
        }

        private JobHandle ScheduleLand(int worldX, int worldY, int step, bool far)
        {
            JobHandle mapHandle = noise.GenerateAllMaps(
                noiseMap, riverMap, riverShapeMap, erosionScaleMap, temperatureMap, moistureMap,
                landforms,
                worldX, worldY, step);

            JobHandle biomeHandle =
                new BiomeModifierJob
                {
                    heightIn = noiseMap,
                    riverMap = riverMap,
                    riverShape = riverShapeMap,

                    temperatureMap = temperatureMap,
                    moistureMap = moistureMap,

                    biomeCentersT = biomeCentersT,
                    biomeCentersM = biomeCentersM,

                    biomeHeightScale = biomeHeightScale,
                    biomeHeightOffset = biomeHeightOffset,

                    biomeHasRiver = far ? noRiver : biomeHasRiver,

                    riverCenter = riverCenter,
                    riverRadiusRcp = riverRadiusRcp,
                    riverBedHeight = riverBedHeight,

                    blendRadiusRcp2 =
                        math.rcp(settings.biomeBlendRadius *
                                settings.biomeBlendRadius),

                    altitudeCooling =
                        settings.altitudeCooling,

                    baseWeight = settings.biomeBaseWeight,

                    heightOut = biomeHeightMap,
                    climateOut = climateMap,
                    riverBlendOut = riverBlendMap
                }.Schedule(totalCells, 64, mapHandle);

            if (settings.localRelief.enabled)
                biomeHandle = new LocalReliefJob
                {
                    climate = climateMap,
                    riverBlend = riverBlendMap,
                    biomeCentersT = biomeCentersT,
                    biomeCentersM = biomeCentersM,
                    biomeRelief = biomeRelief,
                    field = localRelief,
                    heights = biomeHeightMap,
                    worldX = worldX,
                    worldY = worldY,
                    step = step,
                    islandsOnly = far,
                    blendRadiusRcp2 = math.rcp(settings.biomeBlendRadius * settings.biomeBlendRadius)
                }.Schedule(totalCells, 64, biomeHandle);

            return biomeHandle;
        }

        private bool CrossesWall(float originZ)
        {
            float a = ravine.Blend(originZ);
            float b = ravine.Blend(originZ + chunkWorld);
            return RavineProfile.IsWall(a) || RavineProfile.IsWall(b);
        }

        private JobHandle ScheduleErosion(uint hash, int epochIndex, JobHandle dependency) =>
            new HydraulicErosionJob
            {
                seed = hash,
                epochIndex = epochIndex,
                settings = settings.erosion,

                heightMap = biomeHeightMap,
                deltaMap = deltaMap,
                erosionScale = erosionScaleMap
            }.Schedule(dependency);

        private int RunEpochs(uint hash, int firstEpoch, int count, ErosionBudget budget, out bool budgetHit)
        {
            budgetHit = false;
            int applied = 0;

            while (applied < count)
            {
                if (!budget.CanStart())
                {
                    budgetHit = true;
                    break;
                }

                long start = FrameBudget.Now;
                ScheduleErosion(hash, firstEpoch + applied, default).Complete();
                budget.Spend(FrameBudget.Now - start);
                applied++;
            }

            return applied;
        }

        public int CatchUpTerrain(ChunkData chunkData, long centre, int count, ErosionBudget budget, out bool budgetHit)
        {
            budgetHit = false;
            if (count <= 0) return 0;

#if UNITY_ASSERTIONS
            Debug.Assert(!inFlight, "[ChunkGenerator] CatchUpTerrain must not overlap another Generate, CatchUpTerrain or SampleFar call on the same instance.");
            inFlight = true;
            try
            {
#endif
            uint hash = ChunkSeed(Position2Int.GetX(centre), Position2Int.GetY(centre));
            const float invHeight = 1f / maxTerrainHeight;
            float2 origin = new float2(Position2Int.GetX(centre), Position2Int.GetY(centre)) * chunkWorld;

            if (!budget.CanStart())
            {
                budgetHit = true;
                return 0;
            }

            long scaleStart = FrameBudget.Now;
            noise.GenerateErosionScale(erosionScaleMap, landforms, Position2Int.UnpackToVector(centre)).Complete();
            budget.Spend(FrameBudget.Now - scaleStart);

            new ReliefFromHeightJob { source = chunkData.HeightRaw, target = biomeHeightMap, factor = invHeight, ravine = ravine, origin = origin }.Run(totalCells);

            int first = chunkData.ErosionEpoch;
            int applied = RunEpochs(hash, first, count, budget, out budgetHit);
            if (applied == 0) return 0;

            new HeightFromReliefJob { source = biomeHeightMap, target = noiseMap, factor = maxTerrainHeight, ravine = ravine, origin = origin }.Run(totalCells);

            foreach (var edit in chunkData.HeightEdits)
            {
                noiseMap[edit.Key] = edit.Value;
                biomeHeightMap[edit.Key] = (edit.Value - SurfaceAt(in ravine, origin, edit.Key)) * invHeight;
            }

            for (int i = 0; i < chunkData.Objects.Length; i++)
            {
                ObjectInstInfo obj = chunkData.Objects[i];
                if (obj.BaseLevel != 0 || (uint)obj.PrimaryIdx >= MapGenerator.BuildCells) continue;

                int terrainCell = MapGenerator.TerrainIdxOfBuild(obj.PrimaryIdx);
                if (obj.Position.y != chunkData.HeightRaw[terrainCell]) continue;

                float y = noiseMap[terrainCell];
                if (y == obj.Position.y) continue;

                obj.Position.y = y;
                chunkData.Objects[i] = obj;
            }

            chunkData.HeightRaw.CopyFrom(noiseMap);

            for (int i = 0; i < totalCells; i++) climateMap[i] = (float2)chunkData.Climate[i];

            new TerrainFinalizeJob
            {
                heightValues = biomeHeightMap,
                climateValues = climateMap,

                regionThresholds = regionThresholds,

                biomeCentersT = biomeCentersT,
                biomeCentersM = biomeCentersM,

                mountainRegionIndex = settings.mountainRegionIndex,
                ravine = ravine,
                origin = origin,

                regionMap = heightResult,
                biomeMap = chunkData.BiomeMap,
                moveCost = chunkData.MoveCost
            }.Schedule(totalCells, 64).Complete();

            chunkData.CommitErosion(first + applied);
            return applied;
#if UNITY_ASSERTIONS
            }
            finally { inFlight = false; }
#endif
        }

        public unsafe void BuildWaterDistance(long chunkKey, ChunkData chunkData, ChunkData[] neighborhood, float waterLevel, int requestedRing)
        {
            int ring = math.clamp(requestedRing, 1, terrainSide);
            int dim = terrainSide + 2 * ring;
            int cells = dim * dim;

            if (!waterPad.IsCreated || waterPad.Length < cells)
            {
                if (waterPad.IsCreated) waterPad.Dispose();
                waterPad = new NativeArray<float>(cells, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            }

            float* pad = (float*)waterPad.GetUnsafePtr();
            for (int i = 0; i < cells; i++) pad[i] = float.MaxValue;

            for (int sz = -1; sz <= 1; sz++)
            {
                int lz0 = sz < 0 ? terrainSide - ring : 0;
                int lz1 = sz > 0 ? ring : terrainSide;

                for (int sx = -1; sx <= 1; sx++)
                {
                    ChunkData source = neighborhood[(sz + 1) * 3 + sx + 1];
                    if (source == null || !source.HeightRaw.IsCreated) continue;

                    int lx0 = sx < 0 ? terrainSide - ring : 0;
                    int lx1 = sx > 0 ? ring : terrainSide;
                    int px0 = ring + sx * terrainSide + lx0;
                    long bytes = (long)(lx1 - lx0) * sizeof(float);
                    float* from = (float*)source.HeightRaw.GetUnsafeReadOnlyPtr();

                    for (int lz = lz0; lz < lz1; lz++)
                    {
                        int pz = ring + sz * terrainSide + lz;
                        UnsafeUtility.MemCpy(pad + pz * dim + px0, from + lz * terrainSide + lx0, bytes);
                    }
                }
            }

            new WaterDistanceJob
            {
                padded = waterPad,
                output = chunkData.WaterDistance,
                size = terrainSide,
                ring = ring,
                waterLevel = waterLevel,
                ravine = ravine,
                originZ = (Position2Int.GetY(chunkKey) * terrainSide - ring) * (float)terrainScale
            }.Run();

            chunkData.WaterLevelStamp = waterLevel;
            chunkData.WaterRingStamp = requestedRing;
        }

        public void RaiseDetail(ChunkData chunkData, long centre, int ring)
        {
            ring = math.clamp(ring, 0, ObjectInfo.MaxVisibleRings);
            if (chunkData.DetailLevel <= ring) return;

            if (!spawnEnabled)
            {
                chunkData.DetailLevel = 0;
                return;
            }

            int begin = ringConfigEnd[math.min((int)chunkData.DetailLevel, ObjectInfo.MaxVisibleRings)];
            int end = ringConfigEnd[ring];
            chunkData.DetailLevel = (byte)ring;
            if (begin >= end) return;

            int2 chunkOrigin = new(Position2Int.GetX(centre), Position2Int.GetY(centre));
            bool wasModified = chunkData.IsModified;

            RunSpawn(chunkData, chunkOrigin, ChunkSeed(chunkOrigin.x, chunkOrigin.y), begin, end);
            chunkData.CommitGeneration(wasModified);
        }

#if UNITY_EDITOR
        internal bool NeedsCaptureSpawn(byte detail) =>
            spawnEnabled && SpawnConfigBaker.CaptureStart(ringConfigEnd, detail) < ringConfigEnd[0];

        internal bool CaptureMissing(ChunkData data, long key, System.Collections.Generic.List<ObjectInstInfo> result,
            System.Collections.Generic.HashSet<int> occupied)
        {
            result.Clear();
            if (!spawnEnabled) return false;
            int first = SpawnConfigBaker.CaptureStart(ringConfigEnd, data.DetailLevel);
            if (first >= ringConfigEnd[0]) return false;
            int2 origin = new(Position2Int.GetX(key), Position2Int.GetY(key));
            SampleSpawn(data, origin, ChunkSeed(origin.x, origin.y), first, ringConfigEnd[0]);

            // Same footprint tests as RaiseDetail, without touching live handles or persistence.
            occupied.Clear();
            Span<int> secondary = stackalloc int[ObjectInstInfo.MaxSecondary];
            for (int i = 0; i < spawnCount.Value; i++)
            {
                if (data.Objects.Length + result.Count >= ChunkData.MaxObjects) return true;
                var item = spawnOutput[i];
                int n = SpawnSecondary(item.SpawnConfig, item.PrimaryIdx, secondary);
                if (n < 0 || data.CanAdd(item.PrimaryIdx, secondary[..n], 1, 0) != PlacementResult.Ok ||
                    occupied.Contains(item.PrimaryIdx)) continue;
                bool overlaps = false;
                for (int j = 0; j < n; j++) overlaps |= occupied.Contains(secondary[j]);
                if (overlaps) continue;
                occupied.Add(item.PrimaryIdx);
                for (int j = 0; j < n; j++) occupied.Add(secondary[j]);
                result.Add(item);
            }

            // Report the canonical world-generation limit, including RestoreGrid's prefix.
            int placed = spawnCount.Value;
            for (int i = 0; i < data.Objects.Length; i++)
            {
                var obj = data.Objects[i];
                if ((uint)obj.PrimaryIdx < MapGenerator.BuildCells && (uint)obj.SpawnConfig < (uint)first) placed++;
            }
            return placed >= spawnOutput.Length;
        }
#endif

        private void SampleSpawn(ChunkData chunkData, int2 chunkOrigin, uint hash, int firstConfig, int endConfig)
        {
            spawnCount.Value = 0;

            new SpawnLayerJob
            {
                configs = spawnConfigs,
                firstConfig = firstConfig,
                endConfig = endConfig,
                heightRaw = chunkData.HeightRaw,
                climate = chunkData.Climate,
                existing = chunkData.Objects.AsArray(),
                chunkOrigin = chunkOrigin,
                seed = hash,
                ravine = ravine,
                altitudeSoil = altitudeSoil,
                output = spawnOutput,
                outputCount = spawnCount,
                gridBuffer = spawnGridBuffer
            }.Run();
        }

        private void RunSpawn(ChunkData chunkData, int2 chunkOrigin, uint hash, int firstConfig, int endConfig)
        {
            if (firstConfig >= endConfig) return;

            SampleSpawn(chunkData, chunkOrigin, hash, firstConfig, endConfig);

            Span<int> secondary = stackalloc int[ObjectInstInfo.MaxSecondary];
            int finalCount = spawnCount.Value;
            for (int i = 0; i < finalCount; i++)
            {
                ObjectInstInfo inst = spawnOutput[i];
                int count = SpawnSecondary(inst.SpawnConfig, inst.PrimaryIdx, secondary);
                if (count < 0) continue;
                chunkData.TryAddObject(inst.PrimaryIdx, in inst, secondary[..count], 1);
            }
        }

        // Structures go before natural spawn, so spawned objects keep clear of them.
        private void RunStructures(ChunkData chunkData, int2 chunkOrigin, uint hash)
        {
            if (structures == null || structures.Count == 0) return;

            structureCount.Value = 0;
            new StructureSpawnJob
            {
                presets = structures.Presets,
                tiles = structures.Tiles,
                allow = structures.Allow,
                weights = structures.Weights,
                seeds = structures.Seeds,
                heightRaw = chunkData.HeightRaw,
                climate = chunkData.Climate,
                biomeMap = chunkData.BiomeMap,
                biomeRocks = biomeRocks,
                chunkOrigin = chunkOrigin,
                seed = hash,
                ravine = ravine,
                levelHeight = settings.levelHeight,
                collapse = structureCollapse,
                output = structureOutput,
                outputCount = structureCount
            }.Run();

            int count = structureCount.Value;
            for (int i = 0; i < count; i++)
            {
                StructurePlacement placement = structureOutput[i];
                StructureStamp.Apply(chunkData, chunkOrigin, in placement, structures.TileInfos[placement.Tile],
                    structures.Tiles[placement.Tile], settings.levelHeight);
                if (!chunkData.Anomaly.Active) RecordAnomaly(chunkData, chunkOrigin, in placement, structures);
            }
        }

        private static void RecordAnomaly(ChunkData chunkData, int2 chunkOrigin, in StructurePlacement placement, StructureTable structures)
        {
            for (int p = 0; p < structures.Presets.Length; p++)
            {
                StructurePreset preset = structures.Presets[p];
                if (placement.Tile < preset.TileStart || placement.Tile >= preset.TileStart + preset.TileCount) continue;
                if (preset.AnomalyKind == AnomalyKind.None) return;
                int tx = placement.TerrainIdx & MapGenerator.TerrainRowMask;
                int tz = placement.TerrainIdx >> MapGenerator.TerrainRowShift;
                float2 pos = new(
                    (chunkOrigin.x * MapGenerator.TerrainSide + tx + 0.5f) * MapGenerator.TerrainScale,
                    (chunkOrigin.y * MapGenerator.TerrainSide + tz + 0.5f) * MapGenerator.TerrainScale);
                chunkData.Anomaly = new ChunkAnomaly
                {
                    Kind = preset.AnomalyKind,
                    WorldPos = pos,
                    Radius = preset.AnomalyRadius,
                    Strength = preset.AnomalyStrength,
                    Secondary = preset.AnomalySecondary
                };
                return;
            }
        }

        private int SpawnSecondary(int config, int primaryIdx, Span<int> secondary)
        {
            if ((uint)config >= (uint)spawnFootprints.Length) return 0;

            Vector2Int[] deltas = spawnFootprints[config];
            if (deltas == null) return -1;

            int x = MapGenerator.BuildCellX(primaryIdx);
            int z = MapGenerator.BuildCellZ(primaryIdx);
            for (int k = 0; k < deltas.Length; k++)
            {
                int cx = x + deltas[k].x;
                int cz = z + deltas[k].y;
                if ((uint)cx >= (uint)MapGenerator.BuildSide || (uint)cz >= (uint)MapGenerator.BuildSide) return -1;
                secondary[k] = MapGenerator.CellToLocalIdxBuild(cx, cz);
            }
            return deltas.Length;
        }

        private static Vector2Int[][] BakeSpawnFootprints(ObjectInfo[] infos)
        {
            var table = new Vector2Int[infos.Length][];
            Span<Vector2Int> cells = stackalloc Vector2Int[ObjectInstInfo.MaxSecondary];
            for (int i = 0; i < infos.Length; i++)
            {
                int count = Footprint.Resolve(infos[i], Vector2Int.zero, cells);
                if (count > cells.Length)
                {
                    RavineLog.Warning($"[ChunkGenerator] {infos[i].name} needs {count} secondary cells, the limit is {ObjectInstInfo.MaxSecondary}; it is not spawned");
                    continue;
                }

                var deltas = new Vector2Int[count];
                for (int k = 0; k < count; k++) deltas[k] = cells[k] / MapGenerator.BuildScale;
                table[i] = deltas;
            }
            return table;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float2 CellWorld(float2 origin, int cellIdx) =>
            origin + new float2(cellIdx & MapGenerator.TerrainRowMask, cellIdx >> MapGenerator.TerrainRowShift) * terrainScale;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float SurfaceAt(in RavineProfile ravine, float2 origin, int cellIdx)
        {
            float2 cell = CellWorld(origin, cellIdx);
            return ravine.Surface(cell.x, cell.y);
        }

        public void Dispose()
        {
            if (noiseMap.IsCreated)         noiseMap.Dispose();
            if (deltaMap.IsCreated)         deltaMap.Dispose();

            if (riverMap.IsCreated)         riverMap.Dispose();
            if (riverShapeMap.IsCreated)    riverShapeMap.Dispose();
            if (erosionScaleMap.IsCreated)  erosionScaleMap.Dispose();
            if (landforms.IsCreated)        landforms.Dispose();
            if (temperatureMap.IsCreated)   temperatureMap.Dispose();
            if (moistureMap.IsCreated)      moistureMap.Dispose();
            if (heightResult.IsCreated)     heightResult.Dispose();
            if (biomeResult.IsCreated)      biomeResult.Dispose();
            if (biomeCentersT.IsCreated)    biomeCentersT.Dispose();
            if (biomeCentersM.IsCreated)    biomeCentersM.Dispose();
            if (regionThresholds.IsCreated) regionThresholds.Dispose();


            if (biomeHeightMap.IsCreated)   biomeHeightMap.Dispose();
            if (climateMap.IsCreated)       climateMap.Dispose();
            if (riverBlendMap.IsCreated)    riverBlendMap.Dispose();
            if (biomeHeightScale.IsCreated) biomeHeightScale.Dispose();
            if (biomeHeightOffset.IsCreated)biomeHeightOffset.Dispose();
            if (biomeRelief.IsCreated)      biomeRelief.Dispose();
            if (biomeRocks.IsCreated)       biomeRocks.Dispose();
            if (biomeHasRiver.IsCreated)    biomeHasRiver.Dispose();
            if (noRiver.IsCreated)          noRiver.Dispose();
            if (riverCenter.IsCreated)      riverCenter.Dispose();
            if (riverRadiusRcp.IsCreated)   riverRadiusRcp.Dispose();
            if (riverBedHeight.IsCreated)   riverBedHeight.Dispose();

            if (moveCost.IsCreated)         moveCost.Dispose();

            if (spawnConfigs.IsCreated)     spawnConfigs.Dispose();
            if (spawnOutput.IsCreated)      spawnOutput.Dispose();
            if (spawnCount.IsCreated)       spawnCount.Dispose();
            if (spawnGridBuffer.IsCreated)  spawnGridBuffer.Dispose();
            if (waterPad.IsCreated)         waterPad.Dispose();

            structures?.Dispose();
            structureCollapse.Dispose();
            if (structureOutput.IsCreated)  structureOutput.Dispose();
            if (structureCount.IsCreated)   structureCount.Dispose();

        }
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast, DisableSafetyChecks = true)]
    public struct WaterDistanceJob : IJob
    {
        [ReadOnly] public NativeArray<float> padded;
        [WriteOnly] public NativeArray<byte> output;
        public int size;
        public int ring;
        public float waterLevel;
        public RavineProfile ravine;
        public float originZ;

        public void Execute()
        {
            int dim = size + 2 * ring;
            int cells = dim * dim;
            int far = ring + 1;
            var d = new NativeArray<byte>(cells, Allocator.Temp, NativeArrayOptions.UninitializedMemory);

            for (int z = 0; z < dim; z++)
            {
                float rowZ = originZ + z * (float)MapGenerator.TerrainScale;
                int row = z * dim;
                for (int x = 0; x < dim; x++)
                    d[row + x] = MapGenerator.AboveWater(in ravine, padded[row + x], rowZ, waterLevel) < 0f ? (byte)0 : (byte)far;
            }

            for (int z = 0; z < dim; z++)
            {
                int row = z * dim;
                for (int x = 0; x < dim; x++)
                {
                    int i = row + x;
                    int v = d[i];
                    if (v == 0) continue;

                    if (x > 0) v = math.min(v, d[i - 1] + 1);
                    if (z > 0)
                    {
                        v = math.min(v, d[i - dim] + 1);
                        if (x > 0) v = math.min(v, d[i - dim - 1] + 1);
                        if (x < dim - 1) v = math.min(v, d[i - dim + 1] + 1);
                    }
                    d[i] = (byte)v;
                }
            }

            for (int z = dim - 1; z >= 0; z--)
            {
                int row = z * dim;
                for (int x = dim - 1; x >= 0; x--)
                {
                    int i = row + x;
                    int v = d[i];
                    if (v == 0) continue;

                    if (x < dim - 1) v = math.min(v, d[i + 1] + 1);
                    if (z < dim - 1)
                    {
                        v = math.min(v, d[i + dim] + 1);
                        if (x < dim - 1) v = math.min(v, d[i + dim + 1] + 1);
                        if (x > 0) v = math.min(v, d[i + dim - 1] + 1);
                    }
                    d[i] = (byte)v;
                }
            }

            for (int z = 0; z < size; z++)
            {
                int src = (z + ring) * dim + ring;
                int dst = z * size;
                for (int x = 0; x < size; x++)
                    output[dst + x] = d[src + x];
            }

            d.Dispose();
        }
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast, DisableSafetyChecks = true)]
    public struct ReliefFromHeightJob : IJobFor
    {
        [ReadOnly] public NativeArray<float> source;
        [WriteOnly] public NativeArray<float> target;
        public float factor;
        public RavineProfile ravine;
        public float2 origin;

        public void Execute(int i) => target[i] = (source[i] - ChunkGenerator.SurfaceAt(in ravine, origin, i)) * factor;
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast, DisableSafetyChecks = true)]
    public struct HeightFromReliefJob : IJobFor
    {
        [ReadOnly] public NativeArray<float> source;
        [WriteOnly] public NativeArray<float> target;
        public float factor;
        public RavineProfile ravine;
        public float2 origin;

        public void Execute(int i) => target[i] = source[i] * factor + ChunkGenerator.SurfaceAt(in ravine, origin, i);
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast, DisableSafetyChecks = true)]
    public struct FillChunkArraysJob : IJobFor
    {
        [ReadOnly] public NativeArray<float> height;
        [ReadOnly] public NativeArray<ushort> biome;
        [ReadOnly] public NativeArray<byte> moveCostIn;
        [ReadOnly] public NativeArray<float2> climateIn;
        [ReadOnly] public NativeArray<float> riverIn;
        public float heightScale;
        public RavineProfile ravine;
        public float2 origin;

        [WriteOnly] public NativeArray<float> heightRaw;
        [WriteOnly] public NativeArray<ushort> biomeMap;
        [WriteOnly] public NativeArray<byte> moveCostOut;
        [WriteOnly] public NativeArray<half2> climateOut;
        [WriteOnly] public NativeArray<float> riverOut;

        public void Execute(int i)
        {
            heightRaw[i] = height[i] * heightScale + ChunkGenerator.SurfaceAt(in ravine, origin, i);
            biomeMap[i] = biome[i];
            moveCostOut[i] = moveCostIn[i];
            climateOut[i] = new half2(climateIn[i]);
            riverOut[i] = riverIn[i];
        }
    }
}
