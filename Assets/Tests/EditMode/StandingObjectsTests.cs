using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using TheRavine.EntityControl;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;

public class StandingObjectsTests
{
    private const int Radio = 7;
    private const int Stone = 8;

    private static readonly List<int> Radios = new() { Radio };

    private static bool Find(float radius, out Vector3 position, params ObjectInstInfo[] standing)
    {
        using var objects = new NativeList<ObjectInstInfo>(8, Allocator.Temp);
        foreach (ObjectInstInfo inst in standing) objects.Add(inst);
        float best = radius * radius;
        ObjectInstInfo nearest = default;
        bool found = StandingObjects.Nearest(objects, Radios, Vector3.zero, ref best, ref nearest);
        position = nearest.Position;
        return found;
    }

    [Test]
    public void TheNearestOneOfTheKindIsFound()
    {
        Assert.IsTrue(Find(10f, out Vector3 at,
            new ObjectInstInfo(new Vector3(6f, 0f, 0f), Radio, 1),
            new ObjectInstInfo(new Vector3(0f, 0f, 3f), Radio, 1),
            new ObjectInstInfo(new Vector3(1f, 0f, 0f), Stone, 1)));
        Assert.AreEqual(3f, at.z);
    }

    [Test]
    public void OneOutOfTheRadiusOrGoneIsNotFound()
    {
        Assert.IsFalse(Find(5f, out _, new ObjectInstInfo(new Vector3(6f, 0f, 0f), Radio, 1)), "out of the radius");
        Assert.IsFalse(Find(5f, out _, new ObjectInstInfo(new Vector3(1f, 0f, 0f), Radio, 0)), "nothing left of it");
        Assert.IsFalse(Find(5f, out _), "nothing stands");
    }

    // One search for every kind: a radio nearer than the machine is passed over, and the answer names the machine as the server looks it up.
    [Test]
    public void TheSearchForAMachineNamesTheCellAndTheLevelOfTheNearestOne()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        const ushort machineId = 9;
        ObjectInfo radio = BlueprintFixtures.MakeObject(Radio), machine = BlueprintFixtures.MakeObject(machineId);
        typeof(ObjectInfo).GetField("isRadio", flags).SetValue(radio, true);
        typeof(ObjectInfo).GetField("isSlotMachine", flags).SetValue(machine, true);
        var registry = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        registry.objectInfos.Add(radio);
        registry.objectInfos.Add(machine);
        registry.Rebuild();

        var go = new GameObject("standing world");
        var map = go.AddComponent<MapGenerator>();
        var chunks = (LongDictionary<ChunkData>)typeof(MapGenerator).GetField("mapData", flags).GetValue(map);
        long key = Position2Int.Pack(0, 0);
        var chunk = new ChunkData();
        chunks[key] = chunk;
        try
        {
            Put(Radio, 11, 10, 0, 1);
            Put(machineId, 14, 10, 2, 1);
            Put(machineId, 18, 10, 0, 1);
            Put(machineId, 12, 10, 0, 0);

            var from = new Vector3(10f, 0f, 10f);
            var machines = new StandingObjects(static info => info.IsSlotMachine);
            Assert.IsTrue(machines.TryFindNearest(map, registry, from, 20f, out long cell, out ObjectInstInfo nearest));
            Assert.AreEqual(Position2Int.Pack(14, 10), cell);
            Assert.AreEqual(2, nearest.BaseLevel);
            Assert.IsTrue(map.TryGetObject(cell, nearest.BaseLevel, out ObjectInstInfo named));
            Assert.AreEqual(machineId, named.PrefabID);

            Assert.IsFalse(machines.TryFindNearest(map, registry, from, 3f, out _), "the one within the radius is gone");
            Assert.IsTrue(new StandingObjects(static info => info.IsRadio).TryFindNearest(map, registry, from, 3f, out Vector3 at));
            Assert.AreEqual(11f, at.x);
        }
        finally
        {
            chunks.TryRemove(key, out _);
            chunk.Dispose();
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(registry);
            BlueprintFixtures.Destroy(radio);
            BlueprintFixtures.Destroy(machine);
        }

        void Put(int id, int x, int z, int level, int amount)
            => Assert.IsTrue(chunk.TryAddObject(MapGenerator.WorldToLocalIdxBuild(Position2Int.Pack(x, z)), new ObjectInstInfo(new Vector3(x, level, z), id, amount), default, 1, level));
    }

    [Test]
    public void WithoutAMapThereIsNoTerminal()
    {
        SimulationRules rules = TestRules.Bind();
        try
        {
            Assert.IsFalse(MarketTerminals.IsNear(null, null, Vector3.zero, rules));
        }
        finally
        {
            TestRules.Release(rules);
        }
    }
}
