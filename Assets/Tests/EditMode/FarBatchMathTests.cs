using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using TheRavine.Base;
using TheRavine.Generator;
using TheRavine.Extensions;
using TheRavine.ObjectControl;
using Unity.Mathematics;
using TheRavine.Generator.EndlessGenerators;

public class FarBatchMathTests
{
    [Test]
    public void CaptureRingsExcludeNearWindowAndVisitEveryFarChunkOnce()
    {
        long center = Position2Int.Pack(-19, -3);
        int outer = ObjectInfo.MaxVisibleRings;
        var seen = new HashSet<long>();
        foreach (var chunk in FarObjectRenderer.CaptureChunks(center, outer))
        {
            Assert.IsTrue(seen.Add(chunk.key));
            Assert.Greater(chunk.ring, 0);
            Assert.AreEqual(chunk.ring, MapGenerator.SimRingOf(center, outer, chunk.key));
        }
        int side = MapGenerator.WindowSide;
        int width = (2 * outer + 1) * side;
        Assert.AreEqual(width * width - side * side, seen.Count);
    }

    [Test]
    public void PreviewMatchesDetailUpgradeWithoutMutationsOrResurrectingRemovedTrees()
    {
        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        var profile = ScriptableObject.CreateInstance<ObjectSpawnProfileSO>();
        try
        {
            info.EditorAssignId(1);
            profile.objectInfo = info;
            profile.layer = SpawnLayer.Vegetation;
            profile.mask = new DensityMaskAuthoring
            {
                heightMin = -1, heightMax = 1, tempMin = -1, tempMax = 1, moistMin = -1, moistMax = 1
            };
            var settings = new ChunkGenerationSettings
            {
                endlessFlag = new[] { true, true, true }, regions = System.Array.Empty<TerrainType>(),
                spawnProfiles = new[] { profile }
            };
            using var generator = new ChunkGenerator(settings, default, 123);
            using var chunk = new ChunkData { DetailLevel = 2 };
            long key = Position2Int.Pack(-2, 0);
            int version = chunk.Version;
            var items = new List<ObjectInstInfo>();
            var occupied = new HashSet<int>();
            generator.CaptureMissing(chunk, key, items, occupied);
            Assert.IsNotEmpty(items);
            var expected = items.ToArray();
            generator.CaptureMissing(chunk, key, items, occupied);
            Assert.AreEqual(expected.Length, items.Count);
            Assert.AreEqual(0, chunk.Objects.Length);
            Assert.AreEqual(version, chunk.Version);
            Assert.AreEqual(2, chunk.DetailLevel);
            Assert.IsFalse(chunk.NeedsSave);

            generator.RaiseDetail(chunk, key, 0);
            Assert.AreEqual(expected.Length, chunk.Objects.Length);
            var cells = new HashSet<int>();
            for (int i = 0; i < items.Count; i++)
            {
                Assert.IsTrue(cells.Add(items[i].PrimaryIdx));
                Assert.AreEqual(expected[i].Position, items[i].Position);
                Assert.AreEqual(chunk.Objects[i].Position, items[i].Position);
                Assert.AreEqual(chunk.Objects[i].PrefabID, items[i].PrefabID);
            }
            Assert.IsTrue(chunk.RemoveObject(items[0].PrimaryIdx));
            generator.CaptureMissing(chunk, key, items, occupied);
            Assert.IsEmpty(items);
        }
        finally
        {
            Object.DestroyImmediate(profile);
            Object.DestroyImmediate(info);
        }
    }

    [Test]
    public void OriginalVariantMatchesNearPlacementSeed()
    {
        var trees = ScriptableObject.CreateInstance<TreeMeshCollection>();
        var a = new Mesh();
        var b = new Mesh();
        try
        {
            trees.SetBakeResult(new[] { new TreeMeshCollection.TreeVariant { mesh = a },
                new TreeMeshCollection.TreeVariant { mesh = b } }, 1, null, null, 30f, 4);
            for (int x = -10; x <= 10; x++)
            {
                int seed = PooledObject.SeedOf(new Vector3(x, 2, 8));
                Assert.AreSame(trees.GetMesh(seed), trees.OriginalMesh(seed % trees.VariantCount));
            }
        }
        finally
        {
            Object.DestroyImmediate(a);
            Object.DestroyImmediate(b);
            Object.DestroyImmediate(trees);
        }
    }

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
            Assert.IsTrue(FarBatchMath.TryMeshRange(trees, mesh, 0, 0, 1, out start, out count));
            Assert.AreEqual(9u, start);
            Assert.AreEqual(6u, count);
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
