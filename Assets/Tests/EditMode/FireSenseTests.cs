using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using TheRavine.Extensions;
using TheRavine.Generator;
using UnityEngine;

[Category("Core")]
public class FireSenseTests
{
    private static void Fill(int2[] cells, out NativeHashMap<long, FireCell> map, out NativeList<long> dense)
    {
        map   = new NativeHashMap<long, FireCell>(math.max(cells.Length, 16), Allocator.Persistent);
        dense = new NativeList<long>(math.max(cells.Length, 16), Allocator.Persistent);
        for (int i = 0; i < cells.Length; i++)
        {
            long key = Position2Int.Pack(cells[i].x, cells[i].y);
            if (!map.TryAdd(key, new FireCell { Left = 1f, Total = 1f, Size = 1f, Slot = dense.Length })) continue;
            dense.Add(key);
        }
    }

    private static void AssertSame(NativeHashMap<long, FireCell> map, NativeList<long> dense, float2 p, int radius, string what)
    {
        bool a = FireEvent.FindNearestBurning(map.AsReadOnly(), p, radius, out float2 ca, out float da);
        bool b = FireEvent.FindNearestBurningDense(dense.AsArray(), p, radius, out float2 cb, out float db);
        Assert.AreEqual(a, b, what);
        Assert.AreEqual(da, db, what);
        Assert.AreEqual(ca.x, cb.x, what);
        Assert.AreEqual(ca.y, cb.y, what);
    }

    [Test]
    [Category("Fuzz")]
    public void DenseScanMatchesTheSquareScanOnRandomInputs()
    {
        var rng = new System.Random(5);
        for (int round = 0; round < 400; round++)
        {
            int n = rng.Next(0, 90);
            var cells = new int2[n];
            for (int i = 0; i < n; i++) cells[i] = new int2(rng.Next(-20, 21), rng.Next(-20, 21));
            Fill(cells, out var map, out var dense);
            try
            {
                float2 p = round % 3 == 0
                    ? FireEvent.CellCenter(Position2Int.Pack(rng.Next(-5, 6), rng.Next(-5, 6)))
                    : new float2((float)rng.NextDouble() * 40f - 20f, (float)rng.NextDouble() * 40f - 20f) * MapGenerator.TerrainScale;
                AssertSame(map, dense, p, rng.Next(0, 16), $"round {round}");
            }
            finally
            {
                map.Dispose();
                dense.Dispose();
            }
        }
    }

    [Test]
    public void SymmetricCellsAtTheSameDistanceResolveTheSameWay()
    {
        Fill(new[] { new int2(3, 0), new int2(-3, 0), new int2(0, 3), new int2(0, -3) }, out var map, out var dense);
        try
        {
            AssertSame(map, dense, FireEvent.CellCenter(Position2Int.Pack(0, 0)), 5, "four-way tie");
        }
        finally
        {
            map.Dispose();
            dense.Dispose();
        }
    }

    [Test]
    public void EmptySetFindsNothing()
    {
        Fill(System.Array.Empty<int2>(), out var map, out var dense);
        try
        {
            var p = FireEvent.CellCenter(Position2Int.Pack(0, 0));
            Assert.IsFalse(FireEvent.FindNearestBurningDense(dense.AsArray(), p, 8, out _, out float distance));
            Assert.AreEqual(-1f, distance);
            AssertSame(map, dense, p, 8, "empty");
        }
        finally
        {
            map.Dispose();
            dense.Dispose();
        }
    }

    [Test]
    public void OneCellOnTheRadiusIsFoundAndOneBeyondIsNot()
    {
        var p = FireEvent.CellCenter(Position2Int.Pack(0, 0));
        foreach (int cell in new[] { 6, 7 })
        {
            Fill(new[] { new int2(cell, 0) }, out var map, out var dense);
            try
            {
                bool found = FireEvent.FindNearestBurningDense(dense.AsArray(), p, 6, out _, out float distance);
                Assert.AreEqual(cell == 6, found, $"cell {cell}");
                if (found) Assert.AreEqual(6f * MapGenerator.TerrainScale, distance, 1e-4f);
                AssertSame(map, dense, p, 6, $"cell {cell}");
            }
            finally
            {
                map.Dispose();
                dense.Dispose();
            }
        }
    }

    [Test]
    public void RadiusZeroAndNegativeFindNothing()
    {
        Fill(new[] { new int2(0, 0) }, out var map, out var dense);
        try
        {
            var p = FireEvent.CellCenter(Position2Int.Pack(0, 0));
            Assert.IsFalse(FireEvent.FindNearestBurningDense(dense.AsArray(), p, 0, out _, out _));
            Assert.IsFalse(FireEvent.FindNearestBurningDense(dense.AsArray(), p, -3, out _, out _));
        }
        finally
        {
            map.Dispose();
            dense.Dispose();
        }
    }

    [Test]
    [Category("Performance")]
    public void DenseScanDoesNotAllocate()
    {
        Fill(new[] { new int2(3, 0), new int2(0, 5), new int2(-4, 2) }, out var map, out var dense);
        try
        {
            var cells = dense.AsArray();
            var p = FireEvent.CellCenter(Position2Int.Pack(0, 0));
            float sink = 0f;
            AllocationAssert.Zero(() =>
            {
                FireEvent.FindNearestBurningDense(cells, p, 12, out float2 c, out float d);
                sink += c.x + d;
            }, 200, "FireEvent.FindNearestBurningDense");
            Assert.Greater(sink, 0f);
        }
        finally
        {
            map.Dispose();
            dense.Dispose();
        }
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(49)]
    public void AgentFirePassMatchesSquareQueriesAfterSwapBack(int burning)
    {
        var oldRules = SimulationRules.IsBound ? SimulationRules.Active : null;
        var simulation = TestRules.Bind();
        var go = new GameObject("fire pass");
        var map = go.AddComponent<MapGenerator>();
        var rules = new FireRules();
        using var fire = new FireEvent(null, map, null, rules);
        var cells = new FireSnapshotCell[burning];
        float4 bounds = new float4(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
        float radius = FireMath.HeatRadius(2f, rules);
        for (int i = 0; i < burning; i++)
        {
            long key = Position2Int.Pack(8 + i % 7, 8 + i / 7);
            cells[i] = new FireSnapshotCell { Cell = key, Left = 1f, Total = 1f, Size = 2f };
            float2 at = FireEvent.CellCenter(key);
            bounds.xy = math.min(bounds.xy, at - radius);
            bounds.zw = math.max(bounds.zw, at + radius);
        }
        Assert.IsTrue(fire.ApplyChunkSnapshot(0, 1, cells, cells.Length));
        const float step = 0.5f;
        const int senseCells = 3;
        typeof(FireEvent).GetField("_heatBounds", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(fire, bounds);
        typeof(FireEvent).GetProperty(nameof(FireEvent.LastStep)).SetValue(fire, step);

        float sense = senseCells * MapGenerator.TerrainScale;
        float2 source = FireEvent.CellCenter(Position2Int.Pack(8, 8));
        float2[] points = { source + 100f, source - new float2(radius, 0), source - new float2(sense, 0),
            source - new float2(sense - 0.5f, 0), source - new float2(sense + 0.1f, 0), source - 100f, source };
        using var motion = new MotionSystem(points.Length);
        var agents = new List<EntityModel>(points.Length);
        try
        {
            for (int i = 0; i < points.Length; i++)
            {
                var body = new GameObject("fire test agent");
                body.transform.SetParent(go.transform);
                var motor = body.AddComponent<SurfaceMotor>();
                motor.BindMotion(motion);
                motor.BindSlot(i);
                motion.SetPosition(i, new float3(points[i].x, 0f, points[i].y));
                var agent = new EntityModel { ManagerIndex = i };
                var stats = new StatsComponent();
                stats.FillComponent(100f, 100f);
                typeof(EntityModel).GetProperty(nameof(EntityModel.Stats)).SetValue(agent, stats);
                typeof(EntityModel).GetProperty(nameof(EntityModel.Motor)).SetValue(agent, motor);
                agents.Add(agent);
            }

            agents[0].Dispose();
            int last = agents.Count - 1;
            motion.RemoveSwapBack(0, last);
            agents[0] = agents[last];
            agents[0].ManagerIndex = 0;
            agents.RemoveAt(last);

            float hpWhenReported = -1f;
            agents[0].OnUrgentTick += e => hpWhenReported = e.Stats.Hp;
            EntityManager.ApplyFireHeat(fire, agents, motion.Positions, senseCells);
            Assert.AreEqual(burning > 0 ? 50f : -1f, hpWhenReported);
            for (int i = 0; i < agents.Count; i++)
            {
                float2 p = motion.PositionOf(i).xz;
                bool sensed = FireEvent.FindNearestBurning(fire.Burning, p, senseCells, out float2 nearest, out float distance);
                float stress = sensed ? math.saturate(SimulationRules.Frame.FireStress * (1f - distance / sense)) : 0f;
                Assert.AreEqual(stress, agents[i].Stress, 1e-6f);
                if (stress > 0f)
                    Assert.AreEqual(nearest, typeof(EntityModel).GetField("_hazardSource", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(agents[i]));
                Assert.AreEqual(50f - step * ReferenceHeat(fire, p), agents[i].Stats.Hp, 1e-6f);
            }
        }
        finally
        {
            foreach (var agent in agents) agent.Dispose();
            UnityEngine.Object.DestroyImmediate(go);
            SimulationRules.Bind(oldRules);
            UnityEngine.Object.DestroyImmediate(simulation);
        }
    }

    private static float ReferenceHeat(FireEvent fire, float2 p)
    {
        float4 b = fire.HeatBounds;
        if (p.x < b.x || p.y < b.y || p.x > b.z || p.y > b.w) return 0f;
        var rules = fire.Rules;
        int reach = (int)math.ceil(FireMath.HeatRadius(rules.maxSize, rules) / MapGenerator.TerrainScale);
        long cell = FireEvent.CellOf(p.x, p.y);
        float best = 0f;
        for (int z = -reach; z <= reach; z++)
        for (int x = -reach; x <= reach; x++)
        {
            long key = Position2Int.Pack(Position2Int.GetX(cell) + x, Position2Int.GetY(cell) + z);
            if (fire.Burning.TryGetValue(key, out FireCell burn))
                best = math.max(best, FireMath.HeatCover(math.distance(p, FireEvent.CellCenter(key)), FireMath.HeatRadius(burn.Size, rules)));
        }
        return best * rules.damagePerSecond;
    }
}
