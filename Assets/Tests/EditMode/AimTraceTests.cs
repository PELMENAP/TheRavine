using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TheRavine.EntityControl;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using Unity.Mathematics;
using UnityEngine;

[Category("Core")]
public class AimTraceTests
{
    [Test]
    public void BuildHeightFollowsFeetAndRejectsRemoteLevels()
    {
        Assert.IsTrue(AimStand.WithinBuildHeight(29f, 32f, 3f));
        Assert.IsFalse(AimStand.WithinBuildHeight(0f, 32f, 3f));
        Assert.IsFalse(AimStand.WithinBuildHeight(32f, 0f, 3f));
        Assert.IsFalse(AimStand.WithinBuildHeight(0f, float.NaN, 3f));
    }

    private const int Block = 1;
    private const int Item = 2;
    private const float Reach = 5f;
    private const int MaxLevel = ObjectInfo.MaxLevels - 1;
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

    private GameObject _go;
    private MapGenerator _map;
    private LongDictionary<ChunkData> _chunks;
    private ChunkData _chunk;
    private long _key;
    private ObjectInfoRegistry _registry;
    private readonly List<ObjectInfo> _infos = new();
    private readonly float2 _self = new(20, 20);

    [SetUp]
    public void SetUp()
    {
        _go = new GameObject("aim trace");
        _map = _go.AddComponent<MapGenerator>();
        _map.SetTestSettings(new ChunkGenerationSettings());
        _chunks = _map.TestChunks;
        _key = Position2Int.Pack(0, 0);
        _chunk = new ChunkData();
        _chunk.DetailLevel = 0;
        _chunks[_key] = _chunk;

        ObjectInfo block = BlueprintFixtures.MakeObject(Block);
        typeof(ObjectInfo).GetField("collisionKind", Flags).SetValue(block, CollisionKind.Box);
        _registry = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        foreach (var info in new[] { block, BlueprintFixtures.MakeObject(Item) })
        {
            _infos.Add(info);
            _registry.objectInfos.Add(info);
        }
        _registry.Rebuild();
    }

    [TearDown]
    public void TearDown()
    {
        _chunks.TryRemove(_key, out _);
        _chunk.Dispose();
        Object.DestroyImmediate(_go);
        foreach (var info in _infos) BlueprintFixtures.Destroy(info);
        _infos.Clear();
        Object.DestroyImmediate(_registry);
    }

    private AimStand OnGround() => new(_self, 0f, 0f, 2f, 1f);

    private AimStand OnTower(float top) => new(_self, 0f, top, top + 2f, 1f);

    private static long Cell(int x, int z) => Position2Int.Pack(x, z);

    private void SetGround(int x, int z, float height) => _chunk.HeightRaw[MapGenerator.WorldToLocalIdxTerrain(Cell(x, z))] = height;

    private void Put(int x, int z, int level, int id) =>
        Assert.AreEqual(PlacementResult.Ok, _map.TryPlaceSnapped(Cell(x, z), _registry.Get(id), 1, level));

    private bool Trace(in AimStand stand, bool placing, Vector3 from, Vector3 to, out AimHit hit, int? raise = null)
    {
        var trace = new AimTrace
        {
            Map = _map, Registry = _registry, Stand = stand, Placeable = placing ? _registry.Get(Block) : null, Placing = placing,
            Manual = raise.HasValue, Raise = raise ?? 0, MaxLevel = MaxLevel
        };
        return trace.TryTrace(new Ray(from, to - from), Reach, out hit);
    }

    private static void AssertCell(int x, int z, in AimHit hit)
    {
        Assert.AreEqual(x, (int)math.round(hit.Point.x));
        Assert.AreEqual(z, (int)math.round(hit.Point.y));
    }

    [Test]
    public void OnATowerTheAimStopsAtTheHeightOfTheFeetOverEmptyGround()
    {
        Assert.IsTrue(Trace(OnTower(3f), true, new Vector3(20, 13, 10), new Vector3(22, 3, 20), out AimHit hit));

        AssertCell(22, 20, in hit);
        Assert.AreEqual(3, hit.Level);
    }

    [Test]
    public void OnATowerTheLevelKeepsOneHeightOverUnevenGround()
    {
        SetGround(22, 20, -2f);
        SetGround(18, 20, 2f);
        AimStand stand = OnTower(3f);
        ObjectInfo block = _registry.Get(Block);

        foreach (int x in new[] { 18, 20, 22 })
            Assert.AreEqual(3f, _map.PlacementY(Cell(x, 20), block, stand.LevelAt(_map, Cell(x, 20), block, MaxLevel)), 1e-4f, $"x {x}");
    }

    [Test]
    public void OnTheGroundTheLevelFollowsASlopeAndKeepsTheHeightPastAnEdge()
    {
        AimStand stand = OnGround();
        SetGround(22, 20, -2f);
        Assert.AreEqual(0, stand.LevelAt(_map, Cell(22, 20), null, MaxLevel));

        SetGround(22, 20, -7f);
        Assert.AreEqual(7, stand.LevelAt(_map, Cell(22, 20), null, MaxLevel));
    }

    [Test]
    public void AnItemLyingHighIsFoundAndWithoutItTheLookFallsToTheGround()
    {
        var from = new Vector3(20, 13, 10);
        var to = new Vector3(22, 3, 20);
        Put(22, 20, 3, Item);

        Assert.IsTrue(Trace(OnTower(3f), false, from, to, out AimHit hit));
        AssertCell(22, 20, in hit);
        Assert.IsTrue(hit.OnObject);
        Assert.AreEqual(3, hit.Level);

        Assert.IsTrue(_map.RemoveObject(Cell(22, 20), 3));
        Assert.IsTrue(Trace(OnTower(3f), false, from, to, out hit));
        Assert.IsFalse(hit.OnObject);
        Assert.AreEqual(0, hit.Level);
    }

    [Test]
    public void ABlockIsPutAgainstTheSideTheBodySees()
    {
        Put(22, 20, 0, Block);

        Assert.IsTrue(Trace(OnGround(), true, new Vector3(12, 5, 20), new Vector3(21.5f, 0.5f, 20), out AimHit hit));
        AssertCell(21, 20, in hit);
        Assert.IsTrue(hit.OnObject);
        Assert.AreEqual(0, hit.Level);

        Assert.IsTrue(Trace(OnGround(), true, new Vector3(31, 5, 20), new Vector3(22.5f, 0.5f, 20), out hit));
        Assert.IsFalse(hit.OnObject);
    }

    [Test]
    public void ABlockIsPutOnTopOfABlockTheBodyOverlooks()
    {
        Put(22, 20, 0, Block);

        Assert.IsTrue(Trace(OnGround(), true, new Vector3(20, 11, 10), new Vector3(22, 1, 20), out AimHit hit));
        AssertCell(22, 20, in hit);
        Assert.AreEqual(1, hit.Level);
    }

    [Test]
    public void ARoofOverTheHeadDoesNotStopTheAim()
    {
        for (int x = 19; x <= 23; x++) Put(x, 20, 3, Block);

        Assert.IsTrue(Trace(OnGround(), true, new Vector3(20.9f, 20, 20), new Vector3(21, 0, 20), out AimHit hit));
        AssertCell(21, 20, in hit);
        Assert.IsFalse(hit.OnObject);
        Assert.AreEqual(0, hit.Level);
    }

    [Test]
    public void TheWheelMovesThePlaneFromTheHeightOfTheFeet()
    {
        Assert.IsTrue(Trace(OnTower(3f), true, new Vector3(20, 11, 10), new Vector3(22, 1, 20), out AimHit hit, -2));
        AssertCell(22, 20, in hit);
        Assert.AreEqual(1, hit.Level);
    }

    [Test]
    public void ALookOutOfReachFindsNothing()
    {
        Assert.IsFalse(Trace(OnGround(), true, new Vector3(20, 10, 40), new Vector3(20, 0, 34), out _));
    }
}
