using NUnit.Framework;
using UnityEngine;

[Category("Core")]
public class ObjectGrowthMathTests
{
    private static void AssertVector(Vector3 expected, Vector3 actual)
    {
        Assert.AreEqual(expected.x, actual.x, 1e-4f);
        Assert.AreEqual(expected.y, actual.y, 1e-4f);
        Assert.AreEqual(expected.z, actual.z, 1e-4f);
    }

    [Test]
    public void TreeTargetUsesPlacementSeedWithoutReplacingTheCurrentMesh()
    {
        var go = new GameObject("growth");
        var collection = ScriptableObject.CreateInstance<TreeMeshCollection>();
        var a = new Mesh { bounds = new Bounds(Vector3.zero, new Vector3(1, 2, 1)) };
        var b = new Mesh { bounds = new Bounds(Vector3.zero, new Vector3(3, 5, 2)) };
        try
        {
            collection.SetBakeResult(new[] { new TreeMeshCollection.TreeVariant { mesh = a },
                new TreeMeshCollection.TreeVariant { mesh = b } }, 1, null, null, 0f, 1);
            var filter = go.AddComponent<MeshFilter>();
            var tree = go.AddComponent<RuntimeTreePlacer>();
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance;
            typeof(RuntimeTreePlacer).GetField("_collection", flags).SetValue(tree, collection);
            typeof(RuntimeTreePlacer).GetField("_filter", flags).SetValue(tree, filter);
            tree.Place(0);
            go.transform.localScale = Vector3.one * 0.1f;
            go.transform.rotation = Quaternion.Euler(0, 31, 0);
            AssertVector(a.bounds.size, tree.SizeAtBase(Vector3.one, 0, true));
            AssertVector(b.bounds.size, tree.SizeAtBase(Vector3.one, 1, false));
            Assert.AreSame(a, filter.sharedMesh);
            tree.Place(1);
            Assert.AreSame(b, filter.sharedMesh);
        }
        finally
        {
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(a);
            Object.DestroyImmediate(b);
            Object.DestroyImmediate(collection);
        }
    }

    [Test]
    public void LocalMeasurementsFollowVariantAndChildAxes()
    {
        Matrix4x4 local = Matrix4x4.Scale(new Vector3(2f, 1f, 1f)) * Matrix4x4.Rotate(Quaternion.Euler(0, 90, 0));
        AssertVector(new Vector3(6, 4, 1), ObjectGrowthMath.LocalSize(new Vector3(1, 4, 3), local));
        AssertVector(new Vector3(2, 8, 3), ObjectGrowthMath.LocalSize(new Vector3(3, 8, 1), local));
    }

    [Test]
    public void MeasuredSizesGiveAPerAxisRatio()
    {
        Vector3 ratio = ObjectGrowthMath.Resolve(new Vector3(1f, 2f, 1f), new Vector3(2f, 6f, 4f), 1f, 1f);

        AssertVector(new Vector3(2f, 3f, 4f), ratio);
    }

    [Test]
    public void MissingSizesFallBackToTheHeightRatio()
    {
        Vector3 ratio = ObjectGrowthMath.Resolve(Vector3.zero, new Vector3(2f, 6f, 4f), 2f, 6f);

        AssertVector(Vector3.one * 3f, ratio);
    }

    [Test]
    public void NothingMeasurableGivesUnitRatio()
    {
        AssertVector(Vector3.one, ObjectGrowthMath.Resolve(Vector3.zero, Vector3.zero, 0f, 3f));
        AssertVector(Vector3.one, ObjectGrowthMath.Resolve(Vector3.zero, Vector3.zero, 2f, 0f));
    }

    [Test]
    public void ZeroOnOneAxisRejectsTheMeasurement()
    {
        Vector3 ratio = ObjectGrowthMath.Resolve(new Vector3(1f, 0f, 1f), new Vector3(2f, 2f, 2f), 1f, 2f);

        AssertVector(Vector3.one * 2f, ratio);
    }

    [Test]
    public void RatioIsClamped()
    {
        Vector3 huge = ObjectGrowthMath.Resolve(new Vector3(0.01f, 0.01f, 0.01f), new Vector3(100f, 100f, 100f), 1f, 1f);
        Vector3 tiny = ObjectGrowthMath.Resolve(new Vector3(100f, 100f, 100f), new Vector3(0.01f, 0.01f, 0.01f), 1f, 1f);

        AssertVector(Vector3.one * ObjectGrowthMath.MaxRatio, huge);
        AssertVector(Vector3.one * ObjectGrowthMath.MinRatio, tiny);
    }

    [Test]
    public void SizeAtBaseUndoesTheCurrentScale()
    {
        Vector3 size = ObjectGrowthMath.SizeAtBase(new Vector3(1f, 2f, 3f), new Vector3(0.5f, 0.5f, 0.5f), Vector3.one);

        AssertVector(new Vector3(2f, 4f, 6f), size);
    }

    [Test]
    public void SizeAtBaseIgnoresAZeroScale()
    {
        Vector3 size = ObjectGrowthMath.SizeAtBase(new Vector3(1f, 2f, 3f), Vector3.zero, Vector3.one);

        AssertVector(new Vector3(1f, 2f, 3f), size);
    }

    [Test]
    public void FractionScalesTheRatioButNeverShrinks()
    {
        AssertVector(new Vector3(1.6f, 2.4f, 1f), ObjectGrowthMath.ApplyFraction(new Vector3(2f, 3f, 0.5f), 0.8f));
        AssertVector(new Vector3(2f, 3f, 1f), ObjectGrowthMath.ApplyFraction(new Vector3(2f, 3f, 0.5f), 1f));
    }

    [Test]
    public void ScaleRunsFromBaseToBaseTimesRatio()
    {
        var baseScale = new Vector3(1f, 2f, 1f);
        var ratio = new Vector3(3f, 2f, 1f);

        AssertVector(baseScale, ObjectGrowthMath.ScaleAt(baseScale, ratio, 0f));
        AssertVector(new Vector3(3f, 4f, 1f), ObjectGrowthMath.ScaleAt(baseScale, ratio, 1f));
        AssertVector(new Vector3(2f, 3f, 1f), ObjectGrowthMath.ScaleAt(baseScale, ratio, 0.5f));
    }
}
