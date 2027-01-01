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

[Category("Core")]
public class FarBatchMathTests
{
    [Test]
    public void CaptureStampClassifiesIdentityDetailHeightAndStackIndependently()
    {
        using var a = new ChunkData { DetailLevel = 1 };
        using var b = new ChunkData { DetailLevel = 1 };
        Assert.IsTrue(a.TryAddObject(12, new ObjectInstInfo(Vector3.one, 4, 1)));
        var initial = new CaptureStamp(a);
        Assert.AreEqual(CaptureChange.Disappeared, initial.Compare(new CaptureStamp(null)));
        Assert.AreEqual(CaptureChange.Replaced, initial.Compare(new CaptureStamp(b)));
        Assert.IsTrue(a.TryAddObjectAmount(12, 4, 1, 10, out _));
        Assert.AreEqual(CaptureChange.AmountOnly, initial.Compare(new CaptureStamp(a)));
        a.DetailLevel = 0;
        Assert.AreEqual(CaptureChange.Detail, initial.Compare(new CaptureStamp(a)));
        var detail = new CaptureStamp(a);
        a.CommitErosion(2);
        Assert.AreEqual(CaptureChange.Terrain, detail.Compare(new CaptureStamp(a)));
        var terrain = new CaptureStamp(a);
        a.ResetForReuse();
        a.DetailLevel = 0;
        Assert.AreEqual(CaptureChange.Recycled, terrain.Compare(new CaptureStamp(a)));
    }

    [TestCase(0, "build")]
    [TestCase(25, "build")]
    [TestCase(25, "settling")]
    public void WholeSnapshotRejectsVisibleRemovalsOnEitherSideOfCursor(int affected, string stage)
    {
        var go = new GameObject("capture validation");
        var map = go.AddComponent<MapGenerator>();
        var loaded = map.TestChunks;
        using var snapshot = new OriginalCaptureSnapshot();
        var tree = new ObjectInstInfo(new Vector3(3, 5, 6), 7, 1);
        try
        {
            for (int i = 0; i < 26; i++)
            {
                long key = Position2Int.Pack(-30 + i, 8);
                var chunk = new ChunkData { DetailLevel = 1 };
                loaded[key] = chunk;
                Assert.IsTrue(chunk.TryAddObject(4, tree));
                snapshot.Add(key, 1, chunk, true, false);
            }
            bool Equivalent(OriginalCaptureSnapshot.Entry e, ChunkData data) =>
                snapshot.SameScenery(e, data, null, id => id == 7);
            long changedKey = snapshot[affected].Key;
            var live = loaded[changedKey];
            Assert.IsTrue(live.TryAddObjectAmount(4, 7, 2, 10, out _));
            Assert.IsNull(snapshot.Validate(map, 20, stage, 2, Equivalent));
            Assert.AreEqual(1, snapshot.BenignCount);
            Assert.AreEqual(1, snapshot[affected].Inputs.Objects[0].Amount);
            Assert.IsTrue(live.RemoveObject(4));
            string message = snapshot.Validate(map, 21, stage, 2, Equivalent);
            foreach (string field in new[] { "Revision", $"key {changedKey}", $"({affected - 30}, 8)",
                "ring 1", "frame 21", stage, "attempt 2", "detail 1→1", "version 2→3" })
                StringAssert.Contains(field, message);
            Assert.AreEqual(1, snapshot[affected].Inputs.Objects.Length);
            live.ResetForReuse();
            StringAssert.Contains("Recycled", snapshot.Validate(map, 22, stage, 2, Equivalent));
            Assert.AreEqual(tree.Position, snapshot[affected].Inputs.Objects[0].Position);
        }
        finally
        {
            foreach (var pair in loaded) pair.Value.Dispose();
            loaded.Clear();
            Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void HiddenPickupSwapDoesNotInvalidateUnchangedScenery()
    {
        using var data = new ChunkData { DetailLevel = 0 };
        using var snapshot = new OriginalCaptureSnapshot();
        Assert.IsTrue(data.TryAddObject(1, new ObjectInstInfo(Vector3.zero, 1, 1)));
        Assert.IsTrue(data.TryAddObject(2, new ObjectInstInfo(Vector3.left, 2, 1)));
        Assert.IsTrue(data.TryAddObject(3, new ObjectInstInfo(Vector3.right, 2, 1)));
        snapshot.Add(0, 1, data, true, false);
        Assert.IsTrue(data.RemoveObject(1));
        Assert.IsTrue(snapshot.SameScenery(snapshot[0], data, null, id => id == 2));
        Assert.IsTrue(data.RemoveObject(3));
        Assert.IsFalse(snapshot.SameScenery(snapshot[0], data, null, id => id == 2));
    }

    [Test]
    public void CaptureRetriesShareDeadlineAndReleaseEachAttemptExactlyOnce()
    {
        int releases = 0;
        using var session = new OriginalCaptureSession(30);
        session.Attach(() => releases++);
        Assert.IsTrue(session.Retry("first", 29));
        session.Attach(() => releases++);
        Assert.IsFalse(session.Retry("second", 30));
        Assert.AreEqual("first", session.FirstInvalidation);
        Assert.AreEqual(2, releases);
        Assert.IsFalse(session.Active);
        using var repeated = new OriginalCaptureSession(30);
        for (int i = 1; i <= OriginalCaptureSession.MaxAttempts; i++)
        {
            repeated.Attach(() => releases++);
            Assert.AreEqual(i < OriginalCaptureSession.MaxAttempts, repeated.Retry("changed", i));
        }
        Assert.AreEqual(2 + OriginalCaptureSession.MaxAttempts, releases);
    }

    [Test]
    public void TwoRingCaptureIsBoundedAndCancellationReleasesOwnedInputs()
    {
        using var chunk = new ChunkData { DetailLevel = 2 };
        int count = 0;
        foreach (var _ in FarObjectRenderer.CaptureChunks(0, 2)) count++;
        Assert.AreEqual(216, count);
        Assert.Less(count * OriginalCaptureSnapshot.InputBytes(2048, true), OriginalCaptureSnapshot.MaxBytes);
        for (int i = 0; i < 2; i++)
        {
            using var session = new OriginalCaptureSession(30);
            using var snapshot = new OriginalCaptureSnapshot();
            session.Attach(snapshot.Dispose);
            snapshot.Add(0, 2, chunk, true, true);
            var owned = snapshot[0].Inputs;
            Assert.IsTrue(owned.HeightRaw.IsCreated && owned.Occupancy.IsCreated);
            session.Dispose();
            session.Dispose();
            Assert.IsFalse(owned.Objects.IsCreated || owned.HeightRaw.IsCreated ||
                owned.Occupancy.IsCreated || owned.Climate.IsCreated || owned.UpperCount.IsCreated);
            Assert.Zero(snapshot.Bytes);
            Assert.IsTrue(chunk.Objects.IsCreated && chunk.HeightRaw.IsCreated);
            Assert.IsFalse(chunk.NeedsSave);
        }
    }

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
            for (int i = 0; i < items.Count; i++) Assert.AreEqual(expected[i].Position, items[i].Position);
            using var snapshot = new OriginalCaptureSnapshot();
            snapshot.Add(key, 2, chunk, true, generator.NeedsCaptureSpawn(2));
            generator.CaptureMissing(snapshot[0].Inputs, key, items, occupied);
            Assert.IsTrue(snapshot.SameScenery(snapshot[0], chunk, generator, id => id == 1));
            Assert.AreEqual(expected.Length, items.Count);
            Assert.AreEqual(0, chunk.Objects.Length);
            Assert.AreEqual(version, chunk.Version);
            Assert.AreEqual(2, chunk.DetailLevel);
            Assert.IsFalse(chunk.NeedsSave);

            // An invisible occupant blocks the first deterministic spawn, including via a secondary cell.
            int blocked = expected[0].PrimaryIdx;
            int anchor = blocked == 0 ? 1 : 0;
            Assert.IsTrue(chunk.TryAddObject(anchor, new ObjectInstInfo(Vector3.zero, 2, 1), new[] { blocked }));
            Assert.IsFalse(snapshot.SameScenery(snapshot[0], chunk, generator, id => id == 1));
            Assert.Zero(snapshot[0].Inputs.Occupancy[blocked]);
            Assert.IsTrue(chunk.RemoveObject(anchor));
            Assert.IsTrue(snapshot.SameScenery(snapshot[0], chunk, generator, id => id == 1));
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
