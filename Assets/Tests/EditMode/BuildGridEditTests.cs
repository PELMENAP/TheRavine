using System.Collections.Generic;
using NUnit.Framework;
using TheRavine.EntityControl;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using Unity.Mathematics;
using UnityEngine;

[Category("Core")]
public class BuildGridEditTests
{
    private const int Block = 1;
    private const int Tree = 2;
    private const float Hysteresis = 0.15f;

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
        _go = new GameObject("build grid edits");
        _map = _go.AddComponent<MapGenerator>();
        _map.SetTestSettings(new ChunkGenerationSettings());
        _chunks = _map.TestChunks;
        _key = Position2Int.Pack(0, 0);
        _chunk = new ChunkData();
        _chunk.DetailLevel = 0;
        _chunks[_key] = _chunk;
        _registry = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        foreach (var info in new[] { BlueprintFixtures.MakeObject(Block), BlueprintFixtures.MakeObject(Tree, 1, true, null, false) })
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

    private WorldEditResult Place(long pos, int id, out PlacementResult placement) =>
        WorldEdits.TryPlace(_map, _registry, _self, 100f, pos, 0, id, 1, 1, true, out placement);

    private int Occupied()
    {
        int n = 0;
        for (int i = 0; i < ChunkData.BuildCells; i++) if (_chunk.Occupancy[i] != 0) n++;
        return n;
    }

    [Test]
    public void CosmeticEditsReplicateAndRejectInvalidRequestsWithoutChangingRows()
    {
        BlueprintFixtures.EnableConstructionAppearance(_registry.Get(Block));
        long position = Position2Int.Pack(20, 20);
        int start = _chunk.Version;

        Assert.AreEqual(WorldEditResult.InvalidAppearance, WorldEdits.TryPlace(_map, _registry, _self, 100f,
            position, 0, Block, 1, 1, true, out _, ushort.MaxValue));
        Assert.AreEqual(WorldEditResult.InvalidAppearance, WorldEdits.TryPlace(_map, _registry, _self, 100f,
            position, 0, Tree, 1, 1, true, out _, 2));
        Assert.AreEqual(start, _chunk.Version);
        Assert.AreEqual(0, _chunk.Objects.Length);

        Assert.AreEqual(WorldEditResult.Ok, WorldEdits.TryPlace(_map, _registry, _self, 100f,
            position, 0, Block, 1, 1, true, out _, 2));
        using var connectedClient = new ChunkData();
        using var lateClient = new ChunkData();
        Assert.IsTrue(ChunkSnapshotCodec.TryApply(connectedClient, ChunkSnapshotCodec.Capture(_chunk)));
        Assert.AreEqual(2, connectedClient.Objects[0].AppearanceId);

        int beforePaint = _chunk.Version;
        Assert.AreEqual(WorldEditResult.InvalidAppearance,
            WorldEdits.TryRepaint(_map, _registry, _self, 100f, position, 0, ushort.MaxValue, true));
        Assert.AreEqual(WorldEditResult.Refused,
            WorldEdits.TryRepaint(_map, _registry, _self + 200f, 10f, position, 0, 3, true));
        Assert.AreEqual(beforePaint, _chunk.Version);
        Assert.AreEqual(2, _chunk.Objects[0].AppearanceId);

        Assert.AreEqual(WorldEditResult.Ok, WorldEdits.TryRepaint(_map, _registry, _self, 100f, position, 0, 3, true));
        Assert.AreEqual(beforePaint + 1, _chunk.Version);
        Assert.IsTrue(_chunk.NeedsSave);
        Assert.AreEqual(1, Occupied());
        Assert.IsTrue(ChunkSnapshotCodec.TryApply(connectedClient, ChunkSnapshotCodec.Capture(_chunk, includeHeights: false)));
        Assert.IsTrue(ChunkSnapshotCodec.TryApply(lateClient, ChunkSnapshotCodec.Capture(_chunk)));
        Assert.AreEqual(3, _chunk.Objects[0].AppearanceId);
        Assert.AreEqual(3, connectedClient.Objects[0].AppearanceId);
        Assert.AreEqual(3, lateClient.Objects[0].AppearanceId);
        Assert.AreEqual(_chunk.Objects[0].PrefabID, lateClient.Objects[0].PrefabID);
        Assert.AreEqual(_chunk.Objects[0].Position, lateClient.Objects[0].Position);
    }

    [Test]
    public void AimSnapsToWholeWorldUnitsOnTheBuildGrid()
    {
        Assert.AreEqual(Position2Int.Pack(10, 5), AimSnap.Resolve(new float2(10.7f, 5.2f), AimSnap.NoCell, Hysteresis));
        Assert.AreEqual(Position2Int.Pack(-1, -1), AimSnap.Resolve(new float2(-0.3f, -0.3f), AimSnap.NoCell, Hysteresis));
    }

    [Test]
    public void AimSnapsToTheTerrainCellAnchorForATerrainAlignedObject()
    {
        Assert.AreEqual(Position2Int.Pack(10, 4), AimSnap.Resolve(new float2(10.7f, 5.2f), AimSnap.NoCell, Hysteresis, true));
        Assert.AreEqual(Position2Int.Pack(-2, -2), AimSnap.Resolve(new float2(-0.3f, -0.3f), AimSnap.NoCell, Hysteresis, true));
    }

    [Test]
    public void AimKeepsTheCellInsideTheHysteresisMarginOfBothGrids()
    {
        long build = Position2Int.Pack(10, 5);
        Assert.AreEqual(build, AimSnap.Resolve(new float2(11.2f, 5.5f), build, Hysteresis));
        Assert.AreEqual(Position2Int.Pack(11, 5), AimSnap.Resolve(new float2(11.4f, 5.5f), build, Hysteresis));

        long terrain = Position2Int.Pack(10, 4);
        Assert.AreEqual(terrain, AimSnap.Resolve(new float2(11.8f, 5.2f), terrain, Hysteresis, true));
        Assert.AreEqual(Position2Int.Pack(12, 4), AimSnap.Resolve(new float2(12.4f, 5.2f), terrain, Hysteresis, true));
    }

    [Test]
    public void OnlyANaturalObjectAimsOnTheTerrainGrid()
    {
        Assert.IsFalse(AimSnap.TerrainAligned(null));
        Assert.IsFalse(AimSnap.TerrainAligned(_infos[0]));
        Assert.IsTrue(AimSnap.TerrainAligned(_infos[1]));
    }

    [Test]
    public void LevelOfInvertsSnapYAndClampsToValidLevels()
    {
        Assert.AreEqual(0, LevelSpace.LevelOf(0f, 0f, 2f, 7));
        Assert.AreEqual(1, LevelSpace.LevelOf(0f, 2f, 2f, 7));
        Assert.AreEqual(3, LevelSpace.LevelOf(0f, 5.98f, 2f, 7));
        Assert.AreEqual(0, LevelSpace.LevelOf(2.1f, 2.1f, 2f, 7));
        Assert.AreEqual(1, LevelSpace.LevelOf(2.1f, 6f, 2f, 7));
        Assert.AreEqual(7, LevelSpace.LevelOf(0f, 30f, 2f, 7));
    }

    [Test]
    public void ABlockCanBePlacedOnEveryBuildCellOfATerrainCell()
    {
        for (int dz = 0; dz < MapGenerator.BuildSub; dz++)
        for (int dx = 0; dx < MapGenerator.BuildSub; dx++)
        {
            Assert.AreEqual(WorldEditResult.Ok, Place(Position2Int.Pack(20 + dx, 20 + dz), Block, out _), $"{dx},{dz}");
        }

        Assert.AreEqual(4, _chunk.Objects.Length);
        Assert.AreEqual(4, Occupied());
    }

    [Test]
    public void ANaturalObjectPlacedOnAnOddCellAnchorsToItsTerrainCellAndCoversFourBuildCells()
    {
        Assert.AreEqual(WorldEditResult.Ok, Place(Position2Int.Pack(21, 21), Tree, out PlacementResult placement));
        Assert.AreEqual(PlacementResult.Ok, placement);

        Assert.AreEqual(4, Occupied());
        Assert.AreEqual(1, _chunk.Objects.Length);
        Assert.AreEqual(MapGenerator.BuildIdx(20, 20), _chunk.Objects[0].PrimaryIdx);
        Assert.IsTrue(_map.TryGetObject(Position2Int.Pack(21, 20), out ObjectInstInfo found));
        Assert.AreEqual(Tree, found.PrefabID);
        Assert.IsFalse(_map.ContainsObject(Position2Int.Pack(22, 20)));
        Assert.IsFalse(_map.ContainsObject(Position2Int.Pack(19, 20)));
    }

    [Test]
    public void ANaturalObjectBlocksABlockOnItsOtherBuildCellsAndDryRunAgrees()
    {
        Assert.AreEqual(WorldEditResult.Ok, Place(Position2Int.Pack(20, 20), Tree, out _));

        var dry = WorldEdits.CanPlace(_map, _registry, _self, 100f, Position2Int.Pack(21, 21), 0, Block, 1, 1, out PlacementResult dryPlacement);
        var real = Place(Position2Int.Pack(21, 21), Block, out PlacementResult realPlacement);

        Assert.AreEqual(WorldEditResult.Rejected, dry);
        Assert.AreEqual(dry, real);
        Assert.AreEqual(PlacementResult.Occupied, dryPlacement);
        Assert.AreEqual(dryPlacement, realPlacement);
        Assert.AreEqual(WorldEditResult.Ok, Place(Position2Int.Pack(22, 21), Block, out _));
    }

    [Test]
    public void ABlockOnOneBuildCellBlocksANaturalObjectOfThatTerrainCell()
    {
        Assert.AreEqual(WorldEditResult.Ok, Place(Position2Int.Pack(21, 20), Block, out _));

        Assert.AreEqual(WorldEditResult.Rejected, Place(Position2Int.Pack(20, 20), Tree, out PlacementResult placement));
        Assert.AreEqual(PlacementResult.Occupied, placement);
        Assert.AreEqual(1, Occupied());
    }

    [Test]
    public void PickingUpThroughAnyCoveredBuildCellRemovesTheWholeNaturalObject()
    {
        Assert.AreEqual(WorldEditResult.Ok, Place(Position2Int.Pack(20, 20), Tree, out _));

        var result = WorldEdits.TryPickUp(_map, _registry, _self, 100f, Position2Int.Pack(21, 21), 0, true, true, out int prefab, out _);

        Assert.AreEqual(WorldEditResult.Ok, result);
        Assert.AreEqual(Tree, prefab);
        Assert.AreEqual(0, Occupied());
        Assert.AreEqual(0, _chunk.Objects.Length);
    }

    [Test]
    public void BlueprintOffsetsAreBuildCells()
    {
        long anchor = Position2Int.Pack(20, 20);

        Assert.AreEqual(Position2Int.Pack(22, 19), WorldEdits.BlueprintCellPos(anchor, new Vector2Int(2, -1)));
    }

    [Test]
    public void ReachIsMeasuredInWorldUnitsFromThePlayerToTheBuildCell()
    {
        Assert.IsTrue(WorldEdits.InReach(_self, Position2Int.Pack(23, 20), 3.01f));
        Assert.IsFalse(WorldEdits.InReach(_self, Position2Int.Pack(23, 20), 2.99f));
        Assert.AreEqual(WorldEditResult.Refused, WorldEdits.TryPlace(_map, _registry, _self, 2.99f, Position2Int.Pack(23, 20), 0, Block, 1, 1, true, out _));
        Assert.AreEqual(WorldEditResult.Ok, WorldEdits.TryPlace(_map, _registry, _self, 3.01f, Position2Int.Pack(23, 20), 0, Block, 1, 1, true, out _));
    }
}
