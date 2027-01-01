using System.Collections.Generic;
using NUnit.Framework;
using TheRavine.ObjectControl;
using UnityEngine;

[Category("Core")]
public class BlueprintInfoTests
{
    private const int Wall = 1;
    private const int Roof = 2;
    private const int Tall = 3;
    private const int Rock = 4;
    private const int Wide = 5;

    private ObjectInfoRegistry _registry;
    private readonly List<ObjectInfo> _infos = new();
    private readonly List<BlueprintInfo> _blueprints = new();

    [SetUp]
    public void SetUp()
    {
        _registry = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        Add(BlueprintFixtures.MakeObject(Wall));
        Add(BlueprintFixtures.MakeObject(Roof));
        Add(BlueprintFixtures.MakeObject(Tall, 2));
        Add(BlueprintFixtures.MakeUnplaceable(Rock));
        Add(BlueprintFixtures.MakeObject(Wide, 1, true, new[] { new Vector2Int(1, 0) }));
        _registry.Rebuild();
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var blueprint in _blueprints) Object.DestroyImmediate(blueprint);
        foreach (var info in _infos) BlueprintFixtures.Destroy(info);
        Object.DestroyImmediate(_registry);
    }

    private void Add(ObjectInfo info)
    {
        _infos.Add(info);
        _registry.objectInfos.Add(info);
    }

    private BlueprintInfo Make(int maxCells, int maxRadius, params BlueprintCell[] cells)
    {
        var blueprint = BlueprintFixtures.MakeBlueprint(7, maxCells, maxRadius, cells);
        _blueprints.Add(blueprint);
        return blueprint;
    }

    private static BlueprintCell C(int x, int y, int level, int id) => BlueprintFixtures.Cell(x, y, level, id);

    [Test]
    public void ValidShelterPasses()
    {
        var shelter = Make(16, 3,
            C(0, 0, 0, Wall), C(1, 0, 0, Wall), C(0, 1, 0, Wall), C(1, 1, 0, Wall),
            C(0, 0, 1, Roof), C(1, 0, 1, Roof), C(0, 1, 1, Roof), C(1, 1, 1, Roof));
        Assert.IsTrue(shelter.TryValidate(_registry, out BlueprintReject reason));
        Assert.AreEqual(BlueprintReject.None, reason);
    }

    [Test]
    public void MultiLevelObjectSupportsTheCellRightAboveIt()
    {
        var tower = Make(4, 2, C(0, 0, 0, Tall), C(0, 0, 2, Roof));
        Assert.IsTrue(tower.TryValidate(_registry, out _));
    }

    [Test]
    public void EmptyIsRejected()
    {
        Assert.IsFalse(Make(4, 2).TryValidate(_registry, out BlueprintReject reason));
        Assert.AreEqual(BlueprintReject.Empty, reason);
    }

    [Test]
    public void MoreCellsThanTheCapIsRejected()
    {
        var blueprint = Make(2, 3, C(0, 0, 0, Wall), C(1, 0, 0, Wall), C(2, 0, 0, Wall));
        Assert.IsFalse(blueprint.TryValidate(_registry, out BlueprintReject reason));
        Assert.AreEqual(BlueprintReject.TooManyCells, reason);
    }

    [Test]
    public void OffsetBeyondTheRadiusIsRejected()
    {
        var blueprint = Make(8, 2, C(0, 0, 0, Wall), C(0, -3, 0, Wall));
        Assert.IsFalse(blueprint.TryValidate(_registry, out BlueprintReject reason));
        Assert.AreEqual(BlueprintReject.OutOfRadius, reason);
    }

    [Test]
    public void ListedAboveItsBaseIsRejected()
    {
        var blueprint = Make(8, 2, C(0, 0, 0, Wall), C(0, 0, 1, Roof), C(1, 0, 0, Wall));
        Assert.IsFalse(blueprint.TryValidate(_registry, out BlueprintReject reason));
        Assert.AreEqual(BlueprintReject.Unordered, reason);
    }

    [Test]
    public void SameOffsetAndLevelTwiceIsRejected()
    {
        var blueprint = Make(8, 2, C(0, 0, 0, Wall), C(0, 0, 0, Roof));
        Assert.IsFalse(blueprint.TryValidate(_registry, out BlueprintReject reason));
        Assert.AreEqual(BlueprintReject.Duplicate, reason);
    }

    [Test]
    public void OverlappingSpansAreRejected()
    {
        var spans = Make(8, 2, C(0, 0, 0, Tall), C(0, 0, 1, Roof));
        Assert.IsFalse(spans.TryValidate(_registry, out BlueprintReject reason));
        Assert.AreEqual(BlueprintReject.Overlap, reason);

        var footprint = Make(8, 2, C(0, 0, 0, Wide), C(1, 0, 0, Wall));
        Assert.IsFalse(footprint.TryValidate(_registry, out reason));
        Assert.AreEqual(BlueprintReject.Overlap, reason);
    }

    [Test]
    public void UnknownObjectIsRejected()
    {
        var blueprint = Make(8, 2, C(0, 0, 0, 99));
        Assert.IsFalse(blueprint.TryValidate(_registry, out BlueprintReject reason));
        Assert.AreEqual(BlueprintReject.UnknownObject, reason);
    }

    [Test]
    public void ObjectThatCannotBePlacedIsRejected()
    {
        var blueprint = Make(8, 2, C(0, 0, 0, Rock));
        Assert.IsFalse(blueprint.TryValidate(_registry, out BlueprintReject reason));
        Assert.AreEqual(BlueprintReject.NotPlaceable, reason);
    }

    [Test]
    public void LevelAboveWhatTheObjectCanTakeIsRejected()
    {
        var top = Make(8, 2, C(0, 0, ObjectInfo.MaxLevels - 1, Tall));
        Assert.IsFalse(top.TryValidate(_registry, out BlueprintReject reason));
        Assert.AreEqual(BlueprintReject.InvalidLevel, reason);
    }

    [Test]
    public void CellAboveGroundWithoutSupportIsRejected()
    {
        var floating = Make(8, 2, C(0, 0, 1, Roof));
        Assert.IsFalse(floating.TryValidate(_registry, out BlueprintReject reason));
        Assert.AreEqual(BlueprintReject.Unsupported, reason);

        var otherOffset = Make(8, 2, C(0, 0, 0, Wall), C(1, 0, 1, Roof));
        Assert.IsFalse(otherOffset.TryValidate(_registry, out reason));
        Assert.AreEqual(BlueprintReject.Unsupported, reason);

        var gap = Make(8, 2, C(0, 0, 0, Wall), C(0, 0, 2, Roof));
        Assert.IsFalse(gap.TryValidate(_registry, out reason));
        Assert.AreEqual(BlueprintReject.Unsupported, reason);
    }

    [Test]
    public void RegistryFindsABlueprintById()
    {
        var blueprint = Make(8, 2, C(0, 0, 0, Wall));
        Assert.IsFalse(_registry.HasBlueprints);
        _registry.blueprints.Add(blueprint);
        _registry.Rebuild();
        Assert.IsTrue(_registry.HasBlueprints);
        Assert.AreSame(blueprint, _registry.GetBlueprint(7));
        Assert.IsNull(_registry.GetBlueprint(8));
        Assert.IsNull(_registry.GetBlueprint(0));
        _registry.Clear();
        Assert.IsNull(_registry.GetBlueprint(7));
    }
}
