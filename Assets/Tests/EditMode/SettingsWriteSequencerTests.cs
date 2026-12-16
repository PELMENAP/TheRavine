using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using TheRavine.Base;

// Controlled completion order for the writes of two global settings controllers that replace each other.
public class SettingsWriteSequencerTests
{
    private string _stored = "none";
    private SettingsWriteSequencer _writes;

    [SetUp]
    public void SetUp()
    {
        _stored = "none";
        _writes = new SettingsWriteSequencer();
    }

    // A write that stores its value only when the test releases it, like an encryption still running on a worker.
    private Task<bool> Write(string value, TaskCompletionSource<bool> release)
    {
        long ticket = _writes.Accept();
        return _writes.WriteAsync(ticket, async () =>
        {
            await release.Task;
            _stored = value;
            return true;
        });
    }

    private async Task<string> Load(CancellationToken ct = default)
    {
        await _writes.WhenIdleAsync(ct);
        return _stored;
    }

    private static TaskCompletionSource<bool> Gate() => new TaskCompletionSource<bool>();

    [Test]
    public async Task ADelayedWriteIsStoredBeforeTheReplacementLoadsWithoutANewerEdit()
    {
        var release = Gate();
        Task<bool> a = Write("A", release);
        Task<string> loadB = Load();

        Assert.IsFalse(loadB.IsCompleted);
        release.SetResult(true);

        Assert.IsTrue(await a);
        Assert.AreEqual("A", await loadB);
        Assert.AreEqual("A", _stored);
    }

    [Test]
    public async Task ANewerEditOfTheReplacementSurvivesTheDelayedOldWrite()
    {
        var releaseA = Gate();
        var releaseB = Gate();
        Task<bool> a = Write("A", releaseA);
        Task<string> loadB = Load();
        releaseA.SetResult(true);
        Assert.AreEqual("A", await loadB);
        await a;

        Task<bool> b = Write("B", releaseB);
        releaseB.SetResult(true);
        await b;

        Assert.AreEqual("B", _stored);
        Assert.AreEqual(0, _writes.Pending);
    }

    [Test]
    public async Task AnEditMadeWhileTheOldWriteIsStillRunningEndsUpStoredWhateverFinishesFirst()
    {
        var releaseA = Gate();
        var releaseB = Gate();
        Task<bool> a = Write("A", releaseA);
        Task<bool> b = Write("B", releaseB);

        releaseB.SetResult(true);
        releaseA.SetResult(true);
        await Task.WhenAll(a, b);

        Assert.AreEqual("B", _stored);
        Assert.IsTrue(await a);
    }

    [Test]
    public async Task AnOlderWriteResumingAfterANewerOneWasStoredDoesNotRun()
    {
        long older = _writes.Accept();
        long newer = _writes.Accept();
        Assert.IsTrue(await _writes.WriteAsync(newer, () =>
        {
            _stored = "newer";
            return Task.FromResult(true);
        }));

        bool ran = false;
        Assert.IsTrue(await _writes.WriteAsync(older, () =>
        {
            ran = true;
            _stored = "older";
            return Task.FromResult(true);
        }));

        Assert.IsFalse(ran);
        Assert.AreEqual("newer", _stored);
        Assert.AreEqual(0, _writes.Pending);
    }

    [Test]
    public async Task ACoalescedWriteDoesNotMarkItsTicketAsStored()
    {
        long ticket = _writes.Accept();
        Assert.IsFalse(await _writes.WriteAsync(ticket, () => Task.FromResult(false)));

        var release = Gate();
        release.SetResult(true);
        Task<bool> next = Write("next", release);
        Assert.IsTrue(await next);
        Assert.AreEqual("next", _stored);
    }

    [Test]
    public async Task ACancelledLoadStopsWaitingAndLeavesTheWriteAlone()
    {
        var release = Gate();
        Task<bool> a = Write("A", release);
        using var cts = new CancellationTokenSource();
        Task<string> loadB = Load(cts.Token);

        cts.Cancel();
        try
        {
            await loadB;
            Assert.Fail("The cancelled load must not complete normally.");
        }
        catch (OperationCanceledException) { }

        release.SetResult(true);
        Assert.IsTrue(await a);
        Assert.AreEqual("A", _stored);
        Assert.AreEqual("A", await Load());
    }

    [Test]
    public async Task AFailedWriteReleasesTheGateAndTheLoaders()
    {
        long ticket = _writes.Accept();
        Task<bool> failing = _writes.WriteAsync(ticket, () => throw new InvalidOperationException("storage"));
        Task<string> load = Load();

        try
        {
            await failing;
            Assert.Fail("The failure must reach the caller.");
        }
        catch (InvalidOperationException) { }
        Assert.AreEqual("none", await load);
        var release = Gate();
        release.SetResult(true);
        Assert.IsTrue(await Write("after", release));
        Assert.AreEqual("after", _stored);
    }

    [Test]
    public async Task AStampedEditThatIsNeverWrittenHoldsNobodyUp()
    {
        _writes.Stamp();
        await _writes.WhenIdleAsync(CancellationToken.None);
        Assert.AreEqual(0, _writes.Pending);
    }

    [Test]
    public async Task AStampedWriteKeepsTheOrderOfItsEditWhateverTheFlushOrder()
    {
        long first = _writes.Stamp();
        long second = _writes.Stamp();

        Assert.IsTrue(await _writes.WriteStampedAsync(second, () =>
        {
            _stored = "second";
            return Task.FromResult(true);
        }));
        bool ran = false;
        Assert.IsTrue(await _writes.WriteStampedAsync(first, () =>
        {
            ran = true;
            return Task.FromResult(true);
        }));

        Assert.IsFalse(ran);
        Assert.AreEqual("second", _stored);
        Assert.AreEqual(second, _writes.StoredTicket);
        Assert.AreEqual(0, _writes.Pending);
    }
}
