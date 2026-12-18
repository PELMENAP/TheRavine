using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.EntitySystem.Biosphere;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

public class BiosphereBatchTests
{
    private const int Side = 8;
    private const int Chunks = Side * Side;

    private SimulationRules _rules;
    private SimulationRules _oldRules;
    private GameObject _go;
    private MapGenerator _map;
    private ObjectInfoRegistry _catalog;
    private ObjectInfo _meat;
    private LongDictionary<ChunkData> _loaded;
    private readonly ChunkData[] _data = new ChunkData[Chunks];
    private ChunkFoodIndex _index;
    private string _worldId;
    private ChunkStore _store;

    private static readonly FieldInfo Active = typeof(SimulationRules).GetField("_active", BindingFlags.Static | BindingFlags.NonPublic);

    private static void SetField(object target, string name, object value)
        => target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);

    [SetUp]
    public void SetUp()
    {
        _worldId = "biosphere_batch_test_" + Guid.NewGuid().ToString("N");
        _store = ChunkStore.ForWorld(_worldId, 7);
        _go = new GameObject("biosphere batch test");
        _map = _go.AddComponent<MapGenerator>();
        _catalog = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        _meat = ScriptableObject.CreateInstance<ObjectInfo>();
        _meat.EditorAssignId(1);
        typeof(ObjectInfo).GetField("isFood", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_meat, true);
        typeof(ObjectInfo).GetField("foodKind", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_meat, FoodKind.Meat);
        _catalog.objectInfos.Add(_meat);
        _catalog.Rebuild();

        _rules = ScriptableObject.CreateInstance<SimulationRules>();
        _oldRules = (SimulationRules)Active.GetValue(null);
        var substances = _rules.BiosphereSubstances;
        for (int i = 0; i < substances.Length; i++)
        {
            substances[i].exchange = 0f;
            substances[i].reference = 0f;
        }
        SetField(_rules, "biosphereSubstances", substances);
        SetField(_rules, "biosphereMaxCellsPerChunk", 64);
        SimulationRules.Bind(_rules);

        _loaded = (LongDictionary<ChunkData>)typeof(MapGenerator).GetField("mapData", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_map);
        float water = SimulationRules.Frame.WaterLevel;
        for (int c = 0; c < Chunks; c++)
        {
            int cx = c % Side, cz = c / Side;
            var data = new ChunkData();
            for (int i = 0; i < data.HeightRaw.Length; i++)
            {
                float z = ((cz << 6) + i / MapGenerator.TerrainSide) * MapGenerator.TerrainScale;
                data.HeightRaw[i] = _map.Ravine.Elevation(z) + water + 1f;
            }
            _data[c] = data;
            _loaded[Position2Int.Pack(cx, cz)] = data;
        }
        _index = new ChunkFoodIndex(_map, _catalog);
    }

    [TearDown]
    public void TearDown()
    {
        for (int c = 0; c < Chunks; c++)
        {
            _loaded.TryRemove(Position2Int.Pack(c % Side, c / Side), out _);
            _data[c].Dispose();
        }
        UnityEngine.Object.DestroyImmediate(_go);
        UnityEngine.Object.DestroyImmediate(_catalog);
        UnityEngine.Object.DestroyImmediate(_meat);
        SimulationRules.Bind(_oldRules);
        UnityEngine.Object.DestroyImmediate(_rules);
        ChunkData.SetFoodTable(null);
        string directory = WorldRegistry.GetWorldDirectory(_worldId);
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }

    private static void Pour(BiosphereSystem system)
    {
        int channels = system.Table.Channels;
        for (int i = 0; i < system.ChunkCount; i++)
        {
            var field = system.Chunks[i].Field;
            var cur = field.Current;
            for (int c = 0; c < field.CellCount; c++)
                for (int s = 0; s < system.Table.Substances; s++)
                    cur[c * channels + s] += 0.5f + ((c * 31 + s * 7 + i) % 11) * 0.25f;
        }
    }

    [Test]
    public void BatchedJobGivesTheSameFieldAsTheStaticChemistryPath()
    {
        const int copies = 3;
        const float dt = 0.5f;
        var p = _rules.BuildBiosphereParams();
        using var table = ChemistryTable.Build(_rules);
        ChemistryView view = table.View;
        using var founder = new NativeArray<CellGene>(CellProgram.GenomeSize, Allocator.Persistent);

        var chunks = new ChunkBiosphere[copies];
        var slots = new NativeArray<ChunkSlot>(copies, Allocator.Persistent);
        int length = p.FieldSide * p.FieldSide * view.Channels;
        var current = new NativeArray<float>(length, Allocator.Persistent);
        var spare = new NativeArray<float>(length, Allocator.Persistent);
        try
        {
            for (int k = 0; k < copies; k++)
            {
                chunks[k] = new ChunkBiosphere(k, in p, in view);
                var cur = chunks[k].Field.Current;
                for (int i = 0; i < length; i++)
                {
                    float v = ((i * 7919) % 1000) / 100f;
                    cur[i] = v;
                    if (k == 0) current[i] = v;
                }
                var slot = default(ChunkSlot);
                chunks[k].Bind(ref slot);
                chunks[k].WriteTick(ref slot, 0f, 1u);
                slots[k] = slot;
            }

            ChemistryKernels.Step(in view, current, spare, p.FieldSide, dt, p.ReactionMinExtent, true);
            BiosphereStepJob.ScheduleAll(slots, copies, in view, in p, founder, dt, default).Complete();

            for (int k = 0; k < copies; k++)
            {
                Assert.AreEqual(1, slots[k].Flip, "the job records the flip in its slot");
                chunks[k].Field.SetFlipped(slots[k].Flip != 0);
                var result = chunks[k].Field.Current;
                for (int i = 0; i < length; i++)
                    Assert.AreEqual(BitConverter.SingleToInt32Bits(spare[i]), BitConverter.SingleToInt32Bits(result[i]), $"chunk {k} value {i}");
            }
        }
        finally
        {
            for (int k = 0; k < copies; k++) chunks[k]?.Dispose();
            slots.Dispose();
            current.Dispose();
            spare.Dispose();
        }
    }

    [Test]
    public void DeferredTicksOver64ChunksKeepTheEnergyBalanceAndTheElementMass()
    {
        var ledger = new EnergyLedger();
        using var system = new BiosphereSystem(_rules) { Deferred = true };
        system.Tick(0.5f, _index, ledger, 16);
        system.CompletePending();
        Assert.AreEqual(Chunks, system.ChunkCount);

        Pour(system);
        system.Tick(0.5f, _index, ledger, 16);
        system.CompletePending();
        float4 mass0 = system.ElementMass;
        Assert.Greater(mass0.x + mass0.y + mass0.z + mass0.w, 1f, "the poured substances are in the element mass");

        for (int tick = 0; tick < 50; tick++)
        {
            float before = system.EnergyStock;
            ledger.Flows = default;
            system.Tick(0.5f, _index, ledger, 16);
            Assert.IsTrue(system.IsPending, "Deferred leaves the chain open");
            system.CompletePending();

            ref var f = ref ledger.Flows;
            float expected = before + f.CellSeed + f.CellSoilIntake + f.CellYield
                           - f.CellBasal - f.CellDivision - f.CellFruitCost - (f.SoilReturn + f.CellDeath);
            Assert.AreEqual(expected, system.EnergyStock, 1e-3f * math.max(1f, expected) + 0.05f, $"energy at tick {tick}");

            float4 mass = system.ElementMass;
            for (int e = 0; e < 4; e++)
                Assert.AreEqual(mass0[e], mass[e], 1e-3f * math.max(1f, mass0[e]), $"element {e} at tick {tick}");
        }
        Assert.Greater(system.CellCount, 0);
    }

    [Test]
    public void TickAndCompletePendingAllocateNothingAfterWarmUp()
    {
        var ledger = new EnergyLedger();
        using var system = new BiosphereSystem(_rules) { Deferred = true };
        for (int k = 0; k < 4; k++)
        {
            system.Tick(0.5f, _index, ledger, 16);
            system.CompletePending();
        }

        AllocationAssert.Zero(() =>
        {
            system.Tick(0.5f, _index, ledger, 16);
            system.CompletePending();
        }, 16, "BiosphereSystem.Tick + CompletePending");
    }
}
