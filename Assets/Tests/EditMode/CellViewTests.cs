using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.EntitySystem.Biosphere;
using TheRavine.Extensions;
using TheRavine.ViewControl;

[Category("Core")]
public class CellViewTests
{
    private SimulationRules _rules;
    private ChemistryTable _table;
    private ChemistryView _view;
    private BiosphereParams _p;
    private ChunkBiosphere _chunk;
    private CellLook _look;
    private LongDictionary<ChunkBiosphere> _chunks;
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
        _chunks = new LongDictionary<ChunkBiosphere> { [_chunk.Key] = _chunk };
        _instances = new CellInstances();
    }

    [Test]
    [Category("Performance")]
    public void RotationRebuildsOnlyWhenTheSelectedChunksChange()
    {
        Place(0, Cell(10, 5), 0, 0, _look.EnergyMax, 7f);
        Place(1, Cell(55, 55), 0, 0, _look.EnergyMax, 7f);
        _chunk.HeightRange = new float2(7f);
        float3 eye = new(192f, 7f, 320f);
        float3 up = new(0, 1, 0), right = new(1, 0, 0), forward = new(0, 0, 1);
        var north = TheRavine.Base.Frustum6.FromPerspective(eye, forward, right, up, 70, 1, 1, 500);
        var south = TheRavine.Base.Frustum6.FromPerspective(eye, -forward, -right, up, 70, 1, 1, 500);
        Assert.IsTrue(_instances.Refresh(_chunks, 192f, 320f, _look, north, false));
        Assert.AreEqual(1, _instances.Total);
        Assert.Greater(_instances.GetInstance(0, 0).z, 320f);
        Assert.IsFalse(_instances.Refresh(_chunks, 192f, 320f, _look, north, true));
        Assert.IsTrue(_instances.Refresh(_chunks, 192f, 320f, _look, south, true));
        Assert.AreEqual(1, _instances.Total);
        Assert.Less(_instances.GetInstance(0, 0).z, 320f);
        Assert.IsTrue(_instances.TryGetGroupBounds(0, out float3 min, out float3 max));
        Assert.Less(max.z, 320f);
        Assert.Less(min.z, max.z);
        AllocationAssert.Zero(() => _instances.Refresh(_chunks, 192f, 320f, _look, south, true), 32, "cell view");
    }

    [Test]
    public void ProjectedSizeCullsDistantTinyCellDespiteNearbyCellInSameGroup()
    {
        _look.CellSize = 0.2f;
        _look.TypeScale[0] = 1f;
        Place(0, Cell(10, 5), 0, 0, _look.EnergyMax, 0f);   // (149, y, 267)
        Place(1, Cell(10, 60), 0, 0, _look.EnergyMax, 0f);  // (149, y, 377)
        _chunk.HeightRange = new float2(0f);

        float3 eye = new(149f, 0f, 260f);
        var cam = new TheRavine.Base.CameraFrustumState
        {
            Frustum = TheRavine.Base.Frustum6.FromPerspective(eye, new float3(0, 0, 1), new float3(1, 0, 0), new float3(0, 1, 0), 60f, 1.5f, 0.5f, 500f),
            Position = eye,
            Forward = new float3(0, 0, 1),
            IsOrthographic = false,
            FovDegrees = 60f,
            PixelHeight = 600,
            RenderScale = 1f,
            NearClip = 0.5f,
            Valid = true
        };
        var cull = TheRavine.Base.InstanceCullParams.FromState(in cam, true, true, 0f, 3f, 0.15f);
        Assert.IsTrue(_instances.Refresh(_chunks, 149f, 320f, _look, null, false, in cull, null));
        Assert.AreEqual(1, _instances.Total);
        Assert.Less(_instances.GetInstance(0, 0).z, 280f);
    }

    [Test]
    public void MyceliumQuadsOutsideFrustumAreExcluded()
    {
        _look.SpeciesWeb[0] = true;
        for (int i = 0; i < 2; i++)
        {
            int p = Cell(10 + i, 5);
            Place(i, p, 0, 0, 1f, 7f);
            _chunk.Bond[i] = CellBond.Pack(1, 1);
            _chunk.Occupancy[p] = (short)(i + 1);
        }
        for (int i = 0; i < 2; i++)
        {
            int idx = 2 + i;
            int p = Cell(10 + i, 55);
            Place(idx, p, 0, 0, 1f, 7f);
            _chunk.Bond[idx] = CellBond.Pack(1, 1);
            _chunk.Occupancy[p] = (short)(idx + 1);
        }
        _chunk.HeightRange = new float2(7f);

        float3 eye = new(150f, 7f, 320f);
        float3 up = new(0, 1, 0), x = new(1, 0, 0), z = new(0, 0, 1);
        var north = TheRavine.Base.Frustum6.FromPerspective(eye, z, x, up, 70f, 1.5f, 1f, 500f);
        var south = TheRavine.Base.Frustum6.FromPerspective(eye, -z, -x, up, 70f, 1.5f, 1f, 500f);

        using var web = new MyceliumInstances();
        Assert.IsTrue(web.Refresh(_chunks, 150f, 320f, _look, north, false));
        Assert.AreEqual(2, web.Total);
        Assert.IsTrue(web.TryGetSpeciesBounds(0, out float3 nMin, out _));
        Assert.Greater(nMin.z, 320f);

        Assert.IsTrue(web.Refresh(_chunks, 150f, 320f, _look, south, true));
        Assert.AreEqual(2, web.Total);
        Assert.IsTrue(web.TryGetSpeciesBounds(0, out _, out float3 sMax));
        Assert.Less(sMax.z, 320f);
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

    [Test]
    public void LifeViewTracksUntaggedCameraHandoffAndLoss()
    {
        var existing = Camera.allCameras;
        var a = new GameObject("first", typeof(Camera));
        var b = new GameObject("second", typeof(Camera));
        var first = a.GetComponent<Camera>();
        var second = b.GetComponent<Camera>();
        var state = new TheRavine.Base.CameraFrustumState();
        var projected = new bool[1];
        try
        {
            foreach (var camera in existing) camera.enabled = false;
            first.depth = 1;
            second.depth = 0;
            second.orthographic = true;
            Assert.IsTrue(CameraComponent.UpdateLifeView(ref state, projected, out _));
            Assert.AreSame(first, state.SourceCamera);
            projected[0] = true;
            second.depth = 2;
            Assert.IsTrue(CameraComponent.UpdateLifeView(ref state, projected, out _));
            Assert.AreSame(second, state.SourceCamera);
            Assert.IsTrue(state.IsOrthographic);
            Assert.IsFalse(projected[0]);
            first.enabled = second.enabled = false;
            Assert.AreEqual(ViewOrientation.HasPivot, CameraComponent.UpdateLifeView(ref state, projected, out _));
            Assert.IsFalse(state.Valid);
            Assert.IsNull(state.SourceCamera);
        }
        finally
        {
            Object.DestroyImmediate(a);
            Object.DestroyImmediate(b);
            foreach (var camera in existing) camera.enabled = true;
        }
    }

    [TestCase(CellShape.Sphere)]
    [TestCase(CellShape.Cube)]
    [TestCase(CellShape.Capsule)]
    [TestCase(CellShape.Cylinder)]
    public void CellBoundsIncludeMeshTopAtZeroMargin(CellShape shape)
    {
        _look.SpeciesShape[0] = shape;
        _look.CellSize = 2f;
        _look.TypeScale[0] = 1f;
        Place(0, Cell(10, 5), 0, 0, _look.EnergyMax, 7f);
        _instances.Rebuild(_chunks, 149f, 267f, _look);
        Assert.IsTrue(_instances.TryGetGroupBounds(0, out float3 min, out float3 max));
        float4 instance = _instances.GetInstance(0, 0);
        Bounds mesh = CellRenderer.MeshOf(shape).bounds;
        float3 top = instance.xyz + (float3)mesh.max * instance.w;
        Assert.Less(math.distance(top, max), 1e-4f);
        Assert.Less(math.distance(instance.xyz + (float3)mesh.min * instance.w, min), 1e-4f);
        var edge = TheRavine.Base.Frustum6.FromOrthographic(
            new float3(instance.x, top.y + 0.9f, instance.z - 10f),
            new float3(0, 0, 1), new float3(1, 0, 0), new float3(0, 1, 0), 1, 2, 1, 20);
        Assert.AreNotEqual(TheRavine.Base.FrustumTestResult.Outside, edge.TestAabb(min, max));
        Assert.AreEqual(TheRavine.Base.FrustumTestResult.Outside, edge.TestAabb(min - 0.2f, max - 0.2f));
    }

    [Test]
    public void RotationCanSelectOnlyTheWebWhileCellsReuseAnEmptyBuffer()
    {
        _look.SpeciesWeb[0] = true;
        _look.CellSize = 0.1f;
        for (int t = 0; t < _look.TypeCount; t++) _look.TypeScale[t] = 1f;
        for (int i = 0; i < 2; i++)
        {
            int p = Cell(0, 5 + i);
            Place(i, p, 0, 0, 1f, 7f);
            _chunk.Bond[i] = CellBond.Pack(1, 1);
            _chunk.Occupancy[p] = (short)(i + 1);
        }
        _chunk.HeightRange = new float2(7f);
        float3 eye = new(129.5f, 7, 240);
        float3 up = new(0, 1, 0), x = new(1, 0, 0), z = new(0, 0, 1);
        var away = TheRavine.Base.Frustum6.FromOrthographic(eye, -z, -x, up, 50, 1, 1, 500);
        var edge = TheRavine.Base.Frustum6.FromOrthographic(eye, -x, z, up, 50, 1, 1, 500);
        using var web = new MyceliumInstances();
        _instances.Refresh(_chunks, 149, 267, _look, away, false);
        web.Refresh(_chunks, 149, 267, _look, away, false);
        Assert.IsFalse(web.HasInstances);
        _instances.Refresh(_chunks, 149, 267, _look, edge, true);
        Assert.AreEqual(0, _instances.Total);
        Assert.IsTrue(web.Refresh(_chunks, 149, 267, _look, edge, true));
        Assert.IsTrue(web.HasInstances);
        Assert.AreEqual(2, web.Total);
        Assert.IsFalse(web.Refresh(_chunks, 149, 267, _look, edge, true));
        Assert.IsTrue(web.Refresh(_chunks, 149, 267, _look, away, true));
        Assert.IsFalse(web.HasInstances);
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

        _instances.Rebuild(_chunks, 149f, 267f, _look);

        Assert.IsTrue(_instances.Built);
        Assert.AreEqual(1, _instances.CountOf(0));
        Assert.AreEqual(0, _instances.CountOf(_look.Groups + 3));
    }

    [Test]
    public void InstanceSitsOnTheCellCentreAtTheTerrainHeight()
    {
        Place(0, Cell(10, 5), 0, 0, _look.EnergyMax, 7f);

        _instances.Rebuild(_chunks, 149f, 267f, _look);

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

        _instances.Rebuild(_chunks, 140f, 260f, _look);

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
        _instances.Rebuild(_chunks, 132f, 260f, _look);
        Assert.AreEqual(1, _instances.Total);

        _instances.Rebuild(_chunks, 5000f, 5000f, _look);
        Assert.AreEqual(0, _instances.Total);
    }

    [Test]
    public void NegativeBoundaryIncludesBothSidesAndUnloadingClearsTheCache()
    {
        using var left = new ChunkBiosphere(Position2Int.Pack(-2, -1), in _p, in _view);
        using var right = new ChunkBiosphere(Position2Int.Pack(-1, -1), in _p, in _view);
        foreach (var chunk in new[] { left, right })
        {
            _chunks[chunk.Key] = chunk;
            var positions = chunk.Pos;
            var counts = chunk.Counters;
            positions[0] = Cell(chunk == left ? 63 : 0, 63);
            counts[CellTally.Count] = 1;
        }
        _look.Radius = 1f;
        _instances.Rebuild(_chunks, -128f, -1f, _look);
        Assert.AreEqual(2, _instances.Total);
        _chunks.Remove(left.Key);
        _instances.Rebuild(_chunks, -128f, -1f, _look);
        Assert.AreEqual(-127f, _instances.GetInstance(0, 0).x);
        _chunks.Remove(right.Key);
        _instances.Rebuild(_chunks, -128f, -1f, _look);
        Assert.IsTrue(_instances.Built);
        Assert.AreEqual(0, _instances.Total);
        Assert.AreEqual(0, _instances.CountOf(0));
    }

    [Test]
    public void DistantPopulationsDoNotGrowTheDefaultCandidateRange()
    {
        Place(0, Cell(0, 0), 0, 0, 1f, 0f);
        _instances.Rebuild(_chunks, 192f, 320f, _look);
        int capacity = _instances.CandidateCapacity;
        Assert.AreEqual(9, capacity);
        using var distant = new ChunkBiosphere(Position2Int.Pack(20, 2), in _p, in _view);
        distant.Counters[CellTally.Count] = 1;
        _chunks[distant.Key] = distant;
        _instances.Rebuild(_chunks, 192f, 320f, _look);
        Assert.AreEqual(capacity, _instances.CandidateCapacity);
        Assert.AreEqual(1, _instances.Total);
        _instances.Rebuild(_chunks, 20 * 128f, 257f, _look);
        Assert.AreEqual(1, _instances.Total);
    }

    [Test]
    public void VisibleCellsMatchBruteForceAsTheCameraMoves()
    {
        var random = new System.Random(101);
        for (int i = 0; i < _chunk.Capacity; i++) Place(i, random.Next(CellTickJob.ChunkCells), 0, 0, 1f, 0f);
        foreach (float radius in new[] { 0f, 20f, 120f, 260f })
        {
            _look.Radius = radius;
            for (int step = 0; step < 20; step++)
            {
                float x = random.Next(-128, 384);
                float z = random.Next(128, 512);
                _instances.Rebuild(_chunks, x, z, _look);
                int expected = 0;
                for (int i = 0; i < _chunk.CellCount; i++)
                {
                    int pos = _chunk.Pos[i];
                    float wx = 129f + (pos % CellTickJob.ChunkSide) * 2f;
                    float wz = 257f + (pos / CellTickJob.ChunkSide) * 2f;
                    if (math.distancesq(new float2(wx, wz), new float2(x, z)) > radius * radius) continue;
                    float4 instance = _instances.GetInstance(0, expected++);
                    Assert.AreEqual(wx, instance.x);
                    Assert.AreEqual(wz, instance.z);
                }
                Assert.AreEqual(expected, _instances.Total);
            }
        }
    }

    [Test]
    public void TheInstanceCapStopsTheBuildConsistently()
    {
        for (int i = 0; i < 5; i++) Place(i, Cell(i, 0), 0, 0, 5f, 0f);

        _look.MaxInstances = 3;
        _instances.Rebuild(_chunks, 140f, 256f, _look);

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

        _instances.Rebuild(_chunks, 140f, 260f, _look);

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
    [Category("Performance")]
    public void RebuildAllocatesNothingAfterWarmUp()
    {
        for (int i = 0; i < 8; i++) Place(i, Cell(i, 3), i % 4, i % 3, 5f, 1f);

        AllocationAssert.Zero(() => _instances.Rebuild(_chunks, 140f, 260f, _look), 32, "CellInstances.Rebuild");
    }

    [Test]
    public void CellRendererRespectsBuiltAndPendingGuardsInHeadlessMode()
    {
        using var system = new BiosphereSystem(_rules);
        var view = CellRenderer.Create(system, _look);
        try
        {
            var lateUpdate = typeof(CellRenderer).GetMethod("LateUpdate", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var draw = typeof(CellRenderer).GetMethod("Draw", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var pendingField = typeof(BiosphereSystem).GetField("_pending", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var instancesField = typeof(CellRenderer).GetField("_instances", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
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
            typeof(CellRenderer).GetMethod("OnDestroy", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.Invoke(view, null);
            Object.DestroyImmediate(view.gameObject);
        }
    }
}
