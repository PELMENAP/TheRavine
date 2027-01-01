using System;
using NUnit.Framework;
using UnityEngine;
using TheRavine.Extensions;
using TheRavine.Generator;

[Category("Core")]
public class FootprintTests
{
    private static readonly Vector2Int[] Offsets = { new(1, 0), new(0, 1), new(-1, -1) };
    private static readonly Vector2Int[] Buffer = new Vector2Int[ObjectInstInfo.MaxSecondary];

    private static ObjectInfo Make(bool buildGrid, Vector2Int[] extra = null) =>
        BlueprintFixtures.MakeObject(1, 1, true, extra, buildGrid);

    [Test]
    public void BuildGridOffsetsAreBuildCellsScaledFromOrigin()
    {
        var origin = new Vector2Int(10, 20);
        Span<Vector2Int> cells = stackalloc Vector2Int[ObjectInstInfo.MaxSecondary];

        int count = Footprint.Resolve(Offsets, true, origin, cells);

        Assert.AreEqual(3, count);
        Assert.AreEqual(new Vector2Int(10 + MapGenerator.BuildScale, 20), cells[0]);
        Assert.AreEqual(new Vector2Int(10, 20 + MapGenerator.BuildScale), cells[1]);
        Assert.AreEqual(new Vector2Int(10 - MapGenerator.BuildScale, 20 - MapGenerator.BuildScale), cells[2]);
    }

    [Test]
    public void BuildGridResolveReportsOverflowWithoutWriting()
    {
        Span<Vector2Int> cells = stackalloc Vector2Int[2];

        int count = Footprint.Resolve(Offsets, true, Vector2Int.zero, cells);

        Assert.AreEqual(3, count);
        Assert.AreEqual(Vector2Int.zero, cells[0]);
        Assert.AreEqual(Vector2Int.zero, cells[1]);
    }

    [Test]
    public void NaturalObjectWithoutOffsetsCoversTheOtherThreeBuildCellsOfItsTerrainCell()
    {
        Span<Vector2Int> cells = stackalloc Vector2Int[ObjectInstInfo.MaxSecondary];

        int count = Footprint.Resolve(default, false, new Vector2Int(10, 20), cells);

        Assert.AreEqual(Footprint.NaturalCellCount - 1, count);
        CollectionAssert.AreEquivalent(
            new[] { new Vector2Int(11, 20), new Vector2Int(10, 21), new Vector2Int(11, 21) },
            cells[..count].ToArray());
    }

    [Test]
    public void NaturalObjectSnapsAnOddOriginToTheTerrainCellAnchor()
    {
        Span<Vector2Int> cells = stackalloc Vector2Int[ObjectInstInfo.MaxSecondary];

        int count = Footprint.Resolve(default, false, new Vector2Int(11, 21), cells);

        Assert.AreEqual(3, count);
        CollectionAssert.AreEquivalent(
            new[] { new Vector2Int(11, 20), new Vector2Int(10, 21), new Vector2Int(11, 21) },
            cells[..count].ToArray());
    }

    [Test]
    public void NaturalOffsetsAreTerrainCellsAndExpandToTheirBuildCells()
    {
        Span<Vector2Int> cells = stackalloc Vector2Int[ObjectInstInfo.MaxSecondary];
        var offsets = new[] { new Vector2Int(1, 0) };

        int count = Footprint.Resolve(offsets, false, new Vector2Int(10, 20), cells);

        Assert.AreEqual(7, count);
        int step = MapGenerator.TerrainScale;
        CollectionAssert.AreEquivalent(
            new[]
            {
                new Vector2Int(11, 20), new Vector2Int(10, 21), new Vector2Int(11, 21),
                new Vector2Int(10 + step, 20), new Vector2Int(11 + step, 20), new Vector2Int(10 + step, 21), new Vector2Int(11 + step, 21)
            },
            cells[..count].ToArray());
    }

    [Test]
    public void NaturalResolveReportsOverflowWithoutWriting()
    {
        Span<Vector2Int> cells = stackalloc Vector2Int[ObjectInstInfo.MaxSecondary];
        var offsets = new[] { new Vector2Int(1, 0), new Vector2Int(0, 1) };

        int count = Footprint.Resolve(offsets, false, Vector2Int.zero, cells);

        Assert.AreEqual(11, count);
        Assert.AreEqual(Vector2Int.zero, cells[0]);
    }

    [Test]
    public void CountMatchesResolveForBothKinds()
    {
        ObjectInfo natural = Make(false, new[] { new Vector2Int(1, 0) });
        ObjectInfo block = Make(true, new[] { new Vector2Int(1, 0), new Vector2Int(0, 1) });
        try
        {
            Span<Vector2Int> cells = stackalloc Vector2Int[ObjectInstInfo.MaxSecondary];
            Assert.AreEqual(Footprint.Resolve(natural, Vector2Int.zero, cells), Footprint.Count(natural));
            Assert.AreEqual(Footprint.Resolve(block, Vector2Int.zero, cells), Footprint.Count(block));
            Assert.AreEqual(2, Footprint.Count(block));
        }
        finally
        {
            BlueprintFixtures.Destroy(natural);
            BlueprintFixtures.Destroy(block);
        }
    }

    [Test]
    public void AnchorSnapsOnlyTheNaturalKind()
    {
        ObjectInfo natural = Make(false);
        ObjectInfo block = Make(true);
        try
        {
            long odd = Position2Int.Pack(11, -3);
            Assert.AreEqual(Position2Int.Pack(10, -4), Footprint.Anchor(natural, odd));
            Assert.AreEqual(odd, Footprint.Anchor(block, odd));
            Assert.AreEqual(Position2Int.Pack(10, -4), Footprint.Anchor((ObjectInfo)null, odd));
        }
        finally
        {
            BlueprintFixtures.Destroy(natural);
            BlueprintFixtures.Destroy(block);
        }
    }

    [Test]
    public void ObjectWithoutFootprintResolvesToItsOwnTerrainCellOnlyWhenNatural()
    {
        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        try
        {
            Span<Vector2Int> cells = stackalloc Vector2Int[ObjectInstInfo.MaxSecondary];
            Assert.AreEqual(Footprint.NaturalCellCount - 1, Footprint.Resolve(info, new Vector2Int(4, 4), cells));
            Assert.AreEqual(0, Footprint.Resolve((ObjectInfo)null, new Vector2Int(4, 4), cells));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(info);
        }
    }

    [Test]
    [Category("Performance")]
    public void ResolveDoesNotAllocate()
    {
        AllocationAssert.Zero(() => Footprint.Resolve(Offsets, true, new Vector2Int(3, 7), Buffer), 1000, "Footprint.Resolve build");
        AllocationAssert.Zero(() => Footprint.Resolve(default, false, new Vector2Int(3, 7), Buffer), 1000, "Footprint.Resolve natural");
    }
}
