using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.EntitySystem.Critters;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

public class FoodWebTests
{
    private const int CellX = 10, CellZ = 10;

    private SimulationRules _rules;
    private CritterParams _p;
    private string _worldId;
    private ObjectInfoRegistry _catalog;
    private ObjectInfo _meat, _living, _dead, _rock;
    private GameObject _go;
    private MapGenerator _map;
    private LongDictionary<ChunkData> _loaded;
    private ChunkData _data;
    private ChunkFoodIndex _index;
    private EnergyLedger _ledger;
    private CritterSystem _system;
    private static readonly long Key = Position2Int.Pack(0, 0);

    [SetUp]
    public void SetUp()
    {
        _worldId = "food_web_test_" + Guid.NewGuid().ToString("N");
        ChunkStore.ForWorld(_worldId, 7);
        _rules = TestRules.Bind();
        _p = _rules.BuildCritterParams();
        _p.Enabled = true;
        _p.FoundersPerChunk = 0;
        _p.ReseedRate = 0f;

        _catalog = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        _meat = Make(1);
        Set(_meat, "isFood", true);
        Set(_meat, "foodKind", FoodKind.Meat);
        _living = Make(2);
        _living.EditorAssignWood(WoodKind.Living);
        _dead = Make(3);
        _dead.EditorAssignWood(WoodKind.Dead);
        _rock = Make(4);
        Set(_rock, "stoneSize", 2f);
        _catalog.Rebuild();

        _go = new GameObject("food web test");
        _map = _go.AddComponent<MapGenerator>();
        _loaded = (LongDictionary<ChunkData>)typeof(MapGenerator).GetField("mapData", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_map);
        _data = MakeChunk();
        _loaded[Key] = _data;
        _index = new ChunkFoodIndex(_map, _catalog);
        _index.RestoreLoadedChunk(Key);
        _ledger = new EnergyLedger();
        _system = new CritterSystem(new ChunkFoodCritterEnvironment(_index), _ledger, _rules.CritterSpecies, _p.Capacity, 4);
    }

    [TearDown]
    public void TearDown()
    {
        _system.Dispose();
        _loaded.TryRemove(Key, out _);
        _data.Dispose();
        UnityEngine.Object.DestroyImmediate(_go);
        foreach (var info in new[] { _meat, _living, _dead, _rock }) UnityEngine.Object.DestroyImmediate(info);
        UnityEngine.Object.DestroyImmediate(_catalog);
        ChunkData.SetFoodTable(null);
        ChunkData.SetGnawTable(null);
        TestRules.Release(_rules);
        string directory = WorldRegistry.GetWorldDirectory(_worldId);
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }

    private ObjectInfo Make(ushort id)
    {
        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        info.EditorAssignId(id);
        _catalog.objectInfos.Add(info);
        return info;
    }

    private static void Set(ObjectInfo info, string field, object value)
        => typeof(ObjectInfo).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(info, value);

    private ChunkData MakeChunk()
    {
        var data = new ChunkData();
        float height = SimulationRules.Frame.WaterLevel + 1f;
        for (int i = 0; i < data.HeightRaw.Length; i++)
            data.HeightRaw[i] = _map.Ravine.Elevation((i / MapGenerator.TerrainSide) * MapGenerator.TerrainScale) + height;
        return data;
    }

    private int Place(ObjectInfo info, int x = CellX, int z = CellZ)
    {
        int idx = z * MapGenerator.TerrainSide + x;
        int primary = MapGenerator.BuildAnchorOf(idx);
        var instance = new ObjectInstInfo(Vector3.zero, info.Id, 1);
        Assert.IsTrue(_data.TryAddObject(primary, in instance));
        return primary;
    }

    private bool Stands(int x = CellX, int z = CellZ) => _data.TryGetTerrainCellObject(z * MapGenerator.TerrainSide + x, out _);

    private static float2 At(int x, int z) => CritterStore.CenterOf(new int2(x, z));

    private int Species(string name)
    {
        var species = _rules.CritterSpecies;
        for (int i = 0; i < species.Length; i++)
            if (species[i].name == name) return i;
        Assert.Fail("no species " + name);
        return -1;
    }

    // A critter that stands still and eats.
    private int AddEater(string species, float energy)
    {
        int c = CritterLifecycleTests.AddCritter(_system, Species(species), At(CellX, CellZ), energy);
        var genome = _system.Store.Genome;
        int g0 = CritterStore.GenomeOffset(c);
        for (int k = 0; k < CritterGenome.ControllerCount; k++) genome[g0 + k] = 0f;
        genome[g0 + CritterGenome.BiasIndex(CritterOutput.Eat)] = 10f;
        genome[g0 + CritterGenome.IdxMaxAge] = 1e6f;
        return c;
    }

    private void Step()
    {
        _system.Step(0.25f, in _p);
        _system.CompletePending();
    }

    private void Sample()
    {
        _index.SumEnergy(out float food, out float corpses, out float soil);
        _ledger.Sample(0f, 0f, food, corpses, soil, 0f, 0f, _system.EnergyStock);
    }

    [Test]
    public void AWoodBitePaysEnergyAndWearsTheTree()
    {
        int primary = Place(_living);
        AddEater("Beetle", 2f);
        Step();

        Assert.AreEqual(1, _system.WoodBites);
        Assert.AreEqual(_p.WoodBitePortion, _data.WearOf(primary), 1e-6f);
        Assert.Greater(_system.Store.Energy[0], 2f);
        Assert.AreEqual(_p.WoodBiteEnergy, _ledger.Flows.WoodIntake, 1e-6f);
    }

    private int BitesToRemove(ObjectInfo info, int x)
    {
        Place(info, x);
        _index.RestoreLoadedChunk(Key);
        int bites = 0;
        bool removed = false;
        while (!removed && bites < 1000)
        {
            Assert.IsTrue(_index.TryGnaw(At(x, CellZ), false, out removed));
            bites++;
        }
        Assert.IsFalse(Stands(x), "a worn-out tree is removed");
        return bites;
    }

    [Test]
    public void EnoughBitesRemoveATreeAndDeadWoodGoesFaster()
    {
        int living = BitesToRemove(_living, 10);
        int dead = BitesToRemove(_dead, 30);
        Assert.AreEqual((int)math.ceil(1f / _p.WoodBitePortion - 1e-3f), living);
        Assert.Less(dead, living);
    }

    [Test]
    public void WearLeavesWithTheObject()
    {
        int primary = Place(_living);
        Assert.IsTrue(_index.TryGnaw(At(CellX, CellZ), false, out _));
        Assert.Greater(_data.WearOf(primary), 0f);
        Assert.IsTrue(_data.RemoveObject(primary));
        Assert.AreEqual(0f, _data.WearOf(primary));
    }

    [Test]
    public void ACritterWithoutTheGeneNeverBitesWood()
    {
        int primary = Place(_living);
        AddEater("Grazer", 2f);
        for (int i = 0; i < 20; i++) Step();
        Assert.AreEqual(0, _system.WoodBites);
        Assert.AreEqual(0f, _data.WearOf(primary));
    }

    [Test]
    public void TheLedgerHoldsWhileBeetlesEatATree()
    {
        Place(_living);
        for (int i = 0; i < 4; i++) AddEater("Beetle", 2f);
        Step();
        Sample();

        for (int tick = 0; tick < 200; tick++)
        {
            Step();
            Sample();
            float tolerance = 0.05f + 1e-5f * _ledger.Stock;
            Assert.LessOrEqual(math.abs(_ledger.Residual), tolerance, $"energy residual at tick {tick}");
        }
        Assert.Greater(_system.WoodBites, 0);
    }

    private float Fertility()
    {
        Assert.IsTrue(_index.TryGetSoil(Key, out float fertility, out _, out _));
        return fertility;
    }

    private void ComputeFertility()
    {
        for (int k = 1; k <= 2; k++) _index.TickEcology(0.5f, k * 0.5, false, out _, out _, out _, out _, out _);
    }

    [Test]
    public void AStoneBiteCostsEnergyAndRaisesFertilityUpToTheCeiling()
    {
        Place(_rock);
        ComputeFertility();
        float before = Fertility();
        AddEater("Stoneworm", 5f);
        Step();

        Assert.AreEqual(1, _system.StoneBites);
        Assert.Less(_system.Store.Energy[0], 5f - _p.StoneBiteCost + 1e-4f);
        Assert.AreEqual(math.max(before, math.min(before + _p.StoneFertility * 2f, _p.StoneFertilityCeiling)), Fertility(), 1e-6f);
        Assert.AreEqual(0f, _ledger.Flows.WoodIntake, "stone gives no energy");

        typeof(SimulationRules).GetField("critterStoneFertility", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_rules, 10f);
        SimulationRules.Bind(_rules);
        for (int i = 0; i < 5; i++) Assert.IsTrue(_index.TryGnaw(At(CellX, CellZ), true, out _));
        Assert.AreEqual(math.max(before, SimulationRules.Frame.Critters.StoneFertilityCeiling), Fertility(), 1e-6f);
    }

    [Test]
    public void TheFertilityOfGroundStoneSurvivesUnload()
    {
        Place(_rock);
        ComputeFertility();
        for (int i = 0; i < 20; i++) Assert.IsTrue(_index.TryGnaw(At(CellX, CellZ), true, out _));
        float raised = Fertility();

        _index.CaptureChunk(Key, _data);
        ChunkEcology ecology = _data.Ecology;
        _loaded.TryRemove(Key, out _);
        _index.PruneUnloaded();
        _data.Dispose();

        _data = MakeChunk();
        _data.Ecology = ecology;
        _data.EcologyPending = true;
        _loaded[Key] = _data;
        _index.RestoreLoadedChunk(Key);
        Assert.AreEqual(raised, Fertility(), 1e-6f);
    }

    [Test]
    public void AControllerOfTheOldLayoutKeepsItsWeights()
    {
        var old = new float[6 * 16 + 6];
        for (int i = 0; i < old.Length; i++) old[i] = i + 1;
        float[] upgraded = CritterGenome.Upgrade(old);

        Assert.AreEqual(CritterGenome.ControllerCount, upgraded.Length);
        for (int o = 0; o < 6; o++)
        {
            for (int s = 0; s < 16; s++) Assert.AreEqual(old[o * 16 + s], upgraded[CritterGenome.WeightIndex(o, s)]);
            Assert.AreEqual(old[96 + o], upgraded[CritterGenome.BiasIndex(o)]);
        }
        Assert.AreSame(upgraded, CritterGenome.Upgrade(upgraded));
    }

    [TestCase(3)]
    [TestCase(4)]
    public void MissingSpeciesAreAppendedOnce(int present)
    {
        var defaults = _rules.CritterSpecies;
        var have = defaults[..present];
        Assert.IsTrue(SimulationRules.TryAppendSpecies(have, defaults, out var merged, out _));
        Assert.AreEqual(defaults.Length, merged.Length);
        for (int i = 0; i < merged.Length; i++) Assert.AreEqual(defaults[i].name, merged[i].name);

        Assert.IsTrue(SimulationRules.TryAppendSpecies(merged, defaults, out var again, out _));
        Assert.AreSame(merged, again);
    }

    [Test]
    public void AnUnknownSpeciesListIsRefused()
    {
        var defaults = _rules.CritterSpecies;
        var have = defaults[..3];
        have[1].name = "Stranger";
        Assert.IsFalse(SimulationRules.TryAppendSpecies(have, defaults, out var merged, out string error));
        Assert.AreSame(have, merged);
        StringAssert.Contains("Stranger", error);
    }
}
