using NUnit.Framework;
using TheRavine.Generator;
using UnityEngine;

[Category("Core")]
public class ConstructionAppearanceTests
{
    [Test]
    public void BrickUsesThreeFaceLayersAndSharesThemWithAnotherTint()
    {
        Assert.IsTrue(ConstructionAppearanceCatalog.TryFind(ConstructionAppearanceCatalog.Forms.Unit, 2, out var red));
        Assert.IsTrue(ConstructionAppearanceCatalog.TryFind(ConstructionAppearanceCatalog.Forms.Unit, 3, out var blue));
        Assert.AreNotEqual(red.top.layer, red.bottom.layer);
        Assert.AreNotEqual(red.side.layer, red.top.layer);
        Assert.AreNotEqual(red.side.layer, red.bottom.layer);
        for (int face = 0; face < 6; face++) Assert.AreEqual(red.Face(face).layer, blue.Face(face).layer);
        Assert.AreNotEqual(red.tint, blue.tint);
        Assert.IsFalse(ConstructionAppearanceCatalog.TryFind(ConstructionAppearanceCatalog.Forms.Large, 4, out _));

        var oriented = new ConstructionAppearanceCatalog.FaceStyle(3, 1);
        Assert.AreEqual(new Vector2(0.75f, 0.8f), oriented.Orient(new Vector2(0.2f, 0.75f)));
    }

    [Test]
    public void ReorderedLayersRetainThePatternForTheSameStableId()
    {
        Assert.IsTrue(ConstructionAppearanceCatalog.TryFind(ConstructionAppearanceCatalog.Forms.Unit, 2, out var original));
        string[] initial = { "stone", "paver", "underside", "brick" };
        string[] reordered = { "brick", "underside", "stone", "paver" };
        var updated = original;
        updated.top.layer = 3;
        updated.bottom.layer = 1;
        updated.side.layer = 0;

        Assert.IsTrue(ConstructionAppearanceCatalog.Find(new[] { updated }, reordered.Length,
            ConstructionAppearanceCatalog.Forms.Unit, original.id, out var resolved));
        for (int face = 0; face < 6; face++)
            Assert.AreEqual(initial[original.Face(face).layer], reordered[resolved.Face(face).layer]);
        Assert.AreEqual(original.tint, resolved.tint);
        Assert.IsFalse(ConstructionAppearanceCatalog.Find(new[] { updated, updated }, reordered.Length,
            ConstructionAppearanceCatalog.Forms.Unit, original.id, out _));
        updated.tint.a = 0;
        Assert.IsFalse(ConstructionAppearanceCatalog.Find(new[] { updated }, reordered.Length,
            ConstructionAppearanceCatalog.Forms.Unit, original.id, out _));
    }
}
