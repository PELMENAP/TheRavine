using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using TheRavine.Generator;
using TheRavine.EntitySystem.Critters;

public class CritterLatticeTests
{
    private const float Dt = 0.25f;

    private SimulationRules _rules;
    private CritterParams _p;
    private CritterTestEnvironment _env;
    private CritterSystem _system;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _p = _rules.BuildCritterParams();
        _p.Enabled = true;
        _p.FoundersPerChunk = 0;
        _p.ReseedRate = 0f;
        _p.Wander = 0f;
        _env = new CritterTestEnvironment { Food = 0f, Keys = CritterTestEnvironment.ChunkBlock(8) };
    }

    [TearDown]
    public void TearDown()
    {
        _system?.Dispose();
        _system = null;
        TestRules.Release(_rules);
    }

    private CritterSystem Make() => _system = new CritterSystem(_env, new EnergyLedger(), _rules.CritterSpecies, 4096, 4);

    // A critter that walks at full speed and does nothing else: no turning, eating, attacking or breeding.
    private static int AddWalker(CritterSystem system, int2 cell, byte heading)
    {
        int c = CritterLifecycleTests.AddCritter(system, 0, CritterStore.CenterOf(cell), 1e6f);
        var store = system.Store;
        var genome = store.Genome;
        int g0 = CritterStore.GenomeOffset(c);
        for (int k = 0; k < CritterGenome.ControllerCount; k++) genome[g0 + k] = 0f;
        genome[g0 + CritterGenome.BiasIndex(CritterOutput.Speed)] = 10f;
        genome[g0 + CritterGenome.IdxMaxAge] = 1e6f;
        var h = store.Heading;
        h[c] = heading;
        return c;
    }

    [Test]
    public void MeanSpeedMatchesTheGene()
    {
        var system = Make();
        int c = AddWalker(system, new int2(3, 200), 0);

        int2 start = system.Store.Cell[c];
        int steps = 0;
        for (int tick = 0; tick < 1000; tick++)
        {
            system.Step(Dt, in _p);
            Assert.AreEqual(1, system.Count);
            steps += system.Store.Moved[0];
        }

        float expected = system.Store.Speed[0];
        Assert.AreEqual(_p.MaxSpeed, expected, 1e-3f);
        float travelled = steps * MapGenerator.TerrainScale;
        float mean = travelled / (1000 * Dt);
        Assert.AreEqual(expected, mean, expected * 0.02f);
        Assert.AreEqual(steps, system.Store.Cell[0].x - start.x);
    }

    [Test]
    public void NoCellHoldsMoreThanTheCapacity()
    {
        // One critter per cell at the start and room to roam on all sides: every refusal below comes from a full cell.
        _p.CellCapacity = 1;
        var system = Make();
        for (int i = 0; i < 160; i++)
            AddWalker(system, new int2(200 + i % 16, 200 + i / 16), (byte)(i % 8));

        var counts = new Dictionary<int2, int>();
        bool refused = false;
        for (int tick = 0; tick < 200; tick++)
        {
            system.Step(Dt, in _p);
            counts.Clear();
            var store = system.Store;
            for (int i = 0; i < store.Count; i++)
            {
                counts.TryGetValue(store.Cell[i], out int n);
                counts[store.Cell[i]] = n + 1;
                if (store.Speed[i] == 0f) refused = true;
            }
            foreach (var pair in counts) Assert.LessOrEqual(pair.Value, _p.CellCapacity, $"tick {tick} cell {pair.Key}");
        }
        Assert.IsTrue(refused, "the crowd never met a full cell, the test does not exercise the capacity");
    }

    [Test]
    public void NoCritterStandsOnWater()
    {
        _env.WaterFromX = 40;
        var system = Make();
        for (int i = 0; i < 40; i++) AddWalker(system, new int2(10 + i % 5, 10 + i / 5), (byte)(i % 3 == 0 ? 7 : i % 3 == 1 ? 0 : 1));

        var view = system.World.View;
        bool reachedShore = false;
        for (int tick = 0; tick < 400; tick++)
        {
            system.Step(Dt, in _p);
            var store = system.Store;
            for (int i = 0; i < store.Count; i++)
            {
                Assert.IsTrue(view.TryLocateCell(store.Cell[i], out int slot, out int idx, out _));
                Assert.AreNotEqual(0, system.World.View.Land[slot * CritterWorldView.LandCells + idx], $"tick {tick} critter {i}");
                if (store.Cell[i].x == 39) reachedShore = true;
            }
        }
        Assert.AreEqual(40, system.Count);
        Assert.IsTrue(reachedShore, "no critter reached the shore");
    }

    [Test]
    public void ViewPositionRunsFromPreviousToCurrentCell()
    {
        var prev = new int2(4, 9);
        var cell = new int2(5, 10);
        Assert.AreEqual(CritterStore.CenterOf(prev), CritterInstances.Drawn(prev, cell, 0f));
        Assert.AreEqual(CritterStore.CenterOf(cell), CritterInstances.Drawn(prev, cell, 1f));
        float2 mid = CritterInstances.Drawn(prev, cell, 0.5f);
        Assert.AreEqual((CritterStore.CenterOf(prev).x + CritterStore.CenterOf(cell).x) * 0.5f, mid.x, 1e-5f);

        Assert.AreEqual(0f, CritterInstances.Factor(10f, 10f, Dt));
        Assert.AreEqual(0.5f, CritterInstances.Factor(10.125f, 10f, Dt), 1e-5f);
        Assert.AreEqual(1f, CritterInstances.Factor(11f, 10f, Dt));
        Assert.AreEqual(1f, CritterInstances.Factor(11f, float.NaN, Dt));
    }

    [Test]
    public void PreviousCellIsTheCellBeforeTheStep()
    {
        var system = Make();
        AddWalker(system, new int2(3, 200), 0);
        for (int tick = 0; tick < 40; tick++)
        {
            int2 before = system.Store.Cell[0];
            system.Step(Dt, in _p);
            Assert.AreEqual(before, system.Store.Prev[0]);
            int2 d = system.Store.Cell[0] - system.Store.Prev[0];
            Assert.LessOrEqual(math.abs(d.x), 1);
            Assert.LessOrEqual(math.abs(d.y), 1);
            Assert.AreEqual(system.Store.Moved[0] == 1, math.any(d != 0));
        }
    }

    [Test]
    public void FindNearestSeesAcrossChunkBorders()
    {
        var system = Make();
        // Cell 63 of chunk 0 and cell 64 of chunk 1 are neighbours on the lattice.
        int c = CritterLifecycleTests.AddCritter(system, 0, CritterStore.CenterOf(new int2(64, 10)), 20f);
        system.Step(0.001f, in _p);

        float2 from = CritterStore.CenterOf(new int2(63, 10));
        Assert.IsTrue(system.FindNearest(from, 4f, in _p, out int index, out float2 position, out float distance));
        Assert.AreEqual(CritterStore.CenterOf(system.Store.Cell[index]), position);
        Assert.AreEqual(MapGenerator.TerrainScale, distance, 1e-4f);
        Assert.AreEqual(1, system.Count);
        Assert.GreaterOrEqual(c, 0);
    }

    [Test]
    public void StepAllocatesNothingOnTheLattice()
    {
        var system = Make();
        for (int i = 0; i < 2000; i++) AddWalker(system, new int2(5 + i % 100, 5 + i / 100), (byte)(i % 8));
        system.Step(Dt, in _p);
        var local = _p;
        AllocationAssert.Zero(() => system.Step(Dt, in local), 50, "CritterSystem.Step on the lattice");
    }
}
