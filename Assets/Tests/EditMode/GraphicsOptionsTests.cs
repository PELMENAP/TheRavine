using System.IO;
using MemoryPack;
using NUnit.Framework;
using TheRavine.Base;
using GlobalSettings = TheRavine.Base.GlobalSettings;

public class GraphicsOptionsTests
{
    [Test]
    public void LegacyMemoryPackPayloadMovesToTheInitialPresetAndKeepsOtherPreferences()
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write((byte)16);
        writer.Write(2);
        writer.Write(true);
        writer.Write(true);
        writer.Write(false);
        writer.Write((int)ControlType.Mobile);
        writer.Write(false);
        writer.Write(true);
        writer.Write(7);
        writer.Write(false);
        writer.Write(1920);
        writer.Write(1080);
        writer.Write(true);
        writer.Write(90);
        writer.Write(1f);
        writer.Write(0.5f);
        writer.Write(0.25f);

        var settings = MemoryPackSerializer.Deserialize<GlobalSettings>(buffer.ToArray());
        Assert.AreEqual(0, settings.graphicsVersion);
        settings.NormalizeGraphics();
        Assert.AreEqual((int)GraphicsOptions.Initial, settings.qualityLevel);
        Assert.AreEqual(ControlType.Mobile, settings.controlType);
        Assert.AreEqual(7, settings.grassDensityFactor);
        Assert.AreEqual(1920, settings.resolutionWidth);
        Assert.AreEqual(90, settings.targetFps);
        Assert.AreEqual(0.25f, settings.sfxVolume);
        var reloaded = MemoryPackSerializer.Deserialize<GlobalSettings>(MemoryPackSerializer.Serialize(settings));
        reloaded.NormalizeGraphics();
        Assert.IsTrue(settings.Equals(reloaded));
    }

    [TestCase(-1, GraphicsPreset.Low)]
    [TestCase(0, GraphicsPreset.Low)]
    [TestCase(1, GraphicsPreset.Medium)]
    [TestCase(2, GraphicsPreset.Medium)]
    [TestCase(int.MaxValue, GraphicsPreset.Medium)]
    public void VersionZeroIndicesBecomeLowOrMedium(int level, GraphicsPreset expected)
    {
        var settings = new GlobalSettings { qualityLevel = level, musicVolume = 0.3f, grassDensityFactor = 10 };
        settings.NormalizeGraphics();
        var once = settings.Clone();
        settings.NormalizeGraphics();
        Assert.IsTrue(once.Equals(settings));
        Assert.AreEqual(GraphicsOptions.Version, settings.graphicsVersion);
        Assert.AreEqual(0.3f, settings.musicVolume);
        Assert.AreEqual(10, settings.grassDensityFactor);
        Assert.AreEqual(expected, new GraphicsOptions(settings).Preset);
    }

    [Test]
    public void LowKeepsTheProjectToneAndTheScaleOfTheAsset()
    {
        var settings = new GlobalSettings();
        settings.SelectPreset(GraphicsPreset.Low);
        var options = new GraphicsOptions(settings);
        Assert.AreEqual(ToneChoice.Project, options.Tone);
        Assert.AreEqual(AmbientChoice.Off, options.Ambient);
        Assert.AreEqual(0.9f, options.RenderScale(0.9f, true));
    }

    [TestCase(GraphicsPreset.Low, 0)]
    [TestCase(GraphicsPreset.Medium, 10)]
    [TestCase(GraphicsPreset.High, 16)]
    [TestCase(GraphicsPreset.Ultra, 24)]
    public void ShoreReflectionStepsGrowWithThePreset(GraphicsPreset preset, int steps)
    {
        var settings = new GlobalSettings();
        settings.SelectPreset(preset);
        Assert.AreEqual(steps, new GraphicsOptions(settings).WaterSteps);
    }

    [Test]
    public void TheRemovedPresetBecomesMediumAndKeepsItsOverrides()
    {
        var settings = new GlobalSettings { graphicsVersion = 1, qualityLevel = 1, tone = ToneChoice.Project, ambient = AmbientChoice.Off };
        settings.NormalizeGraphics();
        var options = new GraphicsOptions(settings);
        Assert.AreEqual(GraphicsPreset.Medium, options.Preset);
        Assert.AreEqual(ToneChoice.Project, options.Tone);
        Assert.AreEqual(AmbientChoice.Off, options.Ambient);
    }

    [TestCase(GraphicsPreset.Medium, AmbientChoice.Low, 0.75f)]
    [TestCase(GraphicsPreset.High, AmbientChoice.Medium, 0.85f)]
    [TestCase(GraphicsPreset.Ultra, AmbientChoice.High, 1f)]
    public void ProfilesSurviveReloadAndHaveNativeFallback(GraphicsPreset preset, AmbientChoice ao, float scale)
    {
        var settings = new GlobalSettings();
        settings.SelectPreset(preset);
        var reloaded = MemoryPackSerializer.Deserialize<GlobalSettings>(MemoryPackSerializer.Serialize(settings));
        reloaded.NormalizeGraphics();
        var options = new GraphicsOptions(reloaded);
        Assert.AreEqual(preset, options.Preset);
        Assert.AreEqual(ToneChoice.AgX, options.Tone);
        Assert.AreEqual(ao, options.Ambient);
        Assert.AreEqual(scale, options.RenderScale(0.9f, true));
        Assert.AreEqual(1f, options.RenderScale(0.9f, false));
    }

    [Test]
    public void AllMenuEntriesRoundTripIndependentlyOfUnityQualityIndices()
    {
        for (int i = 0; i < GraphicsOptions.Labels.Count; i++)
            Assert.AreEqual(i, GraphicsOptions.IndexOf(GraphicsOptions.FromIndex(i)));
        Assert.AreEqual(GraphicsOptions.Initial, GraphicsOptions.FromIndex(-1));
        Assert.AreEqual(GraphicsOptions.Initial, GraphicsOptions.FromIndex(GraphicsOptions.Labels.Count));
    }

    [Test]
    public void InvalidSavedValuesFallBackToTheInitialPreset()
    {
        var settings = new GlobalSettings
        {
            graphicsVersion = GraphicsOptions.Version, qualityLevel = -1,
            scale = (ScaleChoice)42, tone = (ToneChoice)(-2), ambient = (AmbientChoice)99
        };
        settings.NormalizeGraphics();
        var original = new GlobalSettings();
        original.NormalizeGraphics();
        Assert.IsTrue(original.Equals(settings));
    }

    [Test]
    public void OverridesAreIndependentAndAreClearedOnPresetChange()
    {
        var settings = new GlobalSettings();
        settings.SelectPreset(GraphicsPreset.High);
        var original = settings.Clone();
        Assert.IsTrue(GraphicsOptions.TrySet(settings, "tone", "aces"));
        Assert.IsFalse(settings.Equals(original));
        Assert.IsTrue(GraphicsOptions.TrySet(settings, "ao", "off"));
        Assert.IsTrue(GraphicsOptions.TrySet(settings, "scale", "performance"));
        var options = new GraphicsOptions(settings.Clone());
        Assert.AreEqual(ToneChoice.ACES, options.Tone);
        Assert.AreEqual(AmbientChoice.Off, options.Ambient);
        Assert.AreEqual(0.67f, options.RenderScale(1f, true));
        settings.SelectPreset(GraphicsPreset.High);
        Assert.IsTrue(settings.Equals(original));
    }

    [TestCase("ao", "high")]
    [TestCase("scale", "42")]
    [TestCase("tone", "2")]
    [TestCase("tone", "neutral,aces")]
    [TestCase("scale", "unknown")]
    [TestCase("unknown", "off")]
    public void InvalidCommandsLeaveLowUnchanged(string key, string value)
    {
        var settings = new GlobalSettings();
        settings.SelectPreset(GraphicsPreset.Low);
        var before = settings.Clone();
        Assert.IsFalse(GraphicsOptions.TrySet(settings, key, value));
        Assert.IsTrue(before.Equals(settings));
    }
}
