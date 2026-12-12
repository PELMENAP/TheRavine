using NUnit.Framework;
using TheRavine.Base;

public class ReflectionPlanTests
{
    private static ReflectionCapabilities Caps(bool camera = true, bool baseCamera = true, bool perspective = true,
        bool renderer = true, WaterSource water = WaterSource.Ready) =>
        new(camera, baseCamera, perspective, renderer, water);

    [Test]
    public void OffIsOffWhateverElseIsRequested()
    {
        var plan = ReflectionResolver.Resolve(ReflectionChoice.Off, ReflectionSurfaces.Transparent, Caps());
        Assert.IsFalse(plan.Active);
        Assert.IsFalse(plan.Transparent);
        Assert.AreEqual(ReflectionFallback.Off, plan.Fallback);
    }

    [TestCase(ReflectionChoice.Half)]
    [TestCase(ReflectionChoice.Full)]
    public void OpaqueIsTheE1ReferenceAtBothResolutions(ReflectionChoice resolution)
    {
        var plan = ReflectionResolver.Resolve(resolution, ReflectionSurfaces.Opaque, Caps(water: WaterSource.Ready));
        Assert.IsTrue(plan.Active);
        Assert.IsFalse(plan.Transparent, "a water pass alone never turns transparent participation on");
        Assert.AreEqual(resolution, plan.Resolution);
        Assert.AreEqual(ReflectionFallback.None, plan.Fallback);
    }

    [TestCase(ReflectionChoice.Half)]
    [TestCase(ReflectionChoice.Full)]
    public void TransparentNeedsTheWaterAndResolutionIsIndependent(ReflectionChoice resolution)
    {
        var plan = ReflectionResolver.Resolve(resolution, ReflectionSurfaces.Transparent, Caps());
        Assert.IsTrue(plan.Active);
        Assert.IsTrue(plan.Transparent);
        Assert.AreEqual(resolution, plan.Resolution);
    }

    [TestCase(WaterSource.NoMap, ReflectionFallback.NoMap)]
    [TestCase(WaterSource.NoWater, ReflectionFallback.NoWater)]
    [TestCase(WaterSource.NoPass, ReflectionFallback.NoWaterPass)]
    public void MissingWaterDegradesToOpaqueNotToOffAndSaysWhy(WaterSource water, ReflectionFallback reason)
    {
        var plan = ReflectionResolver.Resolve(ReflectionChoice.Half, ReflectionSurfaces.Transparent, Caps(water: water));
        Assert.IsTrue(plan.Active);
        Assert.IsFalse(plan.Transparent);
        Assert.AreEqual(reason, plan.Fallback);
    }

    [Test]
    public void UnsupportedConfigurationsKeepTheEnvironmentPath()
    {
        AssertOff(Caps(camera: false), ReflectionFallback.NoCamera);
        AssertOff(Caps(baseCamera: false), ReflectionFallback.NotBaseCamera);
        AssertOff(Caps(perspective: false), ReflectionFallback.Orthographic);
        AssertOff(Caps(renderer: false), ReflectionFallback.NoRenderer);
        AssertOff(Caps(renderer: false, water: WaterSource.Ready), ReflectionFallback.NoRenderer);
    }

    [TestCase("opaque", ReflectionSurfaces.Opaque)]
    [TestCase("transparent", ReflectionSurfaces.Transparent)]
    public void KnownSurfacesParse(string text, ReflectionSurfaces expected)
    {
        Assert.IsTrue(ReflectionResolver.TryParse(text, out var surfaces));
        Assert.AreEqual(expected, surfaces);
    }

    [TestCase("")]
    [TestCase("on")]
    [TestCase("Opaque")]
    [TestCase("water")]
    [TestCase(null)]
    public void UnknownSurfacesAreRejected(string text) => Assert.IsFalse(ReflectionResolver.TryParse(text, out _));

    [Test]
    public void TransparentRequestedBeforeTheMapRegistersFollowsTheRegistration()
    {
        var selection = new ReflectionSelection();
        Assert.IsTrue(selection.Set(ReflectionChoice.Half, ReflectionSurfaces.Transparent, Caps(water: WaterSource.NoMap)));
        Assert.IsTrue(selection.Plan.Active);
        Assert.IsFalse(selection.Plan.Transparent);
        StringAssert.Contains("no map", selection.Describe());

        Assert.IsTrue(selection.Refresh(Caps()), "registration changes the applied plan without a new request");
        Assert.IsTrue(selection.Plan.Transparent);
        StringAssert.Contains("opaque + transparent", selection.Describe());
        Assert.IsFalse(selection.Refresh(Caps()), "an unchanged capability set applies nothing");
    }

    [Test]
    public void TheStatusAlwaysDescribesTheAppliedPlan()
    {
        var selection = new ReflectionSelection();
        selection.Set(ReflectionChoice.Half, ReflectionSurfaces.Transparent, Caps(water: WaterSource.NoMap));
        string before = selection.Describe();
        // Capabilities change, but nobody has refreshed the selection yet: the status keeps describing what is applied.
        Assert.AreEqual(before, selection.Describe());
        selection.Refresh(Caps());
        Assert.AreNotEqual(before, selection.Describe());
    }

    [Test]
    public void AnUnloadedMapTakesTheTransparentWorkBackOut()
    {
        var selection = new ReflectionSelection();
        selection.Set(ReflectionChoice.Full, ReflectionSurfaces.Transparent, Caps());
        Assert.IsTrue(selection.Plan.Transparent);

        Assert.IsTrue(selection.Refresh(Caps(water: WaterSource.NoMap)));
        Assert.IsTrue(selection.Plan.Active);
        Assert.IsFalse(selection.Plan.Transparent);
        Assert.AreEqual(ReflectionFallback.NoMap, selection.Plan.Fallback);

        Assert.IsTrue(selection.Refresh(Caps()), "reload restores the transparent plan");
        Assert.IsTrue(selection.Plan.Transparent);
    }

    [Test]
    public void MaterialAndWaterRendererChangesAreSeenWithoutAProfileSwitch()
    {
        var selection = new ReflectionSelection();
        selection.Set(ReflectionChoice.Half, ReflectionSurfaces.Transparent, Caps());
        Assert.IsTrue(selection.Refresh(Caps(water: WaterSource.NoPass)));
        Assert.AreEqual(ReflectionFallback.NoWaterPass, selection.Plan.Fallback);
        Assert.IsTrue(selection.Refresh(Caps(water: WaterSource.NoWater)));
        Assert.AreEqual(ReflectionFallback.NoWater, selection.Plan.Fallback);
        Assert.IsTrue(selection.Refresh(Caps()));
        Assert.IsTrue(selection.Plan.Transparent);
    }

    [Test]
    public void ProjectionAndStackRoleChangesOnTheSameCameraAreSeen()
    {
        var selection = new ReflectionSelection();
        selection.Set(ReflectionChoice.Half, ReflectionSurfaces.Transparent, Caps());

        Assert.IsTrue(selection.Refresh(Caps(perspective: false)));
        Assert.IsFalse(selection.Plan.Active);
        Assert.AreEqual(ReflectionFallback.Orthographic, selection.Plan.Fallback);
        Assert.IsTrue(selection.Refresh(Caps()));
        Assert.IsTrue(selection.Plan.Transparent);

        Assert.IsTrue(selection.Refresh(Caps(baseCamera: false)));
        Assert.IsFalse(selection.Plan.Active);
        Assert.AreEqual(ReflectionFallback.NotBaseCamera, selection.Plan.Fallback);
        Assert.IsTrue(selection.Refresh(Caps()));
        Assert.IsTrue(selection.Plan.Active);
    }

    [Test]
    public void DuplicateRequestsApplyNothingTwice()
    {
        var selection = new ReflectionSelection();
        Assert.IsTrue(selection.Set(ReflectionChoice.Half, ReflectionSurfaces.Opaque, Caps()));
        Assert.IsFalse(selection.Set(ReflectionChoice.Half, ReflectionSurfaces.Opaque, Caps()));
        Assert.IsTrue(selection.Set(ReflectionChoice.Half, ReflectionSurfaces.Transparent, Caps()));
        Assert.IsFalse(selection.Set(ReflectionChoice.Half, ReflectionSurfaces.Transparent, Caps()));
    }

    [Test]
    public void ARepeatedRequestStillPicksUpCapabilitiesThatChangedInBetween()
    {
        var selection = new ReflectionSelection();
        selection.Set(ReflectionChoice.Half, ReflectionSurfaces.Transparent, Caps(water: WaterSource.NoMap));
        Assert.IsTrue(selection.Set(ReflectionChoice.Half, ReflectionSurfaces.Transparent, Caps()),
            "the same request after the registration must not return early");
        Assert.IsTrue(selection.Plan.Transparent);
    }

    [Test]
    public void ResolutionChangesKeepTheSurfacesAndTheOtherWayRound()
    {
        var selection = new ReflectionSelection();
        selection.Set(ReflectionChoice.Half, ReflectionSurfaces.Transparent, Caps());
        Assert.IsTrue(selection.Set(ReflectionChoice.Full, selection.Surfaces, Caps()));
        Assert.AreEqual(ReflectionChoice.Full, selection.Plan.Resolution);
        Assert.IsTrue(selection.Plan.Transparent);
        Assert.IsTrue(selection.Set(selection.Choice, ReflectionSurfaces.Opaque, Caps()));
        Assert.AreEqual(ReflectionChoice.Full, selection.Plan.Resolution);
        Assert.IsFalse(selection.Plan.Transparent);
    }

    [Test]
    public void OffHalfTransparentOpaqueOffRoundTrip()
    {
        var selection = new ReflectionSelection();
        Assert.AreEqual(ReflectionFallback.Off, selection.Plan.Fallback);

        Assert.IsTrue(selection.Set(ReflectionChoice.Half, ReflectionSurfaces.Opaque, Caps()));
        Assert.IsTrue(selection.Plan.Active);
        Assert.IsFalse(selection.Plan.Transparent);

        Assert.IsTrue(selection.Set(ReflectionChoice.Half, ReflectionSurfaces.Transparent, Caps()));
        Assert.IsTrue(selection.Plan.Transparent);

        Assert.IsTrue(selection.Set(ReflectionChoice.Half, ReflectionSurfaces.Opaque, Caps()));
        Assert.IsTrue(selection.Plan.Active);
        Assert.IsFalse(selection.Plan.Transparent);

        Assert.IsTrue(selection.Set(ReflectionChoice.Off, ReflectionSurfaces.Opaque, Caps()));
        Assert.IsFalse(selection.Plan.Active);
        Assert.AreEqual("SSR off", selection.Describe());
    }

    [Test]
    public void TurningSsrOffWhileTransparentLeavesNoTransparentWork()
    {
        var selection = new ReflectionSelection();
        selection.Set(ReflectionChoice.Half, ReflectionSurfaces.Transparent, Caps());
        Assert.IsTrue(selection.Set(ReflectionChoice.Off, ReflectionSurfaces.Transparent, Caps()));
        Assert.IsFalse(selection.Plan.Active);
        Assert.IsFalse(selection.Plan.Transparent);
        Assert.IsFalse(selection.Refresh(Caps()), "off stays off while capabilities change");
    }

    [Test]
    public void ResetRestoresTheStartState()
    {
        var selection = new ReflectionSelection();
        selection.Set(ReflectionChoice.Full, ReflectionSurfaces.Transparent, Caps());
        selection.Reset();
        Assert.AreEqual(ReflectionChoice.Off, selection.Choice);
        Assert.AreEqual(ReflectionSurfaces.Opaque, selection.Surfaces);
        Assert.AreEqual(ReflectionPlan.Off, selection.Plan);
    }

    private static void AssertOff(ReflectionCapabilities caps, ReflectionFallback reason)
    {
        foreach (var surfaces in new[] { ReflectionSurfaces.Opaque, ReflectionSurfaces.Transparent })
        {
            var plan = ReflectionResolver.Resolve(ReflectionChoice.Half, surfaces, caps);
            Assert.IsFalse(plan.Active);
            Assert.IsFalse(plan.Transparent);
            Assert.AreEqual(reason, plan.Fallback);
        }
    }
}
