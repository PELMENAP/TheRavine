using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TheRavine.Base;
using UnityEngine;
using UnityEngine.TestTools;
using GlobalSettings = TheRavine.Base.GlobalSettings;

[Category("Regression")]
public class GlobalSettingsHandoverTests
{
    private sealed class GatedStorage : IAsyncPersistentStorage
    {
        public GlobalSettings Stored;
        public int Saves, Reads;
        public readonly List<UniTaskCompletionSource> Writes = new();
        public UniTaskCompletionSource ReadGate;
        public bool GateWrites;
        public int FailWrites;

        public async UniTask SaveAsync<T>(string key, T data, CancellationToken ct = default)
        {
            Saves++;
            var gate = new UniTaskCompletionSource();
            Writes.Add(gate);
            if (GateWrites) await gate.Task;
            if (FailWrites > 0)
            {
                FailWrites--;
                throw new InvalidOperationException("disk full");
            }
            Stored = ((GlobalSettings)(object)data).Clone();
        }

        public async UniTask<T> LoadAsync<T>(string key, CancellationToken ct = default)
        {
            if (ReadGate != null) await ReadGate.Task;
            Reads++;
            return (T)(object)Stored?.Clone();
        }

        public async UniTask<bool> ExistsAsync(string key, CancellationToken ct = default)
        {
            if (ReadGate != null) await ReadGate.Task;
            return Stored != null;
        }

        public UniTask DeleteAsync(string key, CancellationToken ct = default) => UniTask.CompletedTask;

        public void ReleaseWrite(int index) => Writes[index].TrySetResult();
    }

    private SettingsLedger _ledger;
    private GatedStorage _storage;
    private RavineLogger _logger;
    private LogType _previousFilter;

    [SetUp]
    public void SetUp()
    {
        _previousFilter = Debug.unityLogger.filterLogType;
        Debug.unityLogger.filterLogType = LogType.Warning;
        _ledger = new SettingsLedger();
        _storage = new GatedStorage();
        _logger = new RavineLogger(null, "settings-handover-test.log");
    }

    [TearDown]
    public void TearDown()
    {
        Debug.unityLogger.filterLogType = _previousFilter;
        _logger?.Dispose();
    }

    private GlobalSettingsController NewController() => new(_storage, _logger, null, _ledger, applyDisplay: false);

    private static async Task Settle()
    {
        for (int i = 0; i < 40; i++) await Task.Yield();
    }

    private async Task ReleaseAll()
    {
        for (int i = 0; i < 60; i++)
        {
            for (int w = 0; w < _storage.Writes.Count; w++) _storage.ReleaseWrite(w);
            await Task.Yield();
        }
    }

    [Test]
    public async Task APresetOfTheOldOwnerAndAnFpsEditOfTheNewOneAreBothAppliedAndStored()
    {
        _storage.GateWrites = true;
        var a = NewController();
        a.Update(s => { s.SelectPreset(GraphicsPreset.Ultra); s.masterVolume = 0.25f; });
        a.Dispose();

        var b = NewController();
        Assert.AreEqual((int)GraphicsPreset.Ultra, b.GetCurrent().qualityLevel);

        b.Update(s => s.targetFps = 120);
        Assert.AreEqual((int)GraphicsPreset.Ultra, b.GetCurrent().qualityLevel);
        Assert.AreEqual(120, b.GetCurrent().targetFps);
        Assert.AreEqual(0.25f, b.GetCurrent().masterVolume);

        await ReleaseAll();

        Assert.AreEqual((int)GraphicsPreset.Ultra, _storage.Stored.qualityLevel);
        Assert.AreEqual(120, _storage.Stored.targetFps);
        Assert.AreEqual(0.25f, _storage.Stored.masterVolume);
        b.Dispose();
    }

    [Test]
    public async Task WithoutANewerEditTheReplacementKeepsAndStoresTheOldSelection()
    {
        _storage.GateWrites = true;
        var a = NewController();
        a.Update(s => s.SelectPreset(GraphicsPreset.High));
        a.Dispose();
        var b = NewController();

        Assert.AreEqual((int)GraphicsPreset.High, b.GetCurrent().qualityLevel);
        await ReleaseAll();

        Assert.AreEqual((int)GraphicsPreset.High, _storage.Stored.qualityLevel);
        Assert.AreEqual((int)GraphicsPreset.High, b.GetCurrent().qualityLevel);
        b.Dispose();
    }

    [Test]
    public async Task ADelayedWriteOfTheOldOwnerIsStoredFirstAndTheNewerSelectionReplacesIt()
    {
        _storage.GateWrites = true;
        var a = NewController();
        a.Update(s => s.targetFps = 30);
        await Settle();
        var b = NewController();
        b.Update(s => s.targetFps = 120);
        await Settle();

        await ReleaseAll();

        Assert.AreEqual(120, _storage.Stored.targetFps);
        Assert.AreEqual(120, b.GetCurrent().targetFps);
        a.Dispose();
        b.Dispose();
    }

    [Test]
    public async Task AResetAcceptedLastReplacesEveryFieldAndIsStored()
    {
        _storage.GateWrites = true;
        var a = NewController();
        a.Update(s => { s.SelectPreset(GraphicsPreset.Ultra); s.vSync = true; });
        a.Dispose();
        var b = NewController();

        Task reset = b.ResetToDefaultAsync().AsTask();
        await ReleaseAll();
        await reset;

        Assert.AreEqual((int)GraphicsOptions.Initial, _storage.Stored.qualityLevel);
        Assert.IsFalse(_storage.Stored.vSync);
        Assert.IsFalse(b.GetCurrent().vSync);
        b.Dispose();
    }

    [Test]
    public async Task AnEditAcceptedAfterAResetKeepsTheResetForTheOtherFields()
    {
        var a = NewController();
        a.Update(s => { s.SelectPreset(GraphicsPreset.Ultra); s.targetFps = 30; });
        await Settle();
        await a.ResetToDefaultAsync();
        a.Update(s => s.targetFps = 120);
        await Settle();

        Assert.AreEqual((int)GraphicsOptions.Initial, _storage.Stored.qualityLevel);
        Assert.AreEqual(120, _storage.Stored.targetFps);
        a.Dispose();
    }

    [Test]
    public async Task ASliderWaitingForItsDebounceIsWrittenWhenTheOwnerIsDisposed()
    {
        var a = NewController();
        a.Update(s => s.musicVolume = 0.1f, persist: false);
        Assert.AreEqual(0, _storage.Saves);

        a.Dispose();
        await Settle();

        Assert.AreEqual(0.1f, _storage.Stored.musicVolume);
    }

    [Test]
    public async Task ALateFlushOfTheOldOwnerStoresTheNewestSelectionAndNeverAnOlderOne()
    {
        var a = NewController();
        a.Update(s => s.sfxVolume = 0.2f, persist: false);
        a.Dispose();
        var b = NewController();
        b.Update(s => s.sfxVolume = 0.9f);
        await Settle();

        await a.SaveAsync();
        await Settle();

        Assert.AreEqual(0.9f, _storage.Stored.sfxVolume);
        Assert.AreEqual(0.9f, b.GetCurrent().sfxVolume);
        b.Dispose();
    }

    [Test]
    public async Task AnEditAcceptedByADisposedOwnerIsIgnored()
    {
        var a = NewController();
        a.Dispose();
        a.Update(s => s.targetFps = 15);
        await Settle();

        Assert.IsNull(_storage.Stored);
        Assert.IsFalse(_ledger.HasAccepted);
    }

    [Test]
    public async Task AFailedWriteIsRetriedByTheReplacementFromTheLedger()
    {
        _storage.FailWrites = 2;
        LogAssert.Expect(LogType.Error, new Regex("disk full"));
        LogAssert.Expect(LogType.Error, new Regex("disk full"));
        var a = NewController();
        a.Update(s => s.SelectPreset(GraphicsPreset.Medium));
        await Settle();
        Assert.IsNull(_storage.Stored);
        a.Dispose();
        await Settle();
        Assert.IsNull(_storage.Stored);

        var b = NewController();
        await Settle();

        Assert.AreEqual((int)GraphicsPreset.Medium, _storage.Stored.qualityLevel);
        b.Dispose();
    }

    [Test]
    public async Task EditsMadeBeforeTheFirstLoadAreAppliedToTheStoredSettingsAndNothingIsWrittenBeforeIt()
    {
        _storage.Stored = new GlobalSettings { graphicsVersion = GraphicsOptions.Version, targetFps = 30, vSync = true };
        _storage.Stored.SelectPreset(GraphicsPreset.Medium);
        _storage.ReadGate = new UniTaskCompletionSource();

        var a = NewController();
        a.Update(s => s.targetFps = 120);
        await Settle();
        Assert.AreEqual(0, _storage.Saves);

        _storage.ReadGate.TrySetResult();
        await Settle();

        Assert.AreEqual((int)GraphicsPreset.Medium, a.GetCurrent().qualityLevel);
        Assert.AreEqual(120, a.GetCurrent().targetFps);
        Assert.IsTrue(a.GetCurrent().vSync);
        Assert.AreEqual((int)GraphicsPreset.Medium, _storage.Stored.qualityLevel);
        Assert.AreEqual(120, _storage.Stored.targetFps);
        a.Dispose();
    }

    [Test]
    public async Task AResetBeforeTheFirstLoadWinsOverTheStoredSettings()
    {
        _storage.Stored = new GlobalSettings { graphicsVersion = GraphicsOptions.Version, targetFps = 30 };
        _storage.Stored.SelectPreset(GraphicsPreset.Ultra);
        _storage.ReadGate = new UniTaskCompletionSource();

        var a = NewController();
        Task reset = a.ResetToDefaultAsync().AsTask();
        _storage.ReadGate.TrySetResult();
        await reset;
        await Settle();

        Assert.AreEqual((int)GraphicsOptions.Initial, a.GetCurrent().qualityLevel);
        Assert.AreEqual((int)GraphicsOptions.Initial, _storage.Stored.qualityLevel);
        a.Dispose();
    }

    [Test]
    public async Task QuitDuringInitialReadFlushesSliderAndPreservesStoredFields()
    {
        _storage.Stored = new GlobalSettings { graphicsVersion = GraphicsOptions.Version, targetFps = 45 };
        _storage.ReadGate = new UniTaskCompletionSource();
        _storage.GateWrites = true;
        using var settings = NewController();
        settings.Update(s => s.masterVolume = 0.25f, persist: false);
        var flush = settings.FlushAsync();
        Assert.AreEqual(UniTaskStatus.Pending, flush.Status);
        Assert.AreEqual(0, _storage.Saves);
        _storage.ReadGate.TrySetResult();
        await ReleaseAll();
        Assert.IsTrue(await flush);
        Assert.AreEqual(45, _storage.Stored.targetFps);
        Assert.AreEqual(0.25f, _storage.Stored.masterVolume);
        Assert.AreEqual(0, _ledger.Writes.Pending);
    }

    [Test]
    public async Task QuitWaitsForOldWriteAndStoresLaterDebouncedEdit()
    {
        _storage.GateWrites = true;
        using var settings = NewController();
        settings.Update(s => s.targetFps = 45);
        settings.Update(s => s.targetFps = 90, persist: false);
        var flush = settings.FlushAsync();
        Assert.AreEqual(UniTaskStatus.Pending, flush.Status);
        await ReleaseAll();
        Assert.IsTrue(await flush);
        Assert.AreEqual(90, _storage.Stored.targetFps);
        Assert.IsFalse(_ledger.HasUnstored);
    }

    [Test]
    public async Task AControllerDisposedBeforeItsLoadStoresNothing()
    {
        _storage.Stored = new GlobalSettings { graphicsVersion = GraphicsOptions.Version, targetFps = 30 };
        _storage.ReadGate = new UniTaskCompletionSource();
        var a = NewController();
        a.Update(s => s.targetFps = 120);
        a.Dispose();
        _storage.ReadGate.TrySetResult();
        await Settle();

        Assert.AreEqual(0, _storage.Saves);
        Assert.AreEqual(30, _storage.Stored.targetFps);
        Assert.IsFalse(_ledger.HasAccepted);
    }

    [Test]
    public async Task FpsEditPreservesThePreviousControllersPendingUltraProfile()
    {
        _storage.GateWrites = true;
        using (var first = NewController())
            first.Update(s => { s.SelectPreset(GraphicsPreset.Ultra); s.masterVolume = 0.25f; });

        using var second = NewController();
        second.Update(s => s.targetFps = 120);
        Assert.AreEqual((int)GraphicsPreset.Ultra, second.GetCurrent().qualityLevel);
        Assert.AreEqual(1, _storage.Saves);
        _storage.GateWrites = false;
        _storage.ReleaseWrite(0);
        Assert.IsTrue(await second.SaveAsync());
        Assert.AreEqual((int)GraphicsPreset.Ultra, _storage.Stored.qualityLevel);
        Assert.AreEqual(120, _storage.Stored.targetFps);
        Assert.AreEqual(0.25f, _storage.Stored.masterVolume);
        Assert.AreEqual(2, _storage.Saves);
    }

    [Test]
    public async Task FirstReadSurvivesSceneChangeAndAppliesEachEditOnce()
    {
        _storage.Stored = new GlobalSettings();
        _storage.Stored.SelectPreset(GraphicsPreset.Ultra);
        _storage.Stored.vSync = true;
        _storage.Stored.targetFps = 30;
        _storage.ReadGate = new UniTaskCompletionSource();
        int calls = 0;
        using (var first = NewController())
            first.Update(s => { calls++; s.musicVolume = 0.2f; }, persist: false);
        using var second = NewController();
        second.Update(s => s.targetFps = 60);
        second.Update(s => s.tone = ToneChoice.Neutral);
        Assert.AreEqual(0, _storage.Saves);

        _storage.ReadGate.TrySetResult();
        Assert.IsTrue(await second.SaveAsync());
        Assert.AreEqual(1, _storage.Reads);
        Assert.AreEqual(1, calls);
        Assert.AreEqual((int)GraphicsPreset.Ultra, _storage.Stored.qualityLevel);
        Assert.AreEqual(60, _storage.Stored.targetFps);
        Assert.AreEqual(0.2f, _storage.Stored.musicVolume);
        Assert.IsTrue(_storage.Stored.vSync);
        Assert.AreEqual(ToneChoice.Neutral, _storage.Stored.tone);
        Assert.IsTrue(second.GetCurrent().Equals(_storage.Stored));
    }

    [Test]
    public async Task ReplacementFlushesAnEarlyEditEvenWithoutNewInput()
    {
        _storage.Stored = new GlobalSettings();
        _storage.Stored.SelectPreset(GraphicsPreset.Ultra);
        _storage.ReadGate = new UniTaskCompletionSource();
        using (var first = NewController())
            first.Update(s => s.musicVolume = 0.3f, persist: false);
        using var second = NewController();
        _storage.ReadGate.TrySetResult();
        await Settle();
        Assert.AreEqual(1, _storage.Reads);
        Assert.AreEqual(1, _storage.Saves);
        Assert.AreEqual(0.3f, _storage.Stored.musicVolume);
        Assert.AreEqual((int)GraphicsPreset.Ultra, second.GetCurrent().qualityLevel);
    }

    [Test]
    public async Task ResetDuringLoadReplacesEarlierEditsAndKeepsLaterOnes()
    {
        _storage.Stored = new GlobalSettings();
        _storage.Stored.SelectPreset(GraphicsPreset.Ultra);
        _storage.ReadGate = new UniTaskCompletionSource();
        using var controller = NewController();
        controller.Update(s => s.vSync = true);
        var reset = controller.ResetToDefaultAsync();
        controller.Update(s => s.targetFps = 120);
        _storage.ReadGate.TrySetResult();
        await reset;
        Assert.AreEqual((int)GraphicsOptions.Initial, _storage.Stored.qualityLevel);
        Assert.IsFalse(_storage.Stored.vSync);
        Assert.AreEqual(120, _storage.Stored.targetFps);
    }

    [Test]
    public async Task LateFlushCannotRestoreAnOldSnapshot()
    {
        var old = NewController();
        old.Update(s => s.musicVolume = 0.4f, persist: false);
        old.Dispose();
        using var current = NewController();
        current.Update(s => s.musicVolume = 0.1f);
        await old.SaveAsync();
        Assert.AreEqual(0.1f, _storage.Stored.musicVolume);
    }

    [Test]
    public async Task ManualChoicesSurviveSaveAndHandoverWithoutBakingInDefaults()
    {
        using var first = NewController();
        await first.WhenReady();
        first.Update(s =>
        {
            s.SelectPreset(GraphicsPreset.High);
            s.enableShadows = false;
            GraphicsOptions.TrySet(s, "scale", "performance");
            GraphicsOptions.TrySet(s, "ao", "ssao");
        }, persist: false);
        Assert.IsTrue(await first.SaveAsync());
        using var second = NewController();
        var stored = _storage.Stored;
        Assert.AreEqual(3, stored.qualityLevel);
        Assert.AreEqual(ScaleChoice.Performance, stored.scale);
        Assert.AreEqual(ToneChoice.Preset, stored.tone);
        Assert.AreEqual(AmbientChoice.SSAO, stored.ambient);
        Assert.IsFalse(stored.enableShadows);
        Assert.IsTrue(stored.Equals(second.GetCurrent()));
    }
}
