using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using TheRavine.Base;
using Unity.Mathematics;
using TheRavine.Generator.EndlessGenerators;

public class FarBatchMathTests
{
    [Test]
    public void TriangleRangesStayWithinTheirOwnSubmesh()
    {
        Assert.IsTrue(FarBatchMath.ValidTriangleRange(120, 60, 150, 30));
        Assert.IsFalse(FarBatchMath.ValidTriangleRange(120, 60, 30, 30));
        Assert.IsFalse(FarBatchMath.ValidTriangleRange(120, 60, 151, 3));
        Assert.IsFalse(FarBatchMath.ValidTriangleRange(120, 60, 150, 33));
        Assert.IsFalse(FarBatchMath.ValidTriangleRange(120, 60, uint.MaxValue, 6));
    }

    [Test]
    public void NearGroupsKeepGameplayActiveAndResetPoolState()
    {
        GameObject behind = GameObject.CreatePrimitive(PrimitiveType.Cube);
        GameObject front = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var visibility = new NearObjectVisibility();
        try
        {
            behind.transform.position = Vector3.back * 20f;
            front.transform.position = Vector3.forward * 20f;
            var caster = behind.GetComponent<MeshRenderer>();
            var visible = front.GetComponent<MeshRenderer>();
            caster.shadowCastingMode = ShadowCastingMode.On;
            visible.shadowCastingMode = ShadowCastingMode.Off;
            visibility.Add(0, caster);
            visibility.Add(32, visible);
            Frustum6 f = Frustum6.FromPerspective(float3.zero, new float3(0, 0, 1),
                new float3(1, 0, 0), new float3(0, 1, 0), 60f, 1f, 0.1f, 100f);
            visibility.Apply(in f, true, null, 1f, true);
            Assert.AreEqual(1, visibility.HiddenCount);
            Assert.AreEqual(ShadowCastingMode.ShadowsOnly, caster.shadowCastingMode);
            Assert.IsFalse(visible.forceRenderingOff);
            Assert.IsTrue(behind.activeSelf && behind.GetComponent<Collider>().enabled);

            visibility.Apply(in f, true, null, 1f, false);
            Assert.IsTrue(caster.forceRenderingOff);
            Assert.AreEqual(ShadowCastingMode.On, caster.shadowCastingMode);
            visibility.Apply(in f, false, null, 1f, true);
            Assert.IsFalse(caster.forceRenderingOff);
            visibility.Apply(in f, true, null, 1f, true);
            visibility.Clear();
            Assert.AreEqual(ShadowCastingMode.On, caster.shadowCastingMode);
            Assert.AreEqual(0, visibility.Count);
        }
        finally
        {
            Object.DestroyImmediate(behind);
            Object.DestroyImmediate(front);
        }
    }

    [Test]
    public void NativeLodOffsetsAreRelativeToTheLeafSubmesh()
    {
        var mesh = new Mesh();
        var trees = ScriptableObject.CreateInstance<TreeMeshCollection>();
        try
        {
            mesh.vertices = new[] { Vector3.zero, Vector3.up, Vector3.right };
            mesh.subMeshCount = 2;
            for (int sub = 0; sub < 2; sub++)
                mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 1, 0, 1, 2 }, sub);
            mesh.lodCount = 2;
            for (int sub = 0; sub < 2; sub++)
            {
                mesh.SetLod(sub, 0, new MeshLodRange(0, 6));
                mesh.SetLod(sub, 1, new MeshLodRange(6, 3));
            }
            trees.SetBakeResult(new[] { new TreeMeshCollection.TreeVariant { mesh = mesh } },
                2, null, null, 30f, 4);
            Assert.IsTrue(FarBatchMath.TryMeshRange(trees, mesh, 0, 1, 1, out uint start, out uint count));
            Assert.AreEqual(15u, start);
            Assert.AreEqual(3u, count);
            Assert.IsFalse(FarBatchMath.TryMeshRange(trees, mesh, 0, 2, 1, out _, out _));
        }
        finally
        {
            Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(trees);
        }
    }

    private static readonly float2 Center = new float2(100f, 100f);
    private const float DistanceSq = 50f * 50f;

    [Test]
    public void SingleStrideIgnoresDistance()
    {
        int near = FarBatchMath.BatchIndex(5, 2, 3, 1, 1, new float2(100f, 100f), Center, DistanceSq);
        int far = FarBatchMath.BatchIndex(5, 2, 3, 1, 1, new float2(9000f, 100f), Center, DistanceSq);

        Assert.AreEqual(12, near);
        Assert.AreEqual(12, far);
    }

    [Test]
    public void DoubleStrideSplitsByDistance()
    {
        int near = FarBatchMath.BatchIndex(5, 2, 3, 1, 2, new float2(120f, 100f), Center, DistanceSq);
        int far = FarBatchMath.BatchIndex(5, 2, 3, 1, 2, new float2(200f, 100f), Center, DistanceSq);

        Assert.AreEqual(19, near);
        Assert.AreEqual(20, far);
    }

    [Test]
    public void InstanceExactlyAtTheDistanceStillCasts()
    {
        int index = FarBatchMath.BatchIndex(0, 0, 1, 0, 2, new float2(150f, 100f), Center, DistanceSq);

        Assert.AreEqual(0, index);
    }

    [Test]
    public void TheShadowOnlyBatchTakesOnlyCastersWithinTheDistance()
    {
        const int stride = FarBatchMath.CasterStride;
        Assert.AreEqual(5 + (2 * 3 + 1) * stride + FarBatchMath.ShadowOnlyPass,
            FarBatchMath.ShadowOnlyBatchIndex(5, 2, 3, 1, stride, Center, Center, DistanceSq));
        Assert.AreEqual(-1, FarBatchMath.ShadowOnlyBatchIndex(5, 2, 3, 1, stride, new float2(200f, 100f), Center, DistanceSq));
        Assert.AreEqual(-1, FarBatchMath.ShadowOnlyBatchIndex(5, 2, 3, 1, 1, Center, Center, DistanceSq));
    }

    [Test]
    public void EveryVariantSlotAndSideGetsItsOwnBatch()
    {
        var seen = new HashSet<int>();
        for (int v = 0; v < 3; v++)
        for (int s = 0; s < 3; s++)
        {
            seen.Add(FarBatchMath.BatchIndex(7, v, 3, s, 2, Center, Center, DistanceSq));
            seen.Add(FarBatchMath.BatchIndex(7, v, 3, s, 2, new float2(1000f, 1000f), Center, DistanceSq));
        }

        Assert.AreEqual(18, seen.Count);
        foreach (int index in seen)
            Assert.That(index, Is.InRange(7, 24));
    }
}
