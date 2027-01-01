using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Unity.Mathematics;
using TheRavine.Generator;
using TheRavine.ObjectControl;

[Category("Assets")]
public class SolidBlockAssetTests
{
    private const string ItemPath = "Assets/Scripts/ScriptableData/Item/ItemInfo/Environment/SolidBlock.asset";
    private const string ObjectPath = "Assets/Scripts/ObjectSystem/ObjectInfo/Environment/SolidBlock.asset";
    private const string RegistryPath = "Assets/Scripts/ObjectSystem/ObjectInfoRegistry.asset";
    private const string ItemDatabasePath = "Assets/Scripts/ScriptableData/Item/BaseData.asset";
    private const string GeneratorPath = "Assets/Prefabs/MainPrefabs/World/MapGenerator.prefab";
    private const string MenuPath = "Tools/TheRavine/Development/Create Test Block";
    private const string ItemId = "SolidBlock";
    private const string ObjectFolder = "Assets/Scripts/ObjectSystem/ObjectInfo/Environment";
    private static readonly string[] BlockSizes = { "SolidBlock", "SolidBlock2x1x1", "SolidBlock2x2x2" };

    private InventoryItemInfo _item;
    private ObjectInfo _info;
    private ObjectInfoRegistry _registry;

    [OneTimeSetUp]
    public void LoadAssets()
    {
        bool missing = AssetDatabase.LoadAssetAtPath<InventoryItemInfo>(ItemPath) == null || AssetDatabase.LoadAssetAtPath<ObjectInfo>(ObjectPath) == null;
        for (int i = 0; i < BlockSizes.Length && !missing; i++)
            missing = AssetDatabase.LoadAssetAtPath<ObjectInfo>(ObjectFolder + "/" + BlockSizes[i] + ".asset") == null;
        if (missing)
            Assert.IsTrue(EditorApplication.ExecuteMenuItem(MenuPath), "menu item " + MenuPath + " not found");

        _item = AssetDatabase.LoadAssetAtPath<InventoryItemInfo>(ItemPath);
        _info = AssetDatabase.LoadAssetAtPath<ObjectInfo>(ObjectPath);
        _registry = AssetDatabase.LoadAssetAtPath<ObjectInfoRegistry>(RegistryPath);
        Assert.IsNotNull(_item, ItemPath);
        Assert.IsNotNull(_info, ObjectPath);
        Assert.IsNotNull(_registry, RegistryPath);
    }

    [Test]
    public void ItemIsPlaceable()
    {
        Assert.AreEqual(ItemId, _item.id);
        Assert.IsTrue(_item.isPlaceable);
        Assert.IsNotNull(_item.prefab);
        Assert.AreEqual(100, _item.maxItemsInInventorySlot);
    }

    [Test]
    public void ItemIsInItemDatabase()
    {
        var database = AssetDatabase.LoadAssetAtPath<DataItems>(ItemDatabasePath);
        Assert.IsNotNull(database, ItemDatabasePath);
        Assert.IsTrue(database.data.Contains(_item));
    }

    [Test]
    public void ObjectIsRegisteredWithAnId()
    {
        Assert.Greater(_info.Id, ObjectInfoRegistry.NoneId);
        Assert.Less(_info.Id, ObjectInfoRegistry.FirstReservedId);
        Assert.IsTrue(_registry.objectInfos.Contains(_info));
        Assert.AreSame(_item, _info.InventoryItemInfo);
        Assert.AreSame(_item.prefab, _info.ObjectPrefab);
        Assert.AreEqual(PlacementKind.Construction3D, _info.PlacementKind);
        Assert.AreEqual(1, _info.Levels);
        Assert.IsFalse(_info.ObjectCanBurn);
    }

    [Test]
    public void ItemPrefabResolvesToTheObject()
    {
        _registry.Rebuild();
        Assert.IsTrue(_registry.TryGetIdByPrefab(_item.prefab, out int id));
        Assert.AreEqual(_info.Id, id);
        Assert.AreSame(_info, _registry.Get(id));
    }

    [Test]
    public void CollisionIsBox()
    {
        Assert.AreEqual(CollisionKind.Box, _info.CollisionKind);
    }

    [Test]
    public void ShapeIsOneCellWideAndOneLevelHigh()
    {
        ReadGrid(out float buildStep, out float levelHeight);
        CollisionShape shape = _info.BakeCollision(buildStep, levelHeight);

        Assert.AreEqual(CollisionKind.Box, shape.Kind);
        Assert.AreEqual(0.5f * buildStep, shape.Half.x, 1e-5f);
        Assert.AreEqual(0.5f * buildStep, shape.Half.y, 1e-5f);
        Assert.AreEqual(levelHeight, shape.Height, 1e-5f);
        Assert.AreEqual(0f, shape.Bottom, 1e-5f);
        Assert.AreEqual(0f, math.length(shape.Offset), 1e-5f);
    }

    [TestCase("SolidBlock", 1, 1, 1)]
    [TestCase("SolidBlock2x1x1", 2, 1, 1)]
    [TestCase("SolidBlock2x2x2", 2, 2, 2)]
    public void ABlockIsSizedInGridStepsFootprintLevelsAndCollision(string id, int x, int y, int z)
    {
        ReadGrid(out float buildStep, out float levelHeight);
        var info = AssetDatabase.LoadAssetAtPath<ObjectInfo>(ObjectFolder + "/" + id + ".asset");
        Assert.IsNotNull(info, id);

        Assert.AreEqual(y, info.Levels, id + " levels");
        var cells = info.AdditionalOccupiedCells ?? new Vector2Int[0];
        Assert.AreEqual(x * z - 1, cells.Length, id + " footprint");
        for (int i = 0; i < x; i++)
            for (int j = 0; j < z; j++)
                if (i != 0 || j != 0) CollectionAssert.Contains(cells, new Vector2Int(i, j), id + " cell " + i + "," + j);

        CollisionShape shape = info.BakeCollision(buildStep, levelHeight);
        Assert.AreEqual(CollisionKind.Box, shape.Kind);
        Assert.AreEqual(0.5f * x * buildStep, shape.Half.x, 1e-5f);
        Assert.AreEqual(0.5f * z * buildStep, shape.Half.y, 1e-5f);
        Assert.AreEqual(y * levelHeight, shape.Height, 1e-5f);
        Assert.AreEqual(0.5f * (x - 1) * buildStep, shape.Offset.x, 1e-5f);
        Assert.AreEqual(0.5f * (z - 1) * buildStep, shape.Offset.y, 1e-5f);
        Assert.AreEqual(0f, shape.Bottom, 1e-5f);
    }

    [TestCase("Radio", 1, 1, 2)]
    [TestCase("SlotMachine", 1, 1, 2)]
    [TestCase("MarketTerminal", 2, 4, 4)]
    [TestCase("MarketCross", 4, 12, 12)]
    public void HubFixtureHasTheExpectedBlockingBody(string id, int side, int height, int levels)
    {
        ReadGrid(out float buildStep, out float levelHeight);
        var info = AssetDatabase.LoadAssetAtPath<ObjectInfo>(ObjectFolder + "/" + id + ".asset");
        Assert.IsNotNull(info, id);
        CollectionAssert.Contains(_registry.objectInfos, info);
        Assert.AreEqual(PlacementKind.Construction3D, info.PlacementKind);
        Assert.AreEqual(levels, info.Levels);
        Assert.IsNotNull(info.ObjectPrefab);
        Assert.IsTrue(TryMeasure(info.ObjectPrefab, out Bounds bounds));

        // The mast, lever, scales and guy ropes are outside the blocking body.
        float centre = (side - 1) * buildStep * 0.5f;
        var anchor = new Vector3(centre, 0f, centre);
        var size = new Vector3(side * buildStep, height * levelHeight, side * buildStep);
        var expected = new Bounds(anchor + Vector3.up * (size.y * 0.5f), size);
        Transform view = info.ObjectPrefab.transform.Find("View");
        Assert.IsNotNull(view);
        Assert.AreEqual(0f, Vector3.Distance(anchor, view.localPosition), 1e-3f, id + " anchor");
        Assert.IsTrue(bounds.Contains(expected.center), id + " body");
        AssertBox(info, expected, info.BakeCollision(buildStep, levelHeight));
    }

    [Test]
    public void SolidConstructionMeshesFillTheirBakedBoxes()
    {
        ReadGrid(out float buildStep, out float levelHeight);
        int checkedCount = 0;
        foreach (ObjectInfo info in _registry.objectInfos)
        {
            if (info == null || info.PlacementKind != PlacementKind.Construction3D || info.CollisionKind != CollisionKind.Box) continue;
            if (info.name is "Radio" or "SlotMachine" or "MarketTerminal" or "MarketCross") continue;
            Assert.IsNotNull(info.ObjectPrefab, info.name);
            Assert.IsTrue(TryMeasure(info.ObjectPrefab, out Bounds bounds), info.name);
            AssertBox(info, bounds, info.BakeCollision(buildStep, levelHeight));
            checkedCount++;
        }
        Assert.GreaterOrEqual(checkedCount, BlockSizes.Length);
    }

    private static void AssertBox(ObjectInfo info, Bounds expected, CollisionShape box)
    {
        Assert.AreEqual(CollisionKind.Box, box.Kind, info.name);
        Assert.AreEqual(expected.size.x, 2f * box.Half.x, 1e-3f, info.name + " width");
        Assert.AreEqual(expected.size.z, 2f * box.Half.y, 1e-3f, info.name + " depth");
        Assert.AreEqual(expected.size.y, box.Height, 1e-3f, info.name + " height");
        Assert.AreEqual(expected.center.x, box.Offset.x, 1e-3f, info.name + " centre x");
        Assert.AreEqual(expected.center.z, box.Offset.y, 1e-3f, info.name + " centre z");
        Assert.AreEqual(expected.min.y, box.Bottom, 1e-3f, info.name + " bottom");
    }

    private static bool TryMeasure(GameObject prefab, out Bounds bounds)
    {
        bounds = default;
        bool any = false;
        Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
        foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null) continue;
            Matrix4x4 matrix = toRoot * filter.transform.localToWorldMatrix;
            Bounds local = filter.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = local.center + Vector3.Scale(local.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                Vector3 point = matrix.MultiplyPoint3x4(corner);
                if (!any) { bounds = new Bounds(point, Vector3.zero); any = true; }
                else bounds.Encapsulate(point);
            }
        }
        return any;
    }

    private static void ReadGrid(out float buildStep, out float levelHeight)
    {
        buildStep = MapGenerator.BuildScale;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(GeneratorPath);
        Assert.IsNotNull(prefab, GeneratorPath);
        var generator = prefab.GetComponentInChildren<MapGenerator>(true);
        Assert.IsNotNull(generator);

        var so = new SerializedObject(generator);
        levelHeight = so.FindProperty("chunkGenerationSettings.levelHeight").floatValue;
        Assert.Greater(levelHeight, 0f);
    }
}
