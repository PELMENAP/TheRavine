using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TheRavine.Base;

public class GlobalSettingsHandoverTests
{
    private sealed class Storage : IAsyncPersistentStorage
    {
        public GlobalSettings Stored = new() { graphicsVersion = GraphicsOptions.Version };
        public UniTaskCompletionSource ReadGate, WriteGate;
        public int Reads, Writes;

        public async UniTask SaveAsync<T>(string key, T data, CancellationToken ct = default)
        {
            Writes++;
            if (WriteGate != null) await WriteGate.Task;
            Stored = ((GlobalSettings)(object)data).Clone();
        }

        public async UniTask<T> LoadAsync<T>(string key, CancellationToken ct = default)
        {
            Reads++;
            if (ReadGate != null) await ReadGate.Task;
            return (T)(object)Stored.Clone();
        }

        public UniTask<bool> ExistsAsync(string key, CancellationToken ct = default) => UniTask.FromResult(true);
        public UniTask DeleteAsync(string key, CancellationToken ct = default) => UniTask.CompletedTask;
    }

    private SettingsWriteSequencer _writes;
    private Storage _storage;
    private RavineLogger _logger;

    [SetUp]
    public void SetUp()
    {
        _writes = new SettingsWriteSequencer();
        _storage = new Storage();
        _logger = new RavineLogger(null, "settings-handover-test.log");
    }

    private GlobalSettingsController Controller() => new(_storage, _logger, null, _writes, applyDisplay: false);

    [Test]
    public async Task FpsEditPreservesThePreviousControllersPendingUltraProfile()
    {
        _storage.WriteGate = new UniTaskCompletionSource();
        using (var first = Controller())
            first.Update(s => { s.SelectPreset(GraphicsPreset.Ultra); s.masterVolume = 0.25f; });

        using var second = Controller();
        second.Update(s => s.targetFps = 120);
        Assert.AreEqual((int)GraphicsPreset.Ultra, second.GetCurrent().qualityLevel);
        Assert.AreEqual(1, _storage.Writes);
        _storage.WriteGate.TrySetResult();
        Assert.IsTrue(await second.SaveAsync());
        Assert.AreEqual((int)GraphicsPreset.Ultra, _storage.Stored.qualityLevel);
        Assert.AreEqual(120, _storage.Stored.targetFps);
        Assert.AreEqual(0.25f, _storage.Stored.masterVolume);
        Assert.AreEqual(2, _storage.Writes);
    }

    [Test]
    public async Task FirstReadSurvivesSceneChangeAndAppliesEachEditOnce()
    {
        _storage.Stored.SelectPreset(GraphicsPreset.Ultra);
        _storage.Stored.vSync = true;
        _storage.Stored.targetFps = 30;
        _storage.ReadGate = new UniTaskCompletionSource();
        int calls = 0;
        using (var first = Controller())
            first.Update(s => { calls++; s.musicVolume = 0.2f; }, persist: false);
        using var second = Controller();
        second.Update(s => s.targetFps = 60); // Same as the placeholder, different from storage.
        second.Update(s => s.tone = ToneChoice.Neutral);
        Assert.AreEqual(0, _storage.Writes);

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
    public async Task ResetDuringLoadReplacesEarlierEditsAndKeepsLaterOnes()
    {
        _storage.Stored.SelectPreset(GraphicsPreset.Ultra);
        _storage.ReadGate = new UniTaskCompletionSource();
        using var controller = Controller();
        controller.Update(s => s.vSync = true);
        var reset = controller.ResetToDefaultAsync();
        controller.Update(s => s.targetFps = 120);
        _storage.ReadGate.TrySetResult();
        await reset;
        Assert.AreEqual((int)GraphicsPreset.Default, _storage.Stored.qualityLevel);
        Assert.IsFalse(_storage.Stored.vSync);
        Assert.AreEqual(120, _storage.Stored.targetFps);
    }

    [Test]
    public async Task LateFlushCannotRestoreAnOldSnapshot()
    {
        var old = Controller();
        old.Update(s => s.musicVolume = 0.4f, persist: false);
        old.Dispose();
        using var current = Controller();
        current.Update(s => s.musicVolume = 0.1f);
        await old.SaveAsync();
        Assert.AreEqual(0.1f, _storage.Stored.musicVolume);
    }
}
