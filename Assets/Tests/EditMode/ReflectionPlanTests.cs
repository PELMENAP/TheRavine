using NUnit.Framework;
using TheRavine.Base;

public class ReflectionPlanTests
{
    private static ReflectionCapabilities Caps(bool camera = true, bool perspective = true, bool renderer = true, bool waterPass = true) =>
        new(camera, perspective, renderer, waterPass);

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
        var plan = ReflectionResolver.Resolve(resolution, ReflectionSurfaces.Opaque, Caps(waterPass: true));
        Assert.IsTrue(plan.Active);
        Assert.IsFalse(plan.Transparent, "a water pass alone never turns transparent participation on");
        Assert.AreEqual(ReflectionFallback.None, plan.Fallback);
    }

    [TestCase(ReflectionChoice.Half)]
    [TestCase(ReflectionChoice.Full)]
    public void TransparentNeedsTheWaterPassAndResolutionIsIndependent(ReflectionChoice resolution)
    {
        var plan = ReflectionResolver.Resolve(resolution, ReflectionSurfaces.Transparent, Caps());
        Assert.IsTrue(plan.Active);
        Assert.IsTrue(plan.Transparent);
        var degraded = ReflectionResolver.Resolve(resolution, ReflectionSurfaces.Transparent, Caps(waterPass: false));
        Assert.IsTrue(degraded.Active, "a missing water pass degrades to opaque, not to off");
        Assert.IsFalse(degraded.Transparent);
        Assert.AreEqual(ReflectionFallback.NoWaterPass, degraded.Fallback);
    }

    [Test]
    public void UnsupportedConfigurationsKeepTheEnvironmentPath()
    {
        AssertOff(Caps(camera: false), ReflectionFallback.NoCamera);
        AssertOff(Caps(perspective: false), ReflectionFallback.Orthographic);
        AssertOff(Caps(renderer: false), ReflectionFallback.NoRenderer);
        AssertOff(Caps(renderer: false, waterPass: true), ReflectionFallback.NoRenderer);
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
