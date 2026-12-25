using System.Reflection;
using NUnit.Framework;
using TheRavine.EntityControl;
using TheRavine.Extensions;
using TheRavine.Generator;
using Unity.Mathematics;
using UnityEngine;

public class DashOnGroundTests
{
    private const float Step = 1f;

    private GameObject _go;
    private GameObject _bodyGo;
    private Rigidbody _body;
    private MapGenerator _map;
    private LongDictionary<ChunkData> _chunks;
    private ChunkData _chunk;
    private long _key;
    private SimulationRules _rules;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _go = new GameObject("ground");
        _map = _go.AddComponent<MapGenerator>();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(MapGenerator).GetField("chunkGenerationSettings", flags).SetValue(_map, new ChunkGenerationSettings());
        _chunks = (LongDictionary<ChunkData>)typeof(MapGenerator).GetField("mapData", flags).GetValue(_map);
        _key = Position2Int.Pack(0, 0);
        _chunk = new ChunkData();
        _chunks[_key] = _chunk;
        _bodyGo = new GameObject("body");
        _body = _bodyGo.AddComponent<Rigidbody>();
    }

    [TearDown]
    public void TearDown()
    {
        _chunks.TryRemove(_key, out _);
        _chunk.Dispose();
        Object.DestroyImmediate(_bodyGo);
        Object.DestroyImmediate(_go);
        TestRules.Release(_rules);
    }

    private TerrainPhysicsResolver StandOnRamp(float degrees, float x)
    {
        float rise = math.tan(math.radians(degrees)) * MapGenerator.TerrainScale;
        for (int cellZ = 0; cellZ < 16; cellZ++)
            for (int cellX = 0; cellX < 16; cellX++)
                _chunk.SetHeight(MapGenerator.CellToLocalIdxTerrain(cellX, cellZ), 100f + cellX * rise);

        _body.position = new Vector3(x, 100f + x * rise / MapGenerator.TerrainScale, 9f);
        var resolver = new TerrainPhysicsResolver(_map, _body, 1f, 0.6f, 0.4f);
        resolver.SetActive(true);
        resolver.Resolve(0d);
        Assert.IsTrue(resolver.IsGrounded);
        return resolver;
    }

    private void Move(TerrainPhysicsResolver resolver, float dx)
    {
        _body.position += new Vector3(dx, 0f, 0f);
        resolver.Resolve(0d);
    }

    [Test]
    public void AFastStepClimbsAWalkableSlopeInFull()
    {
        var resolver = StandOnRamp(55f, 9f);
        Move(resolver, Step);
        Assert.AreEqual(9f + Step, _body.position.x, 1e-3f);
        Assert.IsTrue(resolver.IsGrounded);
    }

    [Test]
    public void ASlopeTooSteepToWalkStillStops()
    {
        var resolver = StandOnRamp(0f, 9f);
        float wall = math.tan(math.radians(MapGenerator.MaxWalkableSlope + 5f)) * MapGenerator.TerrainScale;
        for (int cellZ = 0; cellZ < 16; cellZ++)
            for (int cellX = 6; cellX < 16; cellX++)
                _chunk.SetHeight(MapGenerator.CellToLocalIdxTerrain(cellX, cellZ), 100f + (cellX - 5) * wall);

        for (int i = 0; i < 4; i++) Move(resolver, Step);
        Assert.LessOrEqual(_body.position.x, 10f + 1e-3f);
    }

    [Test]
    public void ADashKeepsToTheGroundDownhill()
    {
        var resolver = StandOnRamp(30f, 15f);
        resolver.HugsGround = true;
        Move(resolver, -Step);
        Assert.IsTrue(resolver.IsGrounded);

        resolver.HugsGround = false;
        Move(resolver, -Step);
        Assert.IsFalse(resolver.IsGrounded);
    }

    [Test]
    public void TheWayIsMeasuredAlongTheGround()
    {
        var resolver = StandOnRamp(45f, 9f);
        Assert.AreEqual(math.cos(math.radians(45f)), resolver.AlongGround(new float2(1f, 0f)), 1e-3f);
        Assert.AreEqual(1f, resolver.AlongGround(new float2(0f, 1f)), 1e-3f);
    }
}
