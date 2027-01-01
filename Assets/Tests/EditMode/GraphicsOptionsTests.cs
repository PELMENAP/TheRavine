using System.IO;
using NUnit.Framework;
using TheRavine.Base;
using GlobalSettings = TheRavine.Base.GlobalSettings;

[Category("Core")]
public class GraphicsOptionsTests
{
    [Test]
    public void LegacyBinaryPayloadMovesToTheInitialPresetAndKeepsOtherPreferences()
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

        var settings = SaveCodec.Deserialize<GlobalSettings>(buffer.ToArray());
        Assert.AreEqual(0, settings.graphicsVersion);
        settings.NormalizeGraphics();
        Assert.AreEqual((int)GraphicsOptions.Initial, settings.qualityLevel);
        Assert.AreEqual(ControlType.Mobile, settings.controlType);
        Assert.AreEqual(7, settings.grassDensityFactor);
        Assert.AreEqual(1920, settings.resolutionWidth);
        Assert.AreEqual(90, settings.targetFps);
        Assert.AreEqual(0.25f, settings.sfxVolume);
        var reloaded = SaveCodec.Deserialize<GlobalSettings>(SaveCodec.Serialize(settings));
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
        var reloaded = SaveCodec.Deserialize<GlobalSettings>(SaveCodec.Serialize(settings));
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

    [TestCase(0, 0, ScaleChoice.Preset, ToneChoice.Project, AmbientChoice.Off)]
    [TestCase(1, 2, ScaleChoice.Balanced, ToneChoice.AgX, AmbientChoice.Low)]
    [TestCase(2, 3, ScaleChoice.Quality, ToneChoice.AgX, AmbientChoice.Medium)]
    [TestCase(3, 4, ScaleChoice.Native, ToneChoice.AgX, AmbientChoice.High)]
    public void MenuPositionSelectsAStableSaveId(int index, int id, ScaleChoice scale, ToneChoice tone, AmbientChoice ao)
    {
        var settings = new GlobalSettings();
        settings.SelectPreset(GraphicsOptions.FromIndex(index));
        Assert.AreEqual(id, settings.qualityLevel);
        var resolved = new GraphicsOptions(settings);
        Assert.AreEqual(scale, resolved.Scale);
        Assert.AreEqual(tone, resolved.Tone);
        Assert.AreEqual(ao, resolved.Ambient);
        Assert.IsTrue(resolved.Shadows);
        Assert.AreEqual(123f, resolved.ShadowDistance(123f));
        settings.enableShadows = false;
        Assert.AreEqual(0f, new GraphicsOptions(settings).ShadowDistance(123f));
        Assert.AreEqual(ScaleChoice.Preset, settings.scale);
    }

    [TestCase(GraphicsPreset.Low, 1)]
    [TestCase(GraphicsPreset.Medium, 0)]
    [TestCase(GraphicsPreset.High, 0)]
    [TestCase(GraphicsPreset.Ultra, 0)]
    public void UnityQualityIsSelectedByNameOrLeftAlone(GraphicsPreset preset, int index)
    {
        var settings = new GlobalSettings();
        settings.SelectPreset(preset);
        var options = new GraphicsOptions(settings);
        Assert.AreEqual(index, options.QualityIndex(new[] { "Default", "Low" }));
        Assert.AreEqual(1 - index, options.QualityIndex(new[] { "Low", "Default" }));
        Assert.AreEqual(-1, options.QualityIndex(new[] { "Other" }));
        Assert.AreEqual(-1, options.QualityIndex(null));
    }

    [Test]
    public void InvalidInputResolvesLikeLoadWithoutMutatingTheRequest()
    {
        var settings = new GlobalSettings { graphicsVersion = 1, qualityLevel = -2, scale = (ScaleChoice)42,
            tone = (ToneChoice)(-1), ambient = (AmbientChoice)99 };
        var options = new GraphicsOptions(settings);
        Assert.AreEqual(-2, settings.qualityLevel);
        Assert.IsFalse(options.Custom);
        Assert.AreEqual(GraphicsOptions.IndexOf(GraphicsOptions.Initial), GraphicsOptions.IndexOf((GraphicsPreset)42));
        settings.NormalizeGraphics();
        Assert.IsTrue(options.SameAs(new GraphicsOptions(settings)));
    }

    [Test]
    public void CameraAndRendererLossDoNotEraseManualChoices()
    {
        var settings = new GlobalSettings();
        settings.SelectPreset(GraphicsPreset.High);
        settings.ambient = AmbientChoice.SSAO;
        settings.tone = ToneChoice.Neutral;
        var options = new GraphicsOptions(settings);
        Assert.AreEqual(ToneChoice.Project, options.ResolveEffects(false, true, true).Tone);
        Assert.AreEqual(AmbientChoice.Off, options.ResolveEffects(true, false, true).Ambient);
        var unavailable = options.ResolveEffects(true, true, false);
        Assert.AreEqual(AmbientChoice.Off, unavailable.Ambient);
        Assert.AreEqual(ToneChoice.Neutral, unavailable.Tone);
        Assert.IsNotNull(unavailable.Fallback);
        Assert.AreEqual(AmbientChoice.SSAO, options.ResolveEffects(true, true, true).Ambient);
        Assert.AreEqual(AmbientChoice.SSAO, settings.ambient);
    }

    // Run in a disposable Editor checkout. The named assembly owns the runtime URP types.
    [Test]
    public void ReapplyReleaseReenterAndDisposeOwnOneClientBinding()
    {
        var type = System.Type.GetType("ClientGraphics, Assembly-CSharp", true);
        var client = (IClientGraphics)System.Activator.CreateInstance(type);
        object Read(object target, string name) => target.GetType().GetField(name,
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(target);
        int CallbackCount()
        {
            int count = 0;
            foreach (var field in typeof(UnityEngine.Rendering.RenderPipelineManager).GetFields(
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public))
            {
                if (!typeof(System.Delegate).IsAssignableFrom(field.FieldType) || field.GetValue(null) is not System.Delegate callback) continue;
                foreach (var handler in callback.GetInvocationList())
                    if (ReferenceEquals(handler.Target, client)) count++;
            }
            return count;
        }
        var pipeline = Read(client, "pipeline");
        var settings = new GlobalSettings();
        var original = UnityEngine.QualitySettings.renderPipeline;
        int originalLevel = UnityEngine.QualitySettings.GetQualityLevel();
        var clones = new System.Collections.Generic.List<UnityEngine.Object>();
        try
        {
            foreach (var preset in new[] { GraphicsOptions.Initial, GraphicsPreset.Low, GraphicsPreset.Ultra, GraphicsOptions.Initial })
            {
                settings.SelectPreset(preset);
                client.Apply(settings);
                var clone = (UnityEngine.Object)Read(pipeline, "runtime");
                if (clone != null) clones.Add(clone);
                client.Apply(settings.Clone());
                Assert.AreSame(clone, Read(pipeline, "runtime"));
                settings.tone = ToneChoice.Neutral;
                client.Apply(settings);
                Assert.AreSame(clone, Read(pipeline, "runtime"));
            }
            bool headless = UnityEngine.Application.isBatchMode || !GraphicsDeviceAvailability.HasDevice || DedicatedLaunchArgs.Requested;
            Assert.AreEqual(!headless, Read(client, "applied"));
            Assert.AreEqual(headless ? 0 : 2, CallbackCount());
            type.GetMethod("ReleaseWorld").Invoke(client, null);
            foreach (var name in new[] { "world", "lightingCamera", "cameraData", "renderer", "rendererData", "probes", "boundAsset", "waterMaterial", "waterShader", "aoFeature",
                "reflectionFeature", "cacheFeature", "previousAo", "previousReflections" })
                Assert.IsNull(Read(client, name), name);
            client.Apply(settings);
            Assert.AreEqual(headless, Read(client, "released"));
            Assert.AreEqual(headless ? 0 : 2, CallbackCount());
        }
        finally
        {
            client.Dispose();
            client.Dispose();
        }
        client.Apply(settings);
        Assert.IsFalse((bool)Read(client, "applied"));
        Assert.AreEqual(0, CallbackCount());
        Assert.IsNull(Read(pipeline, "runtime"));
        Assert.IsNull(Read(client, "profile"));
        Assert.IsNull(Read(client, "volume"));
        foreach (var clone in clones) Assert.IsTrue(clone == null);
        Assert.AreEqual(originalLevel, UnityEngine.QualitySettings.GetQualityLevel());
        Assert.AreSame(original, UnityEngine.QualitySettings.renderPipeline);
    }
}
