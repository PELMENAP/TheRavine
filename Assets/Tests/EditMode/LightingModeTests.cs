using System.Collections.Generic;
using NUnit.Framework;
using TheRavine.Base;

[Category("Core")]
public class LightingModeTests
{
    private static LightingCapabilities Caps(bool headless = false, bool nullDevice = false, bool urp = true, bool compute = true,
        bool feature = true, bool overrideFound = true, bool camera = true, bool world = true, bool probeApi = true, bool backend = true) =>
        new(headless, nullDevice, urp, compute, feature, overrideFound, camera, world, probeApi, backend);

    [Test]
    public void ExistingLightingIsTheDefaultAndNeverFallsBack()
    {
        var status = LightingResolver.Resolve(LightingMode.Existing, Caps(headless: true, urp: false));
        Assert.AreEqual(LightingMode.Existing, status.Effective);
        Assert.AreEqual(LightingFallback.None, status.Fallback);
        Assert.AreEqual(GraphicsOptions.Version, 1, "the experiment must not change the persistent schema");
    }

    [Test]
    public void SurfaceCacheNeedsEveryPrerequisite()
    {
        Assert.AreEqual(LightingMode.SurfaceCache, LightingResolver.Resolve(LightingMode.SurfaceCache, Caps()).Effective);
        AssertFallback(Caps(headless: true), LightingFallback.Batch);
        AssertFallback(Caps(nullDevice: true), LightingFallback.NullDevice);
        AssertFallback(Caps(urp: false), LightingFallback.NotUrp);
        AssertFallback(Caps(compute: false), LightingFallback.NoCompute);
        AssertFallback(Caps(feature: false), LightingFallback.NoFeature);
        AssertFallback(Caps(overrideFound: false), LightingFallback.NoOverride);
        AssertFallback(Caps(backend: false), LightingFallback.NoBackend);
        AssertFallback(Caps(camera: false), LightingFallback.NoCamera);
    }

    [Test]
    public void ProbesDoNotDependOnTheRenderPipelineFeatures()
    {
        var caps = Caps(urp: false, compute: false, feature: false, overrideFound: false, camera: false);
        Assert.AreEqual(LightingMode.Probes, LightingResolver.Resolve(LightingMode.Probes, caps).Effective);
        var noWorld = LightingResolver.Resolve(LightingMode.Probes, Caps(world: false));
        Assert.AreEqual(LightingMode.Existing, noWorld.Effective);
        Assert.AreEqual(LightingFallback.NoWorld, noWorld.Fallback);
        var noApi = LightingResolver.Resolve(LightingMode.Probes, Caps(probeApi: false));
        Assert.AreEqual(LightingFallback.NoProbeApi, noApi.Fallback);
        Assert.AreEqual(LightingMode.Probes, noApi.Requested);
    }

    [Test]
    public void UnsupportedPathReportsOnceUntilTheStatusChanges()
    {
        var gate = new LightingFallbackGate();
        var blocked = LightingResolver.Resolve(LightingMode.SurfaceCache, Caps(feature: false));
        Assert.IsTrue(gate.ShouldReport(blocked));
        for (int i = 0; i < 100; i++) Assert.IsFalse(gate.ShouldReport(blocked));
        Assert.IsFalse(gate.ShouldReport(LightingResolver.Resolve(LightingMode.SurfaceCache, Caps())));
        Assert.IsTrue(gate.ShouldReport(blocked));
        gate.Reset();
        Assert.IsTrue(gate.ShouldReport(blocked));
        Assert.IsFalse(gate.ShouldReport(LightingResolver.Resolve(LightingMode.Existing, Caps())));
    }

    [TestCase("off", LightingMode.Existing)]
    [TestCase("SCGI", LightingMode.SurfaceCache)]
    [TestCase("probes", LightingMode.Probes)]
    public void KnownModesParse(string text, LightingMode expected)
    {
        Assert.IsTrue(LightingResolver.TryParse(text, out var mode));
        Assert.AreEqual(expected, mode);
    }

    [TestCase("")]
    [TestCase("on")]
    [TestCase("1")]
    [TestCase(null)]
    public void UnknownModesAreRejected(string text) => Assert.IsFalse(LightingResolver.TryParse(text, out _));

    private static void AssertFallback(LightingCapabilities caps, LightingFallback reason)
    {
        var status = LightingResolver.Resolve(LightingMode.SurfaceCache, caps);
        Assert.AreEqual(LightingMode.Existing, status.Effective);
        Assert.AreEqual(LightingMode.SurfaceCache, status.Requested);
        Assert.AreEqual(reason, status.Fallback);
    }

    [Test]
    public void ReplacingTheCameraCanRestoreTheRequestedLighting()
    {
        var blocked = LightingResolver.Resolve(LightingMode.SurfaceCache, Caps(camera: false));
        var restored = LightingResolver.Resolve(blocked.Requested, Caps());
        Assert.AreEqual(LightingMode.SurfaceCache, restored.Effective);
        Assert.AreEqual(LightingFallback.None, restored.Fallback);
    }
}

[Category("Core")]
public class RuntimeProbeSetTests
{
    private static long Key(int x, int z) => ((long)x << 32) | (uint)z;
    private readonly List<long> add = new(), remove = new();

    private static void LoadSquare(RuntimeProbeSet set, int min, int max)
    {
        for (int x = min; x <= max; x++)
            for (int z = min; z <= max; z++) set.ChunkLoaded(Key(x, z));
    }

    [Test]
    public void OwnedChunksStayInsideTheBoundWhateverIsLoaded()
    {
        var set = new RuntimeProbeSet(2);
        LoadSquare(set, -20, 20);
        set.SetFocus(0, 0);
        Assert.IsTrue(set.Plan(add, remove));
        Assert.AreEqual(25, set.OwnedCount);
        Assert.LessOrEqual(set.OwnedCount, set.MaxOwned);
        Assert.AreEqual(0, remove.Count);
        Assert.IsFalse(set.Plan(add, remove), "an unchanged layout needs no registration");
    }

    [Test]
    public void RejectedGroupRetriesWithoutAnotherLoadEvent()
    {
        var set = new RuntimeProbeSet(1);
        long key = Key(-1, 0);
        set.ChunkLoaded(key);
        set.SetFocus(0, 0);
        Assert.IsTrue(set.Plan(add, remove));
        set.Reject(key);
        Assert.IsFalse(set.Owns(key));
        set.SetFocus(0, 0);
        Assert.IsFalse(set.Plan(add, remove));
        set.Retry();
        Assert.IsTrue(set.Plan(add, remove));
        CollectionAssert.AreEqual(new[] { key }, add);
        Assert.IsTrue(set.Owns(key));
    }

    [Test]
    public void DuplicateEventsDoNotDuplicateGroups()
    {
        var set = new RuntimeProbeSet(1);
        set.SetFocus(0, 0);
        for (int i = 0; i < 5; i++) set.ChunkLoaded(Key(0, 0));
        set.Plan(add, remove);
        CollectionAssert.AreEqual(new[] { Key(0, 0) }, add);
        for (int i = 0; i < 5; i++) set.ChunkUnloaded(Key(0, 0));
        set.Plan(add, remove);
        CollectionAssert.AreEqual(new[] { Key(0, 0) }, remove);
        Assert.AreEqual(0, set.OwnedCount);
        set.ChunkUnloaded(Key(0, 0));
        Assert.IsFalse(set.Plan(add, remove));
    }

    [Test]
    public void UnloadAndReloadRegistersAgain()
    {
        var set = new RuntimeProbeSet(1);
        set.SetFocus(0, 0);
        set.ChunkLoaded(Key(1, 1));
        set.Plan(add, remove);
        Assert.IsTrue(set.Owns(Key(1, 1)));
        set.ChunkUnloaded(Key(1, 1));
        set.Plan(add, remove);
        Assert.IsFalse(set.Owns(Key(1, 1)));
        set.ChunkLoaded(Key(1, 1));
        set.Plan(add, remove);
        CollectionAssert.AreEqual(new[] { Key(1, 1) }, add);
    }

    [Test]
    public void SameFrameReloadReplacesThePreviousChunkGeometry()
    {
        var set = new RuntimeProbeSet(1);
        long key = Key(0, -1);
        set.SetFocus(0, 0);
        set.ChunkLoaded(key);
        set.Plan(add, remove);
        set.ChunkUnloaded(key);
        set.ChunkLoaded(key);
        Assert.IsTrue(set.Plan(add, remove));
        CollectionAssert.AreEqual(new[] { key }, remove);
        CollectionAssert.AreEqual(new[] { key }, add);
        Assert.IsFalse(set.Plan(add, remove));
    }

    [Test]
    public void BoundaryJitterDoesNotChurnTheTopology()
    {
        var set = new RuntimeProbeSet(2, 1);
        LoadSquare(set, -10, 10);
        for (int i = 0; i < 2; i++)
        {
            set.SetFocus(i, 0);
            set.Plan(add, remove);
        }
        int registered = set.OwnedCount;
        for (int i = 0; i < 20; i++)
        {
            set.SetFocus(i % 2, 0);
            Assert.IsFalse(set.Plan(add, remove));
            Assert.AreEqual(registered, set.OwnedCount);
        }
        Assert.LessOrEqual(registered, set.MaxOwned);
    }

    [Test]
    public void RepeatedTeleportsReturnToTheExpectedCount()
    {
        var set = new RuntimeProbeSet(2);
        LoadSquare(set, -30, 30);
        var owned = new HashSet<long>();
        for (int round = 0; round < 20; round++)
        {
            int x = (round % 2 == 0 ? -1 : 1) * (5 + round), z = round - 10;
            set.SetFocus(x, z);
            set.Plan(add, remove);
            foreach (long chunk in remove) Assert.IsTrue(owned.Remove(chunk), "removed a chunk that was never registered");
            foreach (long chunk in add) Assert.IsTrue(owned.Add(chunk), "registered a chunk twice");
            Assert.AreEqual(set.OwnedCount, owned.Count);
            Assert.AreEqual(25, owned.Count);
        }
    }

    [Test]
    public void TeardownReturnsEveryRegistrationAndForgetsTheWorld()
    {
        var set = new RuntimeProbeSet(2);
        LoadSquare(set, -3, 3);
        set.SetFocus(0, 0);
        set.Plan(add, remove);
        int owned = set.OwnedCount;
        set.Release(remove);
        Assert.AreEqual(owned, remove.Count);
        Assert.AreEqual(0, set.OwnedCount);
        Assert.AreEqual(0, set.LoadedCount);
        Assert.IsFalse(set.Plan(add, remove));
    }

    [Test]
    public void NothingIsOwnedWithoutAFocus()
    {
        var set = new RuntimeProbeSet(2);
        LoadSquare(set, -3, 3);
        Assert.IsFalse(set.Plan(add, remove));
        set.SetFocus(0, 0);
        set.Plan(add, remove);
        set.ClearFocus();
        Assert.IsTrue(set.Plan(add, remove));
        Assert.AreEqual(0, set.OwnedCount);
    }

    [Test]
    public void RadiusIsClamped()
    {
        var set = new RuntimeProbeSet(100, 0);
        Assert.AreEqual(81, set.MaxOwned);
    }

    [Test]
    public void NegativeChunkCoordinatesRoundTrip()
    {
        var set = new RuntimeProbeSet(1);
        set.ChunkLoaded(Key(-5, -7));
        set.SetFocus(-5, -7);
        set.Plan(add, remove);
        Assert.IsTrue(set.Owns(Key(-5, -7)));
    }
}

[Category("Core")]
public class ProbeDaylightTests
{
    [Test]
    public void NightProbesAreDark()
    {
        var night = ProbeDaylight.From(1f, 1f, 1f, 0f, 1f, 0f, 1f, 1f, 1f, 0.35f, 0.12f);
        Assert.AreEqual(0f, night.SkyR);
        Assert.AreEqual(0f, night.SunG);
        Assert.AreEqual(0f, night.GroundB);
    }

    [Test]
    public void NoonLightFollowsTheBiomeTintOnlyOnTheGroundBounce()
    {
        var noon = ProbeDaylight.From(1f, 1f, 1f, 0f, -1f, 0f, 1f, 0.5f, 0f, 0.35f, 0.12f);
        Assert.AreEqual(0.35f, noon.SkyR, 1e-6f);
        Assert.AreEqual(0.35f, noon.SkyB, 1e-6f);
        Assert.AreEqual(0.12f, noon.GroundR, 1e-6f);
        Assert.AreEqual(0.06f, noon.GroundG, 1e-6f);
        Assert.AreEqual(0f, noon.GroundB, 1e-6f);
        Assert.AreEqual(1f, noon.SunR, 1e-6f);
    }

    [Test]
    public void DegenerateSunDirectionPointsDown()
    {
        var light = ProbeDaylight.From(1f, 1f, 1f, 0f, 0f, 0f, 1f, 1f, 1f, 0.35f, 0.12f);
        Assert.AreEqual(-1f, light.SunDirY, 1e-6f);
    }

    [Test]
    public void SmallDriftIsBelowTheQuantumAndLargeDriftIsNot()
    {
        var a = ProbeDaylight.From(1f, 1f, 1f, 0f, -1f, 0f, 1f, 1f, 1f, 0.35f, 0.12f);
        var slow = ProbeDaylight.From(1f, 1f, 1f, 0.005f, -1f, 0f, 1f, 1f, 1f, 0.35f, 0.12f);
        var dusk = ProbeDaylight.From(1f, 0.6f, 0.3f, 0.8f, -0.3f, 0f, 1f, 1f, 1f, 0.35f, 0.12f);
        Assert.IsTrue(a.SameAs(slow, 0.02f));
        Assert.IsFalse(a.SameAs(dusk, 0.02f));
        Assert.IsTrue(a.Equals(a));
    }
}
