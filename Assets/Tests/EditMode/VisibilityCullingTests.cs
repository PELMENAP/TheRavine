using System;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

[Category("Core")]
public class VisibilityCullingTests
{
    [TestCase(true)]
    [TestCase(false)]
    public void FirstApplicationResolvesEvenWhenInitialConfigMatches(bool preset)
    {
        VisibilityRuntime.Reset();
        try
        {
            var cfg = VisibilityResolver.ForPreset(GraphicsOptions.Initial);
            var expected = VisibilityResolver.Resolve(cfg, VisibilityCapabilities.Detect());
            if (preset) VisibilityRuntime.ApplyPreset(GraphicsOptions.Initial);
            else VisibilityRuntime.SetConfig(cfg);
            int revision = VisibilityRuntime.Revision;
            Assert.Greater(revision, 1);
            Assert.AreEqual(expected, VisibilityRuntime.Effective);
            if (preset) VisibilityRuntime.ApplyPreset(GraphicsOptions.Initial);
            else VisibilityRuntime.SetConfig(cfg);
            Assert.AreEqual(revision, VisibilityRuntime.Revision);

            VisibilityRuntime.SetCapabilitiesForTests(new VisibilityCapabilities(false, false, true, true, true));
            Assert.IsTrue(VisibilityRuntime.Effective.HierarchicalFrustum);
            Assert.IsTrue(VisibilityRuntime.Effective.SpatialGrouping);
            Assert.IsTrue(VisibilityRuntime.Effective.TerrainHorizonOcclusion);
            VisibilityRuntime.SetCapabilitiesForTests(VisibilityCapabilities.HeadlessCaps);
            VisibilityRuntime.ApplyPreset(GraphicsPreset.Low);
            Assert.IsFalse(VisibilityRuntime.Effective.Active);
            Assert.AreEqual(VisibilityFallbackReason.Headless, VisibilityRuntime.Effective.HorizonFallback);
            Assert.AreEqual(!preset, VisibilityRuntime.HasOverride);
            if (!preset) Assert.AreEqual(cfg, VisibilityRuntime.Config);
        }
        finally { VisibilityRuntime.Reset(); }
    }

    [Test]
    public void DiagnosticsExcludeStaleAndMixedFramesAndMarkGpuOutputUnknown()
    {
        VisibilityDiagnostics.Reset();
        VisibilityRuntime.Reset();
        try
        {
            VisibilityRuntime.SetCapabilitiesForTests(new VisibilityCapabilities(false, false, true, true, true));
            var cfg = VisibilityRuntime.Config;
            cfg.DiagnosticsEnabled = true;
            VisibilityRuntime.SetConfig(cfg);
            VisibilityDiagnostics.EnsureFrame(10);
            VisibilityDiagnostics.Current.FrustumRejectedClusters = 42;
            VisibilityDiagnostics.EnsureFrame(11);
            StringAssert.Contains("f 42", VisibilityDiagnostics.FormatSummary());
            cfg.HierarchicalFrustum = false;
            VisibilityRuntime.SetConfig(cfg);
            StringAssert.Contains("pending", VisibilityDiagnostics.FormatSummary());
            VisibilityDiagnostics.EnsureFrame(12);
            Assert.AreEqual(1, VisibilityDiagnostics.HistoryCount);
            VisibilityDiagnostics.Current.FarGpuCullingActive = true;
            VisibilityDiagnostics.Current.FarSourceInstances = 512;
            VisibilityDiagnostics.EnsureFrame(13);
            Assert.IsTrue(VisibilityDiagnostics.TryGetCurrentSnapshot(out var stats));
            Assert.AreEqual(12, stats.Frame);
            Assert.AreEqual(VisibilityRuntime.Revision, stats.ConfigRevision);
            StringAssert.Contains("source 512, visual output n/a", VisibilityDiagnostics.FormatSummary());
        }
        finally
        {
            VisibilityRuntime.Reset();
            VisibilityDiagnostics.Reset();
        }
    }

    [Test]
    public void HorizonBudgetInvalidatesStationaryPartialBuild()
    {
        var sampler = new SyntheticSampler { Fn = (x, z) => (true, 20f) };
        var horizon = new TerrainHorizonOcclusion();
        Assert.IsTrue(horizon.Rebuild(ref sampler, float3.zero, 36, 4, 8, 64, 16, 0, 64));
        int revision = horizon.Revision;
        Assert.AreEqual(1, horizon.SampledRings);
        Assert.IsTrue(horizon.NeedsRebuild(float3.zero, 36, 4, 8, 64, 4, 0, 144));
        Assert.IsTrue(horizon.Rebuild(ref sampler, float3.zero, 36, 4, 8, 64, 16, 0, 144));
        Assert.Greater(horizon.Revision, revision);
        Assert.AreEqual(4, horizon.SampledRings);
        Assert.AreEqual(144, horizon.LastSamplesUsed);
        Assert.IsFalse(horizon.NeedsRebuild(float3.zero, 36, 4, 8, 64, 4, 0, 144));

        Assert.IsFalse(horizon.Rebuild(ref sampler, float3.zero, 180, 4, 8, 64, 16, 0, 64));
        Assert.AreEqual(0, horizon.SampledRings);
        Assert.IsFalse(horizon.NeedsRebuild(new float3(0f, 0f, 0f), 180, 4, 8, 64, 4, 0, 64));
        Assert.IsTrue(horizon.NeedsRebuild(new float3(0f, 0f, 0f), 180, 4, 8, 64, 4, 0, 256));
    }

    [Test]
    public void RingBudgetSkipsPartialRingAtomically()
    {
        var sampler = new SyntheticSampler { Fn = (x, z) => (true, 20f) };
        var horizon = new TerrainHorizonOcclusion();
        // Ultra-like budget: rings 0..2 cost 360 each (1080 total); ring 3 requires innerSteps=1 (720 total -> 1800 > 1536).
        Assert.IsTrue(horizon.Rebuild(ref sampler, float3.zero, 360, 10, 32f, 1600f, 2f, 0f, 1536));
        Assert.AreEqual(3, horizon.SampledRings);
        Assert.AreEqual(1080, horizon.LastSamplesUsed);

        Assert.IsTrue(horizon.Rebuild(ref sampler, float3.zero, 360, 10, 32f, 1600f, 2f, 0f, 1800));
        Assert.AreEqual(4, horizon.SampledRings);
        Assert.AreEqual(1800, horizon.LastSamplesUsed);
    }

    [Test]
    public void OuterRingsBeyond150MetersOccludeWithLodGreaterThanZeroTerrain()
    {
        var horizon = new TerrainHorizonOcclusion();
        var ridge = new SyntheticSampler { Fn = (x, z) => (true, z >= 300f && z <= 500f ? 120f : 0f) };
        Assert.IsTrue(horizon.Rebuild(ref ridge, new float3(0f, 10f, 0f), 180, 8, 20f, 1600f, 2f, 2f, 8192));
        Assert.GreaterOrEqual(horizon.SampledRings, 6);
        Assert.IsTrue(horizon.IsOccluded(new float3(-10f, 0f, 700f), new float3(10f, 40f, 720f)));
        Assert.IsFalse(horizon.IsOccluded(new float3(-10f, 0f, 700f), new float3(10f, 400f, 720f)));

        var go = new GameObject("horizon_lod_test");
        var map = go.AddComponent<MapGenerator>();
        try
        {
            map.SetTestSettings(new ChunkGenerationSettings { lodSteps = new[] { 4, 8, 16, 32 } });
            var chunks = map.TestChunks;
            for (int cz = -4; cz <= 5; cz++)
            for (int cx = -4; cx <= 4; cx++)
            {
                var cd = new ChunkData();
                cd.DetailLevel = (byte)(cz >= 2 && cz <= 3 ? 1 : 0);
                float h = cz >= 2 && cz <= 3 ? 120f : 0f;
                for (int i = 0; i < cd.HeightRaw.Length; i++) cd.HeightRaw[i] = h;
                chunks[Position2Int.Pack(cx, cz)] = cd;
            }
            // Leave one chunk explicitly NotGenerated to ensure missing terrain stays unoccluded.
            var missing = chunks[Position2Int.Pack(3, 2)];
            missing.DetailLevel = ChunkData.NotGenerated;

            var sampler = new MapGenerator.ConservativeTerrainSampler(map);
            Assert.IsTrue(sampler.TrySampleOpaqueHeight(0f, 300f, out float ridgeH));
            Assert.AreEqual(120f, ridgeH, 1e-3f);
            Assert.IsFalse(sampler.TrySampleOpaqueHeight(3 * MapGenerator.chunkSize + 16f, 2 * MapGenerator.chunkSize + 16f, out _));
            Assert.IsFalse(sampler.TrySampleOpaqueSpan(3 * MapGenerator.chunkSize + 8f, 2 * MapGenerator.chunkSize + 16f,
                3 * MapGenerator.chunkSize + 40f, 2 * MapGenerator.chunkSize + 16f, out _));

            // Lower one corner of the LOD 1 (stride 4) quad at cell (0, 150) and ensure min height drops to match it.
            var ridgeChunk = chunks[Position2Int.Pack(0, 2)];
            ridgeChunk.HeightRaw[MapGenerator.CellToLocalIdxTerrain(4, 148)] = 25f;
            Assert.IsTrue(sampler.TrySampleOpaqueHeight(2f, 300f, out float loweredH));
            Assert.AreEqual(25f, loweredH, 1e-3f);
            ridgeChunk.HeightRaw[MapGenerator.CellToLocalIdxTerrain(4, 148)] = 120f;

            Assert.IsTrue(horizon.RebuildSpan(ref sampler, new float3(0f, 10f, 0f), 120, 6, 32f, 600f, MapGenerator.TerrainScale, 2f, 2048));
            Assert.IsTrue(horizon.IsOccluded(new float3(-10f, 0f, 520f), new float3(10f, 40f, 540f)));
        }
        finally
        {
            foreach (var cd in map.TestChunks.Values) cd?.Dispose();
            map.TestChunks.Clear();
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    private struct SyntheticSampler : ITerrainHeightSampler
    {
        public Func<float, float, (bool ok, float h)> Fn;

        public bool TrySampleOpaqueHeight(float worldX, float worldZ, out float minConservativeHeight)
        {
            var r = Fn(worldX, worldZ);
            minConservativeHeight = r.h;
            return r.ok;
        }
    }

    private static Frustum6 ForwardPerspective(float3 pos, float fov = 60f, float aspect = 1.777f, float near = 1f, float far = 500f) =>
        Frustum6.FromPerspective(pos, new float3(0f, 0f, 1f), new float3(1f, 0f, 0f), new float3(0f, 1f, 0f), fov, aspect, near, far);

    [Test]
    public void OffAxisProjectionInvalidatesStationaryCamera()
    {
        var go = new GameObject("projection", typeof(Camera));
        try
        {
            var camera = go.GetComponent<Camera>();
            var state = new CameraFrustumState();
            Assert.IsTrue(state.Update(camera));
            Matrix4x4 projection = camera.projectionMatrix;
            projection.m02 += 0.25f;
            camera.projectionMatrix = projection;
            Assert.IsTrue(state.Update(camera));
            Assert.IsFalse(state.Update(camera));
            Assert.IsTrue(state.Frustum.SameAs(Frustum6.FromViewProjection(projection * camera.worldToCameraMatrix)));
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }

    [Test]
    public void CellGroupsKeepUnknownHeightsAndIntersectingCorners()
    {
        var view = ForwardPerspective(float3.zero);
        var behind = new float2(-64f, -256f);
        Assert.IsFalse(TheRavine.EntitySystem.Biosphere.CellInstances.Intersects(view, behind, float2.zero, 1f));
        Assert.IsTrue(TheRavine.EntitySystem.Biosphere.CellInstances.Intersects(view, behind, new float2(float.NaN), 1f));
        Assert.IsTrue(TheRavine.EntitySystem.Biosphere.CellInstances.Intersects(view, new float2(-64f, -128f), new float2(-50f, 50f), 3f));
    }

    [Test]
    public void MainCameraHandoffInvalidatesFrustumEvenWhenThePoseMatches()
    {
        var existing = System.Array.FindAll(Camera.allCameras, camera => camera.CompareTag("MainCamera") && camera.isActiveAndEnabled);
        foreach (var camera in existing) camera.enabled = false;
        var first = new GameObject("camera A", typeof(Camera));
        var second = new GameObject("camera B", typeof(Camera));
        try
        {
            first.tag = second.tag = "MainCamera";
            var a = first.GetComponent<Camera>();
            var b = second.GetComponent<Camera>();
            b.enabled = false;
            var state = new CameraFrustumState();
            var min = new float3(-1f, -1f, 20f);
            var max = new float3(1f, 1f, 22f);
            Assert.AreSame(a, Camera.main);
            Assert.IsTrue(state.Update(Camera.main));
            Assert.AreEqual(FrustumTestResult.Inside, state.Frustum.TestAabb(min, max));

            a.enabled = false;
            b.enabled = true;
            Assert.AreSame(b, Camera.main);
            int revision = state.Revision;
            Assert.IsTrue(state.Update(Camera.main));
            Assert.AreEqual(revision + 1, state.Revision);
            Assert.IsFalse(state.Update(Camera.main));

            b.transform.position = new Vector3(100f, 0f, 0f);
            state.Update(Camera.main);
            Assert.AreEqual(FrustumTestResult.Outside, state.Frustum.TestAabb(min, max));
            b.enabled = false;
            Assert.IsNull(Camera.main);
            Assert.IsTrue(state.Update(Camera.main));
            Assert.IsFalse(state.Valid);

            b.enabled = true;
            Assert.IsTrue(state.Update(Camera.main));
            Assert.AreEqual((float3)b.transform.position, state.Position);
            Assert.IsTrue(a != null && !a.enabled);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(second);
            UnityEngine.Object.DestroyImmediate(first);
            foreach (var camera in existing) camera.enabled = true;
        }
    }

    [Test]
    public void PerspectiveRejectsOutsideEveryIndividualPlaneAndKeepsInside()
    {
        Frustum6 f = ForwardPerspective(float3.zero, 60f, 16f / 9f, 5f, 100f);

        Assert.AreEqual(FrustumTestResult.Inside, f.TestAabb(new float3(-2f, -2f, 40f), new float3(2f, 2f, 44f)));
        Assert.AreEqual(FrustumTestResult.Outside, f.TestAabb(new float3(-200f, -2f, 40f), new float3(-190f, 2f, 44f))); // Left
        Assert.AreEqual(FrustumTestResult.Outside, f.TestAabb(new float3(190f, -2f, 40f), new float3(200f, 2f, 44f)));   // Right
        Assert.AreEqual(FrustumTestResult.Outside, f.TestAabb(new float3(-2f, -150f, 40f), new float3(2f, -140f, 44f))); // Bottom
        Assert.AreEqual(FrustumTestResult.Outside, f.TestAabb(new float3(-2f, 140f, 40f), new float3(2f, 150f, 44f)));   // Top
        Assert.AreEqual(FrustumTestResult.Outside, f.TestAabb(new float3(-2f, -2f, 1f), new float3(2f, 2f, 4f)));        // Near
        Assert.AreEqual(FrustumTestResult.Outside, f.TestAabb(new float3(-2f, -2f, 110f), new float3(2f, 2f, 120f)));    // Far
    }

    [Test]
    public void IntersectingBoundsRemainEligibleAndInsideParentBypassesChildTest()
    {
        Frustum6 f = ForwardPerspective(float3.zero, 60f, 1.5f, 2f, 100f);
        var crossingNear = new HierarchicalBounds(new float3(-2f, -2f, 0f), new float3(2f, 2f, 6f));
        Assert.AreEqual(FrustumTestResult.Intersecting, f.TestAabb(crossingNear.Min, crossingNear.Max));

        var fullyInside = new HierarchicalBounds(new float3(-2f, -2f, 30f), new float3(2f, 2f, 40f));
        Assert.AreEqual(FrustumTestResult.Inside, fullyInside.TestWithParent(in f, FrustumTestResult.Inside));
        Assert.AreEqual(FrustumTestResult.Outside, fullyInside.TestWithParent(in f, FrustumTestResult.Outside));

        // Elevated tall tree whose base lies below the bottom plane stays visible.
        Assert.AreEqual(FrustumTestResult.Intersecting, f.TestAabb(new float3(-1f, -50f, 50f), new float3(1f, 5f, 52f)));
    }

    [Test]
    public void OrthographicExtremePitchNegativeCoordsAndWideAspectWork()
    {
        Frustum6 ortho = Frustum6.FromOrthographic(
            new float3(-500f, 100f, -500f),
            new float3(0f, -1f, 0f),
            new float3(1f, 0f, 0f),
            new float3(0f, 0f, 1f),
            20f, 3.5f, 1f, 200f);

        Assert.AreEqual(FrustumTestResult.Inside, ortho.TestAabb(new float3(-510f, 40f, -505f), new float3(-490f, 50f, -495f)));
        Assert.AreEqual(FrustumTestResult.Inside, ortho.TestAabb(new float3(-440f, 40f, -505f), new float3(-435f, 50f, -495f))); // wide X
        Assert.AreEqual(FrustumTestResult.Outside, ortho.TestAabb(new float3(-510f, 40f, -470f), new float3(-490f, 50f, -460f))); // outside Z
        Assert.AreEqual(FrustumTestResult.Outside, ortho.TestAabb(new float3(-510f, -150f, -505f), new float3(-490f, -120f, -495f))); // beyond far
    }

    [Test]
    public void ProjectedSizeHandlesPerspectiveOrthoResolutionAndHysteresis()
    {
        float ppm1080 = ProjectedSizeMath.PixelsPerMeterAtUnitDepth(false, 60f, 10f, 1080f);
        float ppm540 = ProjectedSizeMath.PixelsPerMeterAtUnitDepth(false, 60f, 10f, 540f);
        float bigBuilding = ProjectedSizeMath.ProjectedPixels(20f, 200f, ppm1080, false, 0.3f);
        float smallStone = ProjectedSizeMath.ProjectedPixels(0.5f, 200f, ppm1080, false, 0.3f);
        Assert.Greater(bigBuilding, smallStone * 30f);
        Assert.AreEqual(ppm1080 * 0.5f, ppm540, 1e-3f);

        float orthoPpm = ProjectedSizeMath.PixelsPerMeterAtUnitDepth(true, 60f, 50f, 1000f);
        Assert.AreEqual(10f, ProjectedSizeMath.ProjectedPixels(1f, 5f, orthoPpm, true, 0.1f), 1e-3f);
        Assert.AreEqual(10f, ProjectedSizeMath.ProjectedPixels(1f, 500f, orthoPpm, true, 0.1f), 1e-3f);

        // Hysteresis prevents flickering right at threshold 4 px with 0.25 hysteresis (show at >= 5 px).
        Assert.IsTrue(ProjectedSizeMath.ShouldCull(3.9f, 4f, 0.25f, false));
        Assert.IsFalse(ProjectedSizeMath.ShouldCull(4.1f, 4f, 0.25f, false));
        Assert.IsTrue(ProjectedSizeMath.ShouldCull(4.5f, 4f, 0.25f, true));
        Assert.IsFalse(ProjectedSizeMath.ShouldCull(5.1f, 4f, 0.25f, true));
    }

    [Test]
    public void DepthDoesNotShrinkObjectsAtTheEdgeOfTheFrame()
    {
        var camera = new CameraFrustumState { Forward = new float3(0, 0, 1), FovDegrees = 60f,
            PixelHeight = 1080, RenderScale = 1f, NearClip = 0.1f };
        float center = ProjectedSizeMath.ProjectedPixels(1f, new float3(0, 0, 100), float3.zero, in camera);
        float edge = ProjectedSizeMath.ProjectedPixels(1f, new float3(90, 0, 100), float3.zero, in camera);
        Assert.AreEqual(center, edge, 1e-4f);
        camera.Forward = new float3(-1, 0, 0);
        Assert.AreEqual(90f, ProjectedSizeMath.NearestDepth(in camera,
            new float3(-100, 0, 10), new float3(-90, 1, 20)));
    }

    [Test]
    public void CachedHorizonOpensWhenCameraMovesTowardsAGap()
    {
        var horizon = new TerrainHorizonOcclusion();
        var ridge = new SyntheticSampler { Fn = (x, z) => (true,
            z > 38f && z < 62f && math.abs(x) < 4f ? 60f : 0f) };
        float3 eye = new(0, 10, 0);
        Assert.IsTrue(horizon.Rebuild(ref ridge, eye, 180, 6, 20f, 180f, 2f, 2f, 2048));
        float3 min = new(-1, 0, 110);
        float3 max = new(1, 20, 120);
        Assert.IsTrue(horizon.IsOccluded(min, max));
        horizon.SetViewPosition(eye + new float3(3, 0, 0));
        Assert.IsFalse(horizon.IsOccluded(min, max));
    }

    [Test]
    public void FarCullUpdatesOnlyInstanceCountsAcrossSubmeshes()
    {
        if (!GraphicsDeviceAvailability.CanCompute || GraphicsBuffer.IndirectDrawIndexedArgs.size != 20)
            Assert.Inconclusive("Requires a graphics device with compute support.");

        var shader = Resources.Load<ComputeShader>("Rendering/FarCull");
        Assert.IsNotNull(shader);
        int kernel = shader.FindKernel("CommitArgs");
        uint[] words = { 12, 0, 6, 2, 0, 30, 0, 18, 3, 0, 9, 8, 48, 4, 0 };
        using var args = new GraphicsBuffer(GraphicsBuffer.Target.Raw | GraphicsBuffer.Target.CopySource, words.Length, 4);
        using var draw = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.CopyDestination,
            3, GraphicsBuffer.IndirectDrawIndexedArgs.size);
        using var ids = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 3, 4);
        using var counts = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 2, 4);
        using var meta = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 2, 32);
        var metadata = new uint4x2[2];
        metadata[0].c1.w = 4;
        metadata[1].c1.w = 10;
        meta.SetData(metadata);
        args.SetData(words);
        ids.SetData(new uint[] { 0, 0, 1 });
        counts.SetData(new uint[] { 7, 0 });
        shader.SetInt("_BatchCount", 2);
        shader.SetInt("_CommandCount", 3);
        shader.SetBuffer(kernel, "_CommandBatchIds", ids);
        shader.SetBuffer(kernel, "_BatchCounts", counts);
        shader.SetBuffer(kernel, "_BatchMeta", meta);
        shader.SetBuffer(kernel, "_IndirectArgs", args);
        shader.Dispatch(kernel, 1, 1, 1);
        Graphics.CopyBuffer(args, draw);
        var actual = new GraphicsBuffer.IndirectDrawIndexedArgs[3];
        draw.GetData(actual);
        for (int i = 0; i < actual.Length; i++)
        {
            Assert.AreEqual(words[5 * i], actual[i].indexCountPerInstance);
            Assert.AreEqual(i == 2 ? 0u : 4u, actual[i].instanceCount);
            Assert.AreEqual(words[5 * i + 2], actual[i].startIndex);
            Assert.AreEqual(words[5 * i + 3], actual[i].baseVertexIndex);
            Assert.AreEqual(0u, actual[i].startInstance);
        }
    }

    [Test]
    public void HorizonOccludesBehindContinuousRidgeKeepsTallTreeAndHandlesGapsSpikesAndMissing()
    {
        var horizon = new TerrainHorizonOcclusion();

        // Continuous ridge at distance [40, 60] of height 60; camera at y = 10.
        var ridge = new SyntheticSampler { Fn = (x, z) => (true, z >= 38f && z <= 62f ? 60f : 0f) };
        Assert.IsTrue(horizon.Rebuild(ref ridge, new float3(0f, 10f, 0f), 180, 6, 20f, 180f, 8f, 2f, 2048));
        Assert.IsTrue(horizon.IsOccluded(new float3(-4f, 0f, 110f), new float3(4f, 20f, 120f)));   // Hidden behind ridge
        Assert.IsFalse(horizon.IsOccluded(new float3(-4f, 0f, 110f), new float3(4f, 250f, 120f))); // Tall tree above ridge

        var capture = horizon.CopyForCapture();
        Assert.AreNotSame(horizon.RawSlopes, capture.RawSlopes);
        Assert.AreNotSame(horizon.RawRingRadii, capture.RawRingRadii);

        // Narrow valley/gap at x in [-5, 5] must keep building behind the gap visible.
        horizon.Invalidate();
        var gapped = new SyntheticSampler
        {
            Fn = (x, z) => (true, z >= 38f && z <= 62f && math.abs(x) > 5f ? 60f : 0f)
        };
        horizon.Rebuild(ref gapped, new float3(0f, 10f, 0f), 180, 6, 20f, 180f, 4f, 2f, 2048);
        Assert.IsTrue(capture.IsOccluded(new float3(-4f, 0f, 110f), new float3(4f, 20f, 120f)));
        Assert.IsFalse(horizon.IsOccluded(new float3(-3f, 0f, 110f), new float3(3f, 20f, 120f)));

        // Isolated single high spike must NOT hide neighboring valley.
        horizon.Invalidate();
        var spike = new SyntheticSampler
        {
            Fn = (x, z) => (true, math.distance(new float2(x, z), new float2(0f, 45f)) < 1.5f ? 300f : 0f)
        };
        horizon.Rebuild(ref spike, new float3(0f, 10f, 0f), 180, 6, 20f, 180f, 8f, 2f, 2048);
        Assert.IsFalse(horizon.IsOccluded(new float3(-10f, 0f, 110f), new float3(10f, 15f, 120f)));

        // Missing terrain data leaves uncertain objects visible.
        horizon.Invalidate();
        var missing = new SyntheticSampler { Fn = (x, z) => (false, 0f) };
        horizon.Rebuild(ref missing, new float3(0f, 10f, 0f), 180, 6, 20f, 180f, 8f, 2f, 2048);
        Assert.IsFalse(horizon.IsOccluded(new float3(-4f, 0f, 110f), new float3(4f, 20f, 120f)));
    }

    [Test]
    public void HorizonHandlesNegativeSlopeConservatively()
    {
        var horizon = new TerrainHorizonOcclusion();
        // Camera high at y = 200; ridge at z~45 height 100 (slope ~ -2.22).
        var highRidge = new SyntheticSampler { Fn = (x, z) => (true, z >= 38f && z <= 55f ? 100f : 0f) };
        Assert.IsTrue(horizon.Rebuild(ref highRidge, new float3(0f, 200f, 0f), 180, 6, 20f, 180f, 8f, 2f, 2048));

        // Object top at y = 80, farDist = 120 gives slope -120/120 = -1.0 > -2.22, so it MUST stay visible.
        Assert.IsFalse(horizon.IsOccluded(new float3(-2f, 0f, 110f), new float3(2f, 80f, 120f)));
    }

    [Test]
    public void Agent3DCullingRejectsBelowAndBehindAndKeepsElevated()
    {
        Frustum6 f = ForwardPerspective(new float3(0f, 20f, 0f), 50f, 1.6f, 1f, 200f);
        Assert.AreEqual(AgentVisibilityCuller.FlagHidden,
            AgentVisibilityCuller.ClassifyAgent(new float3(0f, -60f, 20f), 1f, 0.5f, 3f, in f, new float3(0f, 20f, 0f), 0f, 0.15f, false, out _, out _));
        Assert.AreEqual(AgentVisibilityCuller.FlagHidden,
            AgentVisibilityCuller.ClassifyAgent(new float3(0f, 20f, -20f), 1f, 0.5f, 3f, in f, new float3(0f, 20f, 0f), 0f, 0.15f, false, out _, out _));
        Assert.AreEqual(AgentVisibilityCuller.FlagVisible,
            AgentVisibilityCuller.ClassifyAgent(new float3(0f, 18f, 20f), 1f, 0.5f, 3f, in f, new float3(0f, 20f, 0f), 0f, 0.15f, false, out _, out _));

        Assert.IsTrue(AgentVisibilityCuller.IsLabelNear(new float3(0f, 0f, 10f), float3.zero, 12f, 0.2f, false));
        Assert.IsFalse(AgentVisibilityCuller.IsLabelNear(new float3(0f, 0f, 13f), float3.zero, 12f, 0.2f, false));
        Assert.IsTrue(AgentVisibilityCuller.IsLabelNear(new float3(0f, 0f, 13f), float3.zero, 12f, 0.2f, true));
    }

    [Test]
    public void ResolverHandlesPresetsFallbacksOverridesAndHeadless()
    {
        var fullCaps = new VisibilityCapabilities(false, false, true, true, true);
        var noCompute = new VisibilityCapabilities(false, false, false, true, true);
        var headless = VisibilityCapabilities.HeadlessCaps;

        var medium = VisibilityResolver.Resolve(VisibilityResolver.ForPreset(GraphicsPreset.Medium), in fullCaps);
        Assert.IsTrue(medium.Active);
        Assert.IsTrue(medium.HierarchicalFrustum);
        Assert.IsTrue(medium.Agent3DCulling);
        Assert.IsTrue(medium.GpuInstanceCulling);
        Assert.IsTrue(medium.TerrainHorizonOcclusion);
        Assert.IsFalse(medium.DiagnosticsEnabled);

        var fallback = VisibilityResolver.Resolve(VisibilityResolver.ForPreset(GraphicsPreset.High), in noCompute);
        Assert.IsFalse(fallback.GpuInstanceCulling);
        Assert.AreEqual(VisibilityFallbackReason.NoCompute, fallback.GpuFallback);

        var off = VisibilityResolver.Resolve(VisibilityResolver.ForPreset(GraphicsPreset.Ultra), in headless);
        Assert.IsFalse(off.Active);
        Assert.IsFalse(off.GpuInstanceCulling);
        Assert.IsFalse(off.TerrainHorizonOcclusion);

        VisibilityConfig cfg = VisibilityResolver.ForPreset(GraphicsPreset.Medium);
        Assert.IsTrue(VisibilityResolver.TryParseOverride(ref cfg, "proj", "minimal"));
        Assert.AreEqual(ProjectedSizePreset.Minimal, cfg.ProjectedSize);
        Assert.IsTrue(VisibilityResolver.TryParseOverride(ref cfg, "gpu", "off"));
        Assert.AreEqual(VisibilityFeatureMode.Off, cfg.GpuInstanceCulling);
        Assert.IsFalse(VisibilityResolver.TryParseOverride(ref cfg, "unknown", "1"));
    }

    [Test]
    public void VisualCullingShadowOnlyPreservesOriginalShadowMode()
    {
        var root = new GameObject("agent_test");
        var child = GameObject.CreatePrimitive(PrimitiveType.Cube);
        child.transform.SetParent(root.transform);
        var label = new GameObject("label_test");
        label.transform.SetParent(root.transform);
        try
        {
            var r = child.GetComponent<MeshRenderer>();
            r.shadowCastingMode = ShadowCastingMode.On;
            var culling = new VisualCullingComponent(root, label);

            culling.SetShadowOnly(true);
            Assert.IsFalse(culling.IsVisible);
            Assert.IsTrue(culling.IsShadowOnly);
            Assert.IsTrue(r.enabled);
            Assert.AreEqual(ShadowCastingMode.ShadowsOnly, r.shadowCastingMode);
            Assert.IsFalse(label.activeSelf);

            culling.SetVisible(true);
            Assert.IsTrue(culling.IsVisible);
            Assert.IsFalse(culling.IsShadowOnly);
            Assert.AreEqual(ShadowCastingMode.On, r.shadowCastingMode);
            Assert.IsTrue(label.activeSelf);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void HiZHeuristicRequiresMeasuredGpuBottleneck()
    {
        var stats = VisibilityFrameStats.Empty();
        stats.SubmittedFarInstances = 8000;
        Assert.IsFalse(VisibilityBenchmarkScenarios.ShouldEvaluateHiZ(in stats, 12.0, 14.0));
        stats.IsGpuTimingMeasured = true;
        Assert.IsTrue(VisibilityBenchmarkScenarios.ShouldEvaluateHiZ(in stats, 12.0, 14.0));
        Assert.IsFalse(VisibilityBenchmarkScenarios.ShouldEvaluateHiZ(in stats, 3.0, 14.0));
        stats.FarGpuCullingActive = true;
        Assert.IsFalse(VisibilityBenchmarkScenarios.ShouldEvaluateHiZ(in stats, 12.0, 14.0));
    }

    [Test]
    [Category("Performance")]
    public void SteadyStateFrustumTestDoesNotAllocate()
    {
        Frustum6 f = ForwardPerspective(float3.zero);
        float3 min = new(-5f, -5f, 20f);
        float3 max = new(5f, 5f, 30f);
        AllocationAssert.Zero(() =>
        {
            f.TestAabb(min, max, 1f);
            ProjectedSizeMath.ProjectedPixels(10f, 25f, 900f, false, 0.3f);
        }, 128, "Frustum6.TestAabb + ProjectedSizeMath");
    }
}
