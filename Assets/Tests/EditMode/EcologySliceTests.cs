using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using Unity.Collections;
using UnityEngine;

[Category("Core")]
public class EcologySliceTests
{
    private const int Side = 20;
    private const int Chunks = Side * Side / 2;
    private const float Frame = 1f / 30f;

    private SimulationRules _rules;
    private SimulationRules _oldRules;
    private string _worldId;
    private ChunkStore _store;
    private ObjectInfoRegistry _catalog;
    private ObjectInfo _meat;
    private ObjectInfo _plant;
    private readonly System.Collections.Generic.List<World> _worlds = new();


    private sealed class World : IDisposable
    {
        public GameObject Go;
        public MapGenerator Map;
        public LongDictionary<ChunkData> Loaded;
        public ChunkData[] Data = new ChunkData[Chunks];
        public long[] Keys = new long[Chunks];
        public ChunkFoodIndex Index;

        public void Dispose()
        {
            for (int c = 0; c < Chunks; c++)
            {
                Loaded.TryRemove(Keys[c], out _);
                Data[c].Dispose();
            }
            UnityEngine.Object.DestroyImmediate(Go);
        }
    }

    [SetUp]
    public void SetUp()
    {
        _worldId = "ecology_slice_test_" + Guid.NewGuid().ToString("N");
        _store = ChunkStore.ForWorld(_worldId, 7);
        _catalog = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        _meat = MakeFood(1, FoodKind.Meat);
        _plant = MakeFood(2, FoodKind.Plant);
        _catalog.objectInfos.Add(_meat);
        _catalog.objectInfos.Add(_plant);
        _catalog.Rebuild();
        _rules = ScriptableObject.CreateInstance<SimulationRules>();
        _oldRules = SimulationRules.IsBound ? SimulationRules.Active : null;
        SimulationRules.Bind(_rules);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var w in _worlds) w.Dispose();
        _worlds.Clear();
        UnityEngine.Object.DestroyImmediate(_catalog);
        UnityEngine.Object.DestroyImmediate(_meat);
        UnityEngine.Object.DestroyImmediate(_plant);
        SimulationRules.Bind(_oldRules);
        UnityEngine.Object.DestroyImmediate(_rules);
        ChunkData.SetFoodTable(null);
        string directory = WorldRegistry.GetWorldDirectory(_worldId);
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }

    private static ObjectInfo MakeFood(ushort id, FoodKind kind)
    {
        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        info.EditorAssignId(id);
        info.ConfigureFoodForTests(kind);
        return info;
    }

    private World MakeWorld()
    {
        var w = new World { Go = new GameObject("ecology slice test") };
        w.Map = w.Go.AddComponent<MapGenerator>();
        w.Loaded = w.Map.TestChunks;
        float water = SimulationRules.Frame.WaterLevel;
        for (int c = 0; c < Chunks; c++)
        {
            int cx = c % Side, cz = c / Side;
            var data = new ChunkData();
            for (int i = 0; i < data.HeightRaw.Length; i++)
            {
                float z = ((cz << 6) + i / MapGenerator.TerrainSide) * MapGenerator.TerrainScale;
                data.HeightRaw[i] = w.Map.Ravine.Elevation(z) + water + 1f;
            }
            w.Data[c] = data;
            w.Keys[c] = Position2Int.Pack(cx, cz);
            w.Loaded[w.Keys[c]] = data;
        }
        w.Index = new ChunkFoodIndex(w.Map, _catalog);

        using var mask = new NativeArray<byte>(ChunkData.TerrainCells, Allocator.Temp);
        using var heights = new NativeArray<float>(ChunkData.TerrainCells, Allocator.Temp);
        for (int c = 0; c < Chunks; c++) Assert.IsTrue(w.Index.FillLandMask(w.Keys[c], mask, heights));
        _worlds.Add(w);
        return w;
    }

    [Test]
    public void MushroomsKeepGrowingInADryChunkAndGrowFasterAfterRain()
    {
        ref readonly var r = ref SimulationRules.Frame;
        float dry = ChunkFoodIndex.RainGrowth(0f, in r), wet = ChunkFoodIndex.RainGrowth(1f, in r);
        Assert.Greater(dry, 0f);
        Assert.Greater(wet, dry);
        Assert.AreEqual(1f, ChunkFoodIndex.Moisten(0.2f, 1f, 0.5f), 1e-6f, "rain fills the soil at once");
        Assert.AreEqual(0.4f, ChunkFoodIndex.Moisten(0.8f, 0f, 0.5f), 1e-6f, "and the soil dries slowly");
    }

    [Test]
    public void EveryChunkIsVisitedOncePerEcologyInterval()
    {
        var w = MakeWorld();
        var last = new double[Chunks];
        var visits = new int[Chunks];
        for (int c = 0; c < Chunks; c++) last[c] = w.Index.EcologyTimeOf(w.Keys[c]);

        int frames = (int)(20f / Frame);
        for (int f = 1; f <= frames; f++)
        {
            double now = f * (double)Frame;
            w.Index.TickEcologySlice(Frame, now, false, out _, out _, out _, out _);
            for (int c = 0; c < Chunks; c++)
            {
                double t = w.Index.EcologyTimeOf(w.Keys[c]);
                if (t != last[c]) visits[c]++;
                last[c] = t;
            }
        }

        int expected = (int)(20f / SimulationRules.Frame.EcologyTickInterval);
        for (int c = 0; c < Chunks; c++)
            Assert.That(visits[c], Is.InRange(expected - 1, expected + 1), $"chunk {c}");
    }

    private static int Visited(World w, double now)
    {
        int visited = 0;
        for (int c = 0; c < Chunks; c++)
            if (w.Index.EcologyTimeOf(w.Keys[c]) == now) visited++;
        return visited;
    }

    [Test]
    public void ALongFrameTakesNoMoreChunksThanTheFullCycleNeeds()
    {
        SetRule("ecologyMaxChunksPerFrame", 8);
        var w = MakeWorld();

        w.Index.TickEcologySlice(Frame, Frame, false, out _, out _, out _, out _);
        Assert.AreEqual(8, Visited(w, Frame), "the limit");

        // Eight frames of a quarter second fill ecologyMaxStep: every chunk has to fit into them.
        const float Long = 0.25f;
        int frames = (int)(SimulationRules.Frame.EcologyMaxStep / Long);
        var seen = new bool[Chunks];
        for (int f = 1; f <= frames; f++)
        {
            double now = 1.0 + f * (double)Long;
            w.Index.TickEcologySlice(Long, now, false, out _, out _, out _, out _);
            Assert.AreEqual((Chunks + frames - 1) / frames, Visited(w, now), $"frame {f}");
            for (int c = 0; c < Chunks; c++) seen[c] |= w.Index.EcologyTimeOf(w.Keys[c]) == now;
        }
        CollectionAssert.DoesNotContain(seen, false);
    }

    [Test]
    public void SlicedMaturationMatchesTheUnslicedTickWithinOnePercent()
    {
        var sliced = MakeWorld();
        var full = MakeWorld();
        foreach (var w in new[] { sliced, full })
            for (int c = 0; c < Chunks; c++)
                Assert.IsTrue(w.Index.TryAddFruit(w.Keys[c], 100, 2, int.MaxValue, out _), $"plant in chunk {c}");

        int frames = (int)(20.5f / Frame);
        float maturedSliced = 0f;
        for (int f = 1; f <= frames; f++)
        {
            sliced.Index.TickEcologySlice(Frame, f * (double)Frame, false, out float m, out _, out _, out _);
            maturedSliced += m;
        }

        float maturedFull = 0f;
        for (int k = 1; k <= 40; k++)
        {
            full.Index.TickEcology(0.5f, k * 0.5, false, out float m, out _, out _, out _, out _);
            maturedFull += m;
        }

        Assert.Greater(maturedFull, 0f, "the plants mature");
        Assert.AreEqual(maturedFull, maturedSliced, 0.01f * maturedFull);
    }

    private void SetRule(string field, object value)
    {
        typeof(SimulationRules).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_rules, value);
        SimulationRules.Bind(_rules);
    }

    [Test]
    public void FoodBlocksCountThePlantsOfEveryEightByEightBlock()
    {
        var w = MakeWorld();
        int size = MapGenerator.TerrainSide;
        var expected = new int[ChunkFoodIndex.FoodBlocksPerChunk];
        // A full first block, then cells on the block borders and in the far corner of the chunk.
        var cells = new List<(int x, int z)> { (8, 0), (15, 7), (16, 8), (size - 1, size - 1) };
        for (int z = 0; z < 8; z++)
            for (int x = 0; x < 8; x++) cells.Add((x, z));
        foreach (var (x, z) in cells)
        {
            Assert.IsTrue(w.Index.TryAddFruit(w.Keys[0], z * size + x, 2, int.MaxValue, out _), $"plant at {x},{z}");
            expected[(z >> 3) * 8 + (x >> 3)]++;
        }

        using var blocks = new NativeArray<byte>(ChunkFoodIndex.FoodBlocksPerChunk, Allocator.Temp);
        w.Index.FillFoodBlocks(w.Keys[0], blocks);
        for (int b = 0; b < expected.Length; b++) Assert.AreEqual(expected[b], blocks[b], $"block {b}");

        w.Index.FillFoodBlocks(Position2Int.Pack(Side * 4, Side * 4), blocks);
        for (int b = 0; b < expected.Length; b++) Assert.AreEqual(0, blocks[b], $"block {b} of a chunk that is not there");
    }

    [Test]
    public void PlantsGrowBackOnBareChunksUpToTheirCapacity()
    {
        var w = MakeWorld();
        for (int k = 1; k <= 2; k++) w.Index.TickEcology(0.5f, k * 0.5, false, out _, out _, out _, out _, out _);
        Assert.AreEqual(0, w.Index.FoodCount);

        Assert.AreEqual(0f, w.Index.GrowPlants(0f));
        float grown = 0f;
        for (int k = 0; k < 20; k++) grown += w.Index.GrowPlants(1000f);
        Assert.Greater(w.Index.FoodCount, 0);
        w.Index.SumEnergy(out float stock, out _, out _);
        Assert.AreEqual(stock, grown, 1e-3f * grown, "the returned energy is the energy of the new plants");

        for (int k = 0; k < 200; k++) w.Index.GrowPlants(1000f);
        int full = w.Index.FoodCount;
        ref readonly var r = ref SimulationRules.Frame;
        Assert.LessOrEqual(full, Chunks * (r.FoodChunkCapacity * r.BiomeFertility(w.Data[0].BiomeMap[0]) + 1f));
        SetRule("foodChunkCapacity", 0f);
        Assert.AreEqual(0f, w.Index.GrowPlants(1000f), "a full chunk grows nothing");
        Assert.AreEqual(full, w.Index.FoodCount);
        Assert.IsFalse(w.Index.HasPlantRoom(w.Keys[0]), "and refuses fruit");
    }

    private ObjectInfo AddSecondPlant()
    {
        var second = MakeFood(3, FoodKind.Plant);
        _catalog.objectInfos.Add(second);
        _catalog.Rebuild();
        return second;
    }

    private static void ComputeFertility(World w)
    {
        for (int k = 1; k <= 2; k++) w.Index.TickEcology(0.5f, k * 0.5, false, out _, out _, out _, out _, out _);
    }

    [Test]
    public void SproutsTakeASpeciesByItsStandAndImmigration()
    {
        var second = AddSecondPlant();
        try
        {
            var w = MakeWorld();
            ComputeFertility(w);

            var seeded = w.Data[0];
            for (int i = 0; i < 30; i++)
            {
                int idx = i * 65;
                var info = new ObjectInstInfo(Vector3.zero, _plant.Id, 1);
                Assert.IsTrue(seeded.TryAddObject(MapGenerator.BuildAnchorOf(idx), in info));
            }
            w.Index.RestoreLoadedChunk(w.Keys[0]);
            w.Index.SumEnergy(out float before, out _, out _);

            float grown = 0f;
            for (int k = 0; k < 100; k++) grown += w.Index.GrowPlants(100f);
            w.Index.SumEnergy(out float after, out _, out _);
            Assert.AreEqual(after - before, grown, 1e-3f * grown, "the returned energy is the change of the food stock");

            var counts = new int[ChunkFoodIndex.MaxPlantSpecies];
            w.Index.CountPlants(counts);
            Assert.AreEqual(2, w.Index.PlantSpeciesCount);
            Assert.Greater(counts[0], 0, "both species grow on bare chunks");
            Assert.Greater(counts[1], 0, "both species grow on bare chunks");
            Assert.Greater(w.Index.PlantsIn(w.Keys[0], 0), 3 * w.Index.PlantsIn(w.Keys[0], 1), "a stand grows its own species");
        }
        finally { UnityEngine.Object.DestroyImmediate(second); }
    }

    private int GrowInSeason(float season)
    {
        var w = MakeWorld();
        ComputeFertility(w);
        for (int k = 0; k < 8; k++) w.Index.GrowPlants(100f, season);
        return w.Index.FoodCount;
    }

    [Test]
    public void SummerGrowsMoreThanWinterAndEqualRulesRemoveTheSeason()
    {
        Assert.Greater(GrowInSeason(1f), GrowInSeason(-1f));

        SetRule("foodGrowthWinter", 1f);
        SetRule("foodGrowthSummer", 1f);
        int summer = GrowInSeason(1f);
        Assert.AreEqual(summer, GrowInSeason(-1f), 0.01f * summer);
    }

    [Test]
    public void AChunkThatJoinsMidCycleStartsItsClockAtTheJoin()
    {
        var w = MakeWorld();
        for (int f = 1; f <= 60; f++) w.Index.TickEcologySlice(Frame, f * (double)Frame, false, out _, out _, out _, out _);

        long joined = Position2Int.Pack(Side + 3, 0);
        var data = new ChunkData();
        for (int i = 0; i < data.HeightRaw.Length; i++)
            data.HeightRaw[i] = w.Map.Ravine.Elevation((i / MapGenerator.TerrainSide) * MapGenerator.TerrainScale) + SimulationRules.Frame.WaterLevel + 1f;
        w.Loaded[joined] = data;
        try
        {
            using var mask = new NativeArray<byte>(ChunkData.TerrainCells, Allocator.Temp);
            using var heights = new NativeArray<float>(ChunkData.TerrainCells, Allocator.Temp);
            Assert.IsTrue(w.Index.FillLandMask(joined, mask, heights));
            Assert.AreEqual(-1.0, w.Index.EcologyTimeOf(joined));

            double joinedAt = -1.0;
            for (int f = 61; f <= 61 + 40 && joinedAt <= 0.0; f++)
            {
                w.Index.TickEcologySlice(Frame, f * (double)Frame, false, out _, out _, out _, out _);
                joinedAt = w.Index.EcologyTimeOf(joined);
                if (joinedAt > 0.0) Assert.AreEqual(f * (double)Frame, joinedAt, 1e-9, "the first visit sets the clock to now");
            }
            Assert.Greater(joinedAt, 0.0, "the new chunk is reached within a cycle");
        }
        finally
        {
            w.Loaded.TryRemove(joined, out _);
            data.Dispose();
        }
    }

    [Test]
    [Category("Performance")]
    public void LoadedChunksReserveScratchBeforeTheFirstSliceAndReuseIt()
    {
        var world = MakeWorld();
        long[] Buffer(string name) => (long[])typeof(ChunkFoodIndex)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(world.Index);
        var keys = Buffer("_ecologyKeys");
        var prune = Buffer("_pruneKeys");
        Assert.GreaterOrEqual(keys.Length, Chunks);
        Assert.GreaterOrEqual(prune.Length, Chunks);
        double now = 0;
        AllocationAssert.Zero(() =>
        {
            now += Frame;
            world.Index.TickEcologyFrame(Frame, 0f, now, false, out _, out _, out _, out _, out _);
            world.Index.PruneUnloaded();
        }, 64, "steady ecology");
        Assert.AreSame(keys, Buffer("_ecologyKeys"));
        Assert.AreSame(prune, Buffer("_pruneKeys"));
    }
}
