using System.Reflection;
using NUnit.Framework;
using TheRavine.Extensions;
using TheRavine.Generator;
using UnityEngine;

public class GoodsCensusTests
{
    private const int Food = 12;
    private const int Block = 40;
    private const float Tau = 600f;

    private ChunkData _first;
    private ChunkData _second;
    private GoodsCensus _census;

    [SetUp]
    public void SetUp()
    {
        _first = new ChunkData();
        _second = new ChunkData();
        _census = new GoodsCensus(new[] { Food, Block });
        _first.Objects.Add(new ObjectInstInfo(Vector3.zero, Food, 3));
        _first.Objects.Add(new ObjectInstInfo(Vector3.zero, Block, 1));
        _first.Objects.Add(new ObjectInstInfo(Vector3.zero, 99, 5));
    }

    [TearDown]
    public void TearDown()
    {
        _first.Dispose();
        _second.Dispose();
    }

    private void Pass(double now, params ChunkData[] chunks)
    {
        _census.BeginPass();
        foreach (var chunk in chunks) _census.Count(chunk);
        _census.EndPass(now, Tau);
    }

    [Test]
    public void DensityFollowsAddedAndRemovedObjects()
    {
        Pass(0d, _first, _second);
        Assert.AreEqual(1.5f, _census.Density(0));
        Assert.AreEqual(0.5f, _census.Density(1));
        Assert.AreEqual(1.5f, _census.Average(0), "the first pass is the average");

        _second.Objects.Add(new ObjectInstInfo(Vector3.zero, Food, 5));
        Pass(1d, _first, _second);
        Assert.AreEqual(4f, _census.Density(0));
        Assert.Greater(_census.Average(0), 1.5f);
        Assert.Less(_census.Average(0), 2f, "the average is slow");

        _second.Objects.RemoveAt(0);
        Pass(2d, _first, _second);
        Assert.AreEqual(1.5f, _census.Density(0));
    }

    [Test]
    public void DensityIsPerChunkSoAChangedNumberOfChunksMovesNothing()
    {
        Pass(0d, _first);
        Assert.AreEqual(3f, _census.Density(0));

        Pass(1d, _first, _first, _first, _first);
        Assert.AreEqual(3f, _census.Density(0));
        Assert.AreEqual(3f, _census.Average(0));

        Pass(2d);
        Assert.AreEqual(3f, _census.Density(0), "a pass that saw no chunk changes nothing");
        Assert.AreEqual(2, _census.Passes);
    }

    [Test]
    public void StepsCountAFewChunksEachAndAnEvictedChunkLeavesTheCount()
    {
        var go = new GameObject("census world");
        try
        {
            var map = go.AddComponent<MapGenerator>();
            var chunks = (LongDictionary<ChunkData>)typeof(MapGenerator)
                .GetField("mapData", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(map);
            long near = Position2Int.Pack(0, 0), beside = Position2Int.Pack(1, 0);
            chunks[near] = _first;
            chunks[beside] = _second;

            _census.Step(map, 1, 0d, Tau);
            Assert.AreEqual(0, _census.Passes);
            _census.Step(map, 1, 0d, Tau);
            Assert.AreEqual(1, _census.Passes);
            Assert.AreEqual(1.5f, _census.Density(0));

            chunks.TryRemove(beside, out _);
            _census.Step(map, 4, 1d, Tau);
            Assert.AreEqual(3f, _census.Density(0));
            chunks.TryRemove(near, out _);
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
    }
}
