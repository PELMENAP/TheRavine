using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using TheRavine.EntityControl;
using TheRavine.Generator;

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
        position = default;
        return StandingObjects.Nearest(objects, Radios, Vector3.zero, ref best, ref position);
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
