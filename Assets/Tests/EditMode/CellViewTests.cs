using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.EntitySystem.Biosphere;
using TheRavine.Extensions;
using TheRavine.ViewControl;

public class CellViewTests
{
    private SimulationRules _rules;
    private ChemistryTable _table;
    private ChemistryView _view;
    private BiosphereParams _p;
    private ChunkBiosphere _chunk;
    private CellLook _look;
    private ChunkBiosphere[] _chunks;
    private CellInstances _instances;

    [SetUp]
    public void SetUp()
    {
        _rules = ScriptableObject.CreateInstance<SimulationRules>();
        _p = _rules.BuildBiosphereParams();
        _table = ChemistryTable.Build(_rules);
        _view = _table.View;
        _chunk = new ChunkBiosphere(Position2Int.Pack(1, 2), in _p, in _view);
        _look = CellLook.Build(_rules);
        _chunks = new[] { _chunk };
        _instances = new CellInstances();
    }

    [Test]
    public void LifeViewsAndSeedingUseTheLocalPivotWithoutACameraTag()
    {
        bool hadPivot = ViewOrientation.HasPivot;
        Vector3 previous = ViewOrientation.Pivot;
        try
        {
            var focus = new Vector3(135f, 12f, -70f);
            ViewOrientation.SetPivot(focus);
            Assert.IsTrue(CameraComponent.TryGetViewPoint(out var center));
            Assert.IsTrue(CameraComponent.TryGetViewPoint(out var seed, raycast: true));
            Assert.AreEqual(focus, center);
            Assert.AreEqual(focus, seed);
        }
        finally
        {
            if (hadPivot) ViewOrientation.SetPivot(previous);
            else ViewOrientation.ClearPivot();
        }
    }

    [TearDown]
    public void TearDown()
    {
        _instances?.Dispose();
        _chunk.Dispose();
        _table.Dispose();
        Object.DestroyImmediate(_rules);
    }

    private void Place(int index, int pos, int species, int type, float energy, float height)
    {
        var posArray = _chunk.Pos;
        var speciesArray = _chunk.Species;
        var typeArray = _chunk.Type;
        var energyArray = _chunk.Energy;
        var heightArray = _chunk.Height;
        var counters = _chunk.Counters;
        posArray[index] = pos;
        speciesArray[index] = species;
        typeArray[index] = type;
        energyArray[index] = energy;
        heightArray[pos] = height;
        counters[CellTally.Count] = index + 1;
    }

    private static int Cell(int lx, int lz) => lz * CellTickJob.ChunkSide + lx;

    [Test]
    public void FreshInstancesAreNotBuiltAndEveryCountIsZero()
    {
        Assert.IsFalse(_instances.Built);
        foreach (int g in new[] { -1, 0, 1, _look.Groups - 1, _look.Groups, 1000 })
            Assert.AreEqual(0, _instances.CountOf(g), $"group {g}");
    }

    [Test]
    public void RebuildMarksTheInstancesBuiltAndCountsTheChunk()
    {
        Place(0, Cell(10, 5), 0, 0, _look.EnergyMax, 7f);

        _instances.Rebuild(_chunks, 1, 149f, 267f, _look);

        Assert.IsTrue(_instances.Built);
        Assert.AreEqual(1, _instances.CountOf(0));
        Assert.AreEqual(0, _instances.CountOf(_look.Groups + 3));
    }

    [Test]
    public void InstanceSitsOnTheCellCentreAtTheTerrainHeight()
    {
        Place(0, Cell(10, 5), 0, 0, _look.EnergyMax, 7f);

        _instances.Rebuild(_chunks, 1, 149f, 267f, _look);

        Assert.AreEqual(1, _instances.Total);
        Assert.AreEqual(1, _instances.Counts[0]);
        float4 at = _instances.GetInstance(0, 0);
        Assert.AreEqual(128f + 10.5f * 2f, at.x, 1e-3f);
        Assert.AreEqual(256f + 5.5f * 2f, at.z, 1e-3f);
        Assert.AreEqual(7f + _look.CellSize * 0.5f, at.y, 1e-3f);
    }

    [Test]
    public void SpeciesAndTypeSelectTheGroup()
    {
        int types = _look.TypeCount;
        Place(0, Cell(1, 1), 0, 0, 5f, 0f);
        Place(1, Cell(2, 1), 1, 2, 5f, 0f);
        Place(2, Cell(3, 1), 3, 1, 5f, 0f);

        _instances.Rebuild(_chunks, 1, 140f, 260f, _look);

        Assert.AreEqual(3, _instances.Total);
        Assert.AreEqual(_look.Groups, _instances.Counts.Length);
        Assert.AreEqual(1, _instances.Counts[0 * types + 0]);
        Assert.AreEqual(1, _instances.Counts[1 * types + 2]);
        Assert.AreEqual(1, _instances.Counts[3 * types + 1]);
        int sum = 0;
        for (int g = 0; g < _instances.Counts.Length; g++) sum += _instances.Counts[g];
        Assert.AreEqual(3, sum);
    }

    [Test]
    public void CellsBeyondTheRadiusAreNotDrawn()
    {
        Place(0, Cell(2, 2), 0, 0, 5f, 0f);
        Place(1, Cell(60, 60), 0, 0, 5f, 0f);

        _look.Radius = 30f;
        _instances.Rebuild(_chunks, 1, 132f, 260f, _look);
        Assert.AreEqual(1, _instances.Total);

        _instances.Rebuild(_chunks, 1, 5000f, 5000f, _look);
        Assert.AreEqual(0, _instances.Total);
    }

    [Test]
    public void TheInstanceCapStopsTheBuildConsistently()
    {
        for (int i = 0; i < 5; i++) Place(i, Cell(i, 0), 0, 0, 5f, 0f);

        _look.MaxInstances = 3;
        _instances.Rebuild(_chunks, 1, 140f, 256f, _look);

        Assert.AreEqual(3, _instances.Total);
        int sum = 0;
        for (int g = 0; g < _instances.Counts.Length; g++) sum += _instances.Counts[g];
        Assert.AreEqual(3, sum);
    }

    [Test]
    public void LowEnergyMakesTheCellSmallerAndTheTypeScalesIt()
    {
        Place(0, Cell(1, 1), 0, 0, _look.EnergyMax, 0f);
        Place(1, Cell(2, 1), 0, 0, 0.01f, 0f);
        Place(2, Cell(3, 1), 0, 2, _look.EnergyMax, 0f);

        _instances.Rebuild(_chunks, 1, 140f, 260f, _look);

        int types = _look.TypeCount;
        float full = _instances.GetInstance(0 * types + 0, 0).w;
        float low = _instances.GetInstance(0 * types + 0, 1).w;
        float fruit = _instances.GetInstance(0 * types + 2, 0).w;
        Assert.Less(low, full);
        Assert.AreEqual(_look.CellSize * _look.EnergyScaleMin, low, _look.CellSize * 0.05f);
        Assert.Greater(fruit, full);
    }

    [Test]
    public void DefaultLooksAreDiverseInColourShapeAndType()
    {
        var shapes = new System.Collections.Generic.HashSet<CellShape>();
        for (int a = 0; a < _look.SpeciesCount; a++)
        {
            shapes.Add(_look.SpeciesShape[a]);
            for (int b = a + 1; b < _look.SpeciesCount; b++)
            {
                Color ca = _look.SpeciesColor[a], cb = _look.SpeciesColor[b];
                float distance = math.abs(ca.r - cb.r) + math.abs(ca.g - cb.g) + math.abs(ca.b - cb.b);
                Assert.Greater(distance, 0.5f, $"{_look.SpeciesName[a]} and {_look.SpeciesName[b]} look alike");
            }
        }
        Assert.GreaterOrEqual(shapes.Count, 3);

        Assert.AreNotEqual(_look.ColorOf(0, 0), _look.ColorOf(0, 1));
        Assert.AreNotEqual(_look.TypeScale[0], _look.TypeScale[2]);
    }

    [Test]
    public void RebuildAllocatesNothingAfterWarmUp()
    {
        for (int i = 0; i < 8; i++) Place(i, Cell(i, 3), i % 4, i % 3, 5f, 1f);

        AllocationAssert.Zero(() => _instances.Rebuild(_chunks, 1, 140f, 260f, _look), 32, "CellInstances.Rebuild");
    }

    [Test]
    public void BiosphereViewRespectsBuiltAndPendingGuardsInHeadlessMode()
    {
        using var system = new BiosphereSystem(_rules);
        var view = BiosphereView.Create(system, _look, panel: false);
        try
        {
            var lateUpdate = typeof(BiosphereView).GetMethod("LateUpdate", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var draw = typeof(BiosphereView).GetMethod("Draw", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var pendingField = typeof(BiosphereSystem).GetField("_pending", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var instancesField = typeof(BiosphereView).GetField("_instances", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var instances = (CellInstances)instancesField.GetValue(view);

            Assert.IsFalse(instances.Built);
            Assert.DoesNotThrow(() => draw.Invoke(view, null));

            bool hadPivot = ViewOrientation.HasPivot;
            Vector3 previous = ViewOrientation.Pivot;
            try
            {
                ViewOrientation.SetPivot(Vector3.zero);
                pendingField.SetValue(system, true);
                lateUpdate.Invoke(view, null);
                Assert.IsFalse(instances.Built, "LateUpdate skips rebuild while IsPending");

                pendingField.SetValue(system, false);
                lateUpdate.Invoke(view, null);
                Assert.IsTrue(instances.Built, "LateUpdate rebuilds once pending clears");
            }
            finally
            {
                pendingField.SetValue(system, false);
                if (hadPivot) ViewOrientation.SetPivot(previous);
                else ViewOrientation.ClearPivot();
            }
        }
        finally
        {
            Object.DestroyImmediate(view.gameObject);
        }
    }
}
