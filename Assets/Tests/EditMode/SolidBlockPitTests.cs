using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using TheRavine.EntityControl;
using TheRavine.Generator;

[Category("Assets")]
public class SolidBlockPitTests
{
    private const string PlayerPrefabPath = "Assets/Prefabs/MainPrefabs/Player.prefab";
    private const int BlockId = 1;
    private const float CellStep = MapGenerator.BuildScale;
    private const float LevelHeight = 1f;
    private const int CellX = 5;
    private const int CellZ = 5;

    private struct SingleChunk : IObstacleLookup
    {
        public ChunkData Chunk;

        public bool TryGetObstacles(long chunkKey, out ObstacleChunk chunk)
        {
            if (chunkKey == MapGenerator.CellToChunkBuild(0, 0))
            {
                chunk = Chunk.ObstacleView();
                return true;
            }
            chunk = default;
            return false;
        }
    }

    private ChunkData _chunk;
    private NativeArray<CollisionShape> _shapes;
    private ObstacleSet _set;
    private SingleChunk _lookup;
    private ObjectInfo _blockInfo;
    private float _stepUp;
    private float _radius;
    private float _halfHeight;
    private float _jumpForce;
    private AnimationCurve _jumpCurve;

    [SetUp]
    public void SetUp()
    {
        _blockInfo = ScriptableObject.CreateInstance<ObjectInfo>();
        var so = new SerializedObject(_blockInfo);
        so.FindProperty("collisionKind").enumValueIndex = (int)CollisionKind.Box;
        so.FindProperty("collisionSteps").vector3IntValue = Vector3Int.one;
        so.ApplyModifiedPropertiesWithoutUndo();

        _chunk = new ChunkData();
        _shapes = new NativeArray<CollisionShape>(2, Allocator.Persistent);
        _shapes[BlockId] = _blockInfo.BakeCollision(CellStep, LevelHeight);
        _set = new ObstacleSet { Shapes = _shapes, MaxExtent = _shapes[BlockId].Extent };
        _lookup = new SingleChunk { Chunk = _chunk };

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        Assert.IsNotNull(prefab, PlayerPrefabPath);
        var controller = prefab.GetComponentInChildren<PlayerController>(true);
        Assert.IsNotNull(controller);
        var player = new SerializedObject(controller);
        _stepUp = player.FindProperty("maxStepHeight").floatValue;
        _radius = player.FindProperty("bodyRadius").floatValue;
        _halfHeight = player.FindProperty("characterHalfHeight").floatValue;
        _jumpForce = player.FindProperty("baseJumpForce").floatValue;
        _jumpCurve = player.FindProperty("jumpForceCurve").animationCurveValue;
    }

    [TearDown]
    public void TearDown()
    {
        _chunk.Dispose();
        _shapes.Dispose();
        Object.DestroyImmediate(_blockInfo);
    }

    private static float2 CellCentre(int cellX, int cellZ) => new float2(cellX * MapGenerator.BuildScale, cellZ * MapGenerator.BuildScale);

    private void Place(int cellX, int cellZ, int level)
    {
        float y = LevelSpace.SnapY(0f, level, LevelHeight);
        float2 at = CellCentre(cellX, cellZ);
        var info = new ObjectInstInfo(new Vector3(at.x, y, at.y), BlockId, 1);
        Assert.IsTrue(_chunk.TryAddObject(MapGenerator.CellToLocalIdxBuild(cellX, cellZ), in info, default, 1, level));
    }

    private bool Support(float2 position, float feet, out float top)
        => ObstacleQuery.Support(ref _lookup, in _set, position, _radius, feet, _stepUp, out top);

    private bool Resolve(ref float2 position, float feet)
        => ObstacleQuery.Resolve(ref _lookup, in _set, ref position, _radius, feet, feet + 2f * _halfHeight, _stepUp, out _);

    private float Apex(float charge)
    {
        float speed = _jumpForce * _jumpCurve.Evaluate(charge);
        return speed * speed / (2f * Mathf.Abs(Physics.gravity.y));
    }

    private float BestApex()
    {
        float best = 0f;
        for (int i = 0; i <= 100; i++) best = Mathf.Max(best, Apex(i / 100f));
        return best;
    }

    [Test]
    public void BlockShapeIsOneBuildStepWideAndOneLevelHigh()
    {
        CollisionShape shape = _shapes[BlockId];

        Assert.AreEqual(0.5f * CellStep, shape.Half.x, 1e-5f);
        Assert.AreEqual(0.5f * CellStep, shape.Half.y, 1e-5f);
        Assert.AreEqual(LevelHeight, shape.Height, 1e-5f);
    }

    [Test]
    public void TheBlockIsAsWideAsTheCellPitchSoNeighboursTouch()
    {
        Assert.AreEqual(MapGenerator.BuildScale, CellStep, 1e-5f);
        Assert.AreEqual(CellCentre(CellX + 1, CellZ).x - CellCentre(CellX, CellZ).x, 2f * _shapes[BlockId].Half.x, 1e-5f);
    }

    [Test]
    public void TheFirstBlockIsHigherThanTheBodyStepsWithoutAJump()
    {
        Place(CellX, CellZ, 0);
        float2 centre = CellCentre(CellX, CellZ);

        Assert.Greater(LevelHeight, _stepUp);
        Assert.IsFalse(Support(centre, 0f, out _));

        float2 pushed = centre + new float2(0.3f * CellStep, 0f);
        Assert.IsTrue(Resolve(ref pushed, 0f));
        Assert.AreEqual(centre.x + 0.5f * CellStep + _radius, pushed.x, 1e-4f);
    }

    [Test]
    public void ABodyRisenByTheBlockHeightMinusTheStepIsSupportedOnTop()
    {
        Place(CellX, CellZ, 0);
        float2 centre = CellCentre(CellX, CellZ);
        float needed = LevelHeight - _stepUp;

        Assert.IsFalse(Support(centre, needed - 0.01f, out _));
        Assert.IsTrue(Support(centre, needed + 0.01f, out float top));
        Assert.AreEqual(LevelHeight, top, 1e-5f);
    }

    [Test]
    public void ABlockCanBeClearedByAFullChargeJump()
    {
        Assert.Greater(Apex(1f), LevelHeight);
        Assert.GreaterOrEqual(BestApex(), Apex(1f));
    }

    [Test]
    public void AColumnOfBlocksTopsAtItsLevelCount([Values(1, 2, 3, 5, 8)] int count)
    {
        for (int level = 0; level < count; level++) Place(CellX, CellZ, level);

        Assert.IsTrue(Support(CellCentre(CellX, CellZ), count * LevelHeight - 0.5f, out float top));
        Assert.AreEqual(count * LevelHeight, top, 1e-4f);
        Assert.LessOrEqual(count, ObjectInfo.MaxLevels);
    }

    [Test]
    public void AStaircaseOfSingleBlocksNeedsOneJumpPerStepAndNoMore()
    {
        int depth = ObjectInfo.MaxLevels;
        Assert.Greater(depth * LevelHeight, Apex(1f));

        float feet = 0f;
        for (int step = 0; step < depth; step++)
        {
            Place(CellX + step, CellZ, step);
            float2 centre = CellCentre(CellX + step, CellZ);
            float rise = LevelHeight - _stepUp + 0.01f;

            Assert.IsFalse(Support(centre, feet, out _), "step " + step);
            Assert.IsTrue(Support(centre, feet + rise, out float top), "step " + step);
            Assert.AreEqual((step + 1) * LevelHeight, top, 1e-4f);
            Assert.Less(rise, Apex(1f));
            feet = top;
        }
        Assert.AreEqual(depth * LevelHeight, feet, 1e-4f);
    }

    [Test]
    public void ABodyOnTheSeamOfTwoNeighbouringBlocksStandsOnTheirCommonTop()
    {
        Place(CellX, CellZ, 0);
        Place(CellX + 1, CellZ, 0);
        float2 seam = (CellCentre(CellX, CellZ) + CellCentre(CellX + 1, CellZ)) * 0.5f;

        Assert.IsTrue(Support(seam, LevelHeight, out float top));
        Assert.AreEqual(LevelHeight, top, 1e-5f);
    }
}
