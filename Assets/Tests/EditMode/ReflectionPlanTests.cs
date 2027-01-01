using NUnit.Framework;
using TheRavine.Base;

[Category("Core")]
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
    [TestCase(WaterSource.PassDisabled, ReflectionFallback.WaterPassDisabled)]
    [TestCase(WaterSource.QueueOutOfRange, ReflectionFallback.WaterQueue)]
    [TestCase(WaterSource.LayerExcluded, ReflectionFallback.WaterLayer)]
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

    private static WaterPassFacts Facts(bool map = true, bool renderer = true, bool hasPass = true, bool passEnabled = true,
        int queue = 3000, bool layer = true) => new(map, renderer, hasPass, passEnabled, queue, layer);

    [TestCase("DepthNormals", true)]
    [TestCase("DepthNormalsOnly", true)]
    [TestCase("UniversalForward", false)]
    [TestCase("ShadowCaster", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void OnlyTheTagsOfTheUrpDepthNormalPassAreAccepted(string lightMode, bool accepted) =>
        Assert.AreEqual(accepted, WaterEligibility.AcceptsLightMode(lightMode));

    [TestCase("DepthNormals", WaterEligibility.Tag.DepthNormals)]
    [TestCase("DepthNormalsOnly", WaterEligibility.Tag.DepthNormalsOnly)]
    [TestCase("UniversalForward", WaterEligibility.Tag.None)]
    [TestCase("depthnormals", WaterEligibility.Tag.None)]
    [TestCase(null, WaterEligibility.Tag.None)]
    public void TheShaderTagClassificationMatchesTheAcceptedSet(string lightMode, WaterEligibility.Tag expected)
    {
        Assert.AreEqual(expected, WaterEligibility.Classify(lightMode));
        Assert.AreEqual(expected != WaterEligibility.Tag.None, WaterEligibility.AcceptsLightMode(lightMode));
    }

    [TestCase(2000, false)]
    [TestCase(2500, false)]
    [TestCase(2501, true)]
    [TestCase(3000, true)]
    [TestCase(5000, true)]
    [TestCase(5001, false)]
    public void TheTransparentQueueRangeIsTheUrpOne(int queue, bool inRange) =>
        Assert.AreEqual(inRange ? WaterSource.Ready : WaterSource.QueueOutOfRange, WaterEligibility.Evaluate(Facts(queue: queue)));

    [Test]
    public void EachMissingFactNamesItsOwnReasonInOrder()
    {
        Assert.AreEqual(WaterSource.Ready, WaterEligibility.Evaluate(Facts()));
        Assert.AreEqual(WaterSource.NoMap, WaterEligibility.Evaluate(Facts(map: false, renderer: false)));
        Assert.AreEqual(WaterSource.NoWater, WaterEligibility.Evaluate(Facts(renderer: false)));
        Assert.AreEqual(WaterSource.NoPass, WaterEligibility.Evaluate(Facts(hasPass: false, passEnabled: false)),
            "a material whose passes carry no accepted LightMode is not eligible, whatever its pass names are");
        Assert.AreEqual(WaterSource.PassDisabled, WaterEligibility.Evaluate(Facts(passEnabled: false)));
        Assert.AreEqual(WaterSource.QueueOutOfRange, WaterEligibility.Evaluate(Facts(queue: 2000)));
        Assert.AreEqual(WaterSource.LayerExcluded, WaterEligibility.Evaluate(Facts(layer: false)));
    }

    [Test]
    public void ADisabledPassOnTheSameMaterialTakesTheTransparentWorkOutAndBack()
    {
        var selection = new ReflectionSelection();
        selection.Set(ReflectionChoice.Half, ReflectionSurfaces.Transparent, Caps(water: WaterEligibility.Evaluate(Facts())));
        Assert.IsTrue(selection.Plan.Transparent);

        Assert.IsTrue(selection.Refresh(Caps(water: WaterEligibility.Evaluate(Facts(passEnabled: false)))));
        Assert.IsTrue(selection.Plan.Active);
        Assert.IsFalse(selection.Plan.Transparent);
        Assert.AreEqual(ReflectionFallback.WaterPassDisabled, selection.Plan.Fallback);
        StringAssert.Contains("disabled", selection.Describe());
        Assert.AreEqual(ReflectionSurfaces.Transparent, selection.Surfaces, "the request is kept through the fallback");

        Assert.IsFalse(selection.Set(ReflectionChoice.Half, ReflectionSurfaces.Transparent, Caps(water: WaterEligibility.Evaluate(Facts(passEnabled: false)))),
            "a duplicate request reads the state again and changes nothing while it is still disabled");
        Assert.IsTrue(selection.Set(ReflectionChoice.Half, ReflectionSurfaces.Transparent, Caps(water: WaterEligibility.Evaluate(Facts()))),
            "a duplicate request after the pass is enabled again restores the transparent plan");
        Assert.IsTrue(selection.Plan.Transparent);
    }

    [Test]
    public void AnOpaqueQueueOverrideAndAnIncompatibleTagFallBackAndRecover()
    {
        var selection = new ReflectionSelection();
        selection.Set(ReflectionChoice.Full, ReflectionSurfaces.Transparent, Caps(water: WaterEligibility.Evaluate(Facts())));

        Assert.IsTrue(selection.Refresh(Caps(water: WaterEligibility.Evaluate(Facts(queue: 2000)))));
        Assert.AreEqual(ReflectionFallback.WaterQueue, selection.Plan.Fallback);
        Assert.IsTrue(selection.Refresh(Caps(water: WaterEligibility.Evaluate(Facts(hasPass: false, passEnabled: false)))));
        Assert.AreEqual(ReflectionFallback.NoWaterPass, selection.Plan.Fallback);
        Assert.IsTrue(selection.Refresh(Caps(water: WaterEligibility.Evaluate(Facts()))));
        Assert.IsTrue(selection.Plan.Transparent);
        Assert.AreEqual(ReflectionChoice.Full, selection.Plan.Resolution);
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

    [Test]
    public void RendererReplacementRestoresTheRequestedSurfaces()
    {
        var selection = new ReflectionSelection();
        selection.Set(ReflectionChoice.Full, ReflectionSurfaces.Transparent, Caps());
        Assert.IsTrue(selection.Refresh(Caps(renderer: false)));
        Assert.IsFalse(selection.Plan.Active);
        Assert.IsTrue(selection.Refresh(Caps()));
        Assert.IsTrue(selection.Plan.Transparent);
        Assert.AreEqual(ReflectionChoice.Full, selection.Plan.Resolution);
        Assert.IsFalse(selection.Refresh(Caps()));
    }
}
