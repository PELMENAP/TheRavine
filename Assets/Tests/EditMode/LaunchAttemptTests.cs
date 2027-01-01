using System;
using System.Collections.Generic;
using NUnit.Framework;
using TheRavine.Base;

[Category("Regression")]
public class LaunchAttemptTests
{
    private int _starts;

    [SetUp]
    public void SetUp()
    {
        LaunchGate.Reset();
        WorldAuthority.SetReplicaSession(false);
        _starts = 0;
    }

    [TearDown]
    public void TearDown()
    {
        LaunchGate.Reset();
        WorldAuthority.SetReplicaSession(false);
    }

    private bool Start()
    {
        _starts++;
        return true;
    }

    private LaunchAttempt Begin(LaunchKind kind)
    {
        Assert.IsTrue(LaunchGate.TryBegin(kind, Start, out LaunchAttempt attempt));
        return attempt;
    }

    [Test]
    public void ACancelledAttemptNeverStartsTheClientWhenTheSceneComesUp()
    {
        LaunchAttempt attempt = Begin(LaunchKind.Client);
        Assert.IsTrue(WorldAuthority.IsRemoteClient);

        Assert.IsTrue(LaunchGate.Cancel(LaunchGate.Current));
        LaunchStep step = LaunchGate.Resolve(networkExists: true, listening: false);

        Assert.AreEqual(LaunchStep.Nothing, step);
        Assert.IsFalse(attempt.TryStart());
        Assert.AreEqual(0, _starts);
        Assert.IsFalse(attempt.Result.HasValue);
    }

    [Test]
    public void ACancelledAttemptDoesNotFallBackToTheLocalHostWhileTheListenerIsStopped()
    {
        Begin(LaunchKind.Client);
        Assert.IsTrue(LaunchGate.Cancel(LaunchGate.Current));

        Assert.AreEqual(LaunchStep.Nothing, LaunchGate.Resolve(true, false));
        Assert.AreEqual(LaunchStep.Nothing, LaunchGate.Resolve(false, false));
    }

    [TestCase(LaunchKind.Client)]
    [TestCase(LaunchKind.Server)]
    [TestCase(LaunchKind.Host)]
    public void LateBootstrapCannotStartAHostWhileTheCancelledSceneIsLeaving(LaunchKind kind)
    {
        LaunchAttempt attempt = Begin(kind);
        attempt.Cancel();
        Assert.IsTrue(LaunchGate.End(attempt, inGameScene: true));
        Assert.IsFalse(LaunchGate.TryBegin(LaunchKind.Host, Start, out _));
        Assert.AreEqual(LaunchStep.Nothing, LaunchGate.Resolve(true, false));
        Assert.IsFalse(attempt.TryStart());
        Assert.AreEqual(kind == LaunchKind.Client, WorldAuthority.IsRemoteClient);
        LaunchGate.Reset();
        Assert.AreEqual(LaunchStep.HostFallback, LaunchGate.Resolve(true, false));
        Assert.IsTrue(WorldAuthority.IsAuthority);
    }

    [Test]
    public void OnlyTheOwnerOfTheSlotFreesIt()
    {
        LaunchAttempt first = Begin(LaunchKind.Client);
        Assert.IsTrue(LaunchGate.Cancel(LaunchGate.Current));
        Assert.IsFalse(LaunchGate.TryBegin(LaunchKind.Host, Start, out _));

        Assert.IsTrue(LaunchGate.End(first, inGameScene: false));
        Assert.IsFalse(LaunchGate.Busy);
        Assert.IsFalse(WorldAuthority.IsRemoteClient);
    }

    [Test]
    public void ADeliberateOfflineLaunchAfterACancelledOneStartsTheLocalHost()
    {
        LaunchAttempt first = Begin(LaunchKind.Client);
        Assert.IsTrue(LaunchGate.Cancel(LaunchGate.Current));
        LaunchGate.End(first, inGameScene: false);

        Assert.AreEqual(LaunchStep.HostFallback, LaunchGate.Resolve(true, false));
        LaunchAttempt host = Begin(LaunchKind.Host);
        Assert.IsFalse(WorldAuthority.IsRemoteClient);
        Assert.AreEqual(LaunchStep.RunAttempt, LaunchGate.Resolve(true, false));
        Assert.IsTrue(host.TryStart());
        Assert.AreEqual(1, _starts);
    }

    [Test]
    public void AStaleCompletionNeverReleasesTheNewerSession()
    {
        LaunchAttempt older = Begin(LaunchKind.Client);
        Assert.IsTrue(LaunchGate.Cancel(LaunchGate.Current));
        LaunchGate.End(older, false);

        LaunchAttempt newer = Begin(LaunchKind.Client);
        Assert.IsTrue(WorldAuthority.IsRemoteClient);

        Assert.IsFalse(LaunchGate.Cancel(older));
        Assert.IsFalse(LaunchGate.End(older, false));
        Assert.IsTrue(WorldAuthority.IsRemoteClient);
        Assert.IsTrue(LaunchGate.Busy);
        Assert.IsTrue(older.Cancelled);
        Assert.IsFalse(newer.Cancelled);
    }

    [Test]
    public void ARetryOfACancelledAttemptStaysCancelledWhenANewerAttemptStarts()
    {
        LaunchAttempt older = Begin(LaunchKind.Client);
        Assert.IsTrue(older.TryStart());
        LaunchGate.End(older, inGameScene: true);
        LaunchGate.Reset();

        LaunchAttempt newer = Begin(LaunchKind.Client);
        Assert.IsTrue(older.Cancelled);
        Assert.IsFalse(newer.Cancelled);
        Assert.IsFalse(older.TryStart());
        Assert.IsTrue(newer.TryStart());
    }

    [Test]
    public void TheReplicaFlagBelongsToTheGameSceneOnceItIsLoaded()
    {
        LaunchAttempt attempt = Begin(LaunchKind.Client);
        Assert.IsTrue(attempt.TryStart());

        LaunchGate.End(attempt, inGameScene: true);

        Assert.IsTrue(WorldAuthority.IsRemoteClient);
        Assert.IsFalse(WorldAuthority.IsAuthority);
    }

    [Test]
    public void ATransportCallbackCannotStartTheSameAttemptAgain()
    {
        Assert.IsTrue(LaunchGate.TryBegin(LaunchKind.Client, () =>
        {
            _starts++;
            Assert.AreEqual(LaunchStep.Nothing, LaunchGate.Resolve(true, false));
            return true;
        }, out LaunchAttempt attempt));
        Assert.IsTrue(attempt.TryStart());
        Assert.IsNull(attempt.Failure);
        Assert.AreEqual(1, _starts);
    }

    [Test]
    public void AFailedStartIsRecordedAndNeverRunsTwice()
    {
        var log = new List<string>();
        Assert.IsTrue(LaunchGate.TryBegin(LaunchKind.Host, () =>
        {
            log.Add("start");
            throw new InvalidOperationException("port busy");
        }, out LaunchAttempt attempt));

        Assert.IsTrue(attempt.TryStart());
        Assert.IsFalse(attempt.TryStart());

        Assert.AreEqual(1, log.Count);
        Assert.AreEqual(false, attempt.Result);
        Assert.IsInstanceOf<InvalidOperationException>(attempt.Failure);
        Assert.AreEqual(LaunchStep.Nothing, LaunchGate.Resolve(true, false));
    }

    [Test]
    public void AHostOrServerAttemptNeverMakesTheSessionAReplica()
    {
        WorldAuthority.SetReplicaSession(true);
        LaunchAttempt server = Begin(LaunchKind.Server);
        Assert.IsFalse(WorldAuthority.IsRemoteClient);
        LaunchGate.End(server, false);
    }

    [Test]
    public void ACallbackOrderOfCancelThenSceneThenLateStartLeavesOnlyTheCancelledMarks()
    {
        var order = new List<string>();
        LaunchGate.TryBegin(LaunchKind.Client, () =>
        {
            order.Add("start");
            return true;
        }, out LaunchAttempt attempt);

        order.Add("button");
        order.Add("fade");
        Assert.IsTrue(LaunchGate.Cancel(LaunchGate.Current));
        order.Add("cancel");
        order.Add("scene:" + LaunchGate.Resolve(true, false));
        order.Add("late:" + attempt.TryStart());
        LaunchGate.End(attempt, inGameScene: false);
        order.Add("end:" + WorldAuthority.IsRemoteClient);

        CollectionAssert.AreEqual(
            new[] { "button", "fade", "cancel", "scene:Nothing", "late:False", "end:False" }, order);
    }

    [TestCase(new string[0], DedicatedLaunchRequest.None, null)]
    [TestCase(new[] { "game.exe", "-batchmode" }, DedicatedLaunchRequest.None, null)]
    [TestCase(new[] { "-ravineServer", "Alpha" }, DedicatedLaunchRequest.World, "Alpha")]
    [TestCase(new[] { "-batchmode", "-RAVINESERVER", " Alpha " }, DedicatedLaunchRequest.World, "Alpha")]
    [TestCase(new[] { "-ravineServer" }, DedicatedLaunchRequest.Invalid, null)]
    [TestCase(new[] { "-ravineServer", "-batchmode" }, DedicatedLaunchRequest.Invalid, null)]
    [TestCase(new[] { "-ravineServer", "One", "-ravineServer", "Two" }, DedicatedLaunchRequest.Invalid, null)]
    [TestCase(new[] { "-ravineServer", "a/b" }, DedicatedLaunchRequest.Invalid, null)]
    [TestCase(new[] { "-ravineServer", "  " }, DedicatedLaunchRequest.Invalid, null)]
    public void TheDedicatedWorldIsNamedExplicitlyOrNothingStarts(string[] args, DedicatedLaunchRequest expected, string world)
    {
        Assert.AreEqual(expected, DedicatedLaunchArgs.Read(args, out string actual, out string error));
        Assert.AreEqual(world, actual);
        Assert.AreEqual(expected == DedicatedLaunchRequest.Invalid, error != null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CancellationCompletesTheWaitingLauncherAndNeverStartsTransport(bool activated)
    {
        var client = Begin(LaunchKind.Client);
        var pending = client.Started;
        Assert.AreEqual(Cysharp.Threading.Tasks.UniTaskStatus.Pending, pending.Status);
        Assert.IsTrue(LaunchGate.Cancel(client));
        Assert.IsFalse(pending.GetAwaiter().GetResult());
        Assert.IsFalse(client.TryStart());
        Assert.IsTrue(LaunchGate.End(client, activated));
        Assert.AreEqual(activated, WorldAuthority.IsRemoteClient);
        if (activated)
        {
            Assert.IsFalse(LaunchGate.TryBegin(LaunchKind.Host, Start, out _));
            Assert.IsTrue(LaunchGate.ReleaseScene(client));
        }

        var offline = Begin(LaunchKind.Host);
        Assert.IsFalse(LaunchGate.ReleaseScene(client));
        Assert.IsTrue(offline.TryStart());
        Assert.IsTrue(offline.Started.GetAwaiter().GetResult());
        Assert.AreEqual(1, _starts);
        Assert.IsTrue(WorldAuthority.IsAuthority);
    }

    [Test]
    public void TenHostLaunchesRejectDoubleClicksAndIgnorePreviousDisconnects()
    {
        LaunchAttempt previous = null;
        for (int i = 0; i < 10; i++)
        {
            var next = Begin(LaunchKind.Host);
            Assert.IsFalse(LaunchGate.Cancel(previous));
            Assert.IsFalse(LaunchGate.TryBegin(LaunchKind.Client, Start, out _));
            Assert.IsTrue(next.TryStart());
            Assert.IsFalse(next.TryStart());
            Assert.IsTrue(LaunchGate.End(next, true));
            Assert.IsFalse(LaunchGate.ReleaseScene(previous));
            Assert.IsTrue(LaunchGate.ReleaseScene(next));
            Assert.IsFalse(LaunchGate.Busy);
            previous = next;
        }
        Assert.AreEqual(10, _starts);
    }

    [Test]
    public void NetworkLaunchCannotReloadMenuAsGame()
    {
        var manager = Type.GetType("NetworkConnectionManager, Assembly-CSharp", true);
        var result = (Cysharp.Threading.Tasks.UniTask<bool>)manager.GetMethod("LaunchLocalAsync")
            .Invoke(null, new object[] { 0 });
        Assert.IsFalse(result.GetAwaiter().GetResult());
        Assert.IsFalse(LaunchGate.Busy);
        Assert.IsFalse(SceneLoader.IsLoading);
    }

    [Test]
    public void MissingGameSceneLeavesTheMenuAndLaunchSlotAvailable()
    {
        var manager = Type.GetType("NetworkConnectionManager, Assembly-CSharp", true);
        var launch = manager.GetMethod("LaunchLocalAsync");
        Assert.IsNotNull(launch);
        var result = (Cysharp.Threading.Tasks.UniTask<bool>)launch.Invoke(null, new object[] { int.MaxValue });
        Assert.IsFalse(result.GetAwaiter().GetResult());
        Assert.IsFalse(SceneLoader.IsLoading);
        Assert.IsFalse(LaunchGate.Busy);
        Assert.IsTrue(WorldAuthority.IsAuthority);
        Assert.IsTrue(Begin(LaunchKind.Host).TryStart());
        Assert.AreEqual(1, _starts);
    }

    [Test]
    public void FailedTransportKeepsReplicaUntilMenuTeardownThenAllowsExplicitTest()
    {
        Assert.IsTrue(LaunchGate.TryBegin(LaunchKind.Client, () => false, out var failed));
        Assert.IsTrue(failed.TryStart());
        Assert.IsFalse(failed.Started.GetAwaiter().GetResult());
        Assert.IsTrue(LaunchGate.End(failed, true));
        Assert.IsTrue(LaunchGate.Cancel(failed));
        Assert.AreEqual(LaunchStep.Nothing, LaunchGate.Resolve(true, false));
        Assert.IsTrue(WorldAuthority.IsRemoteClient);
        Assert.IsTrue(LaunchGate.ReleaseScene(failed));
        Assert.IsFalse(LaunchGate.Busy);
        var test = Begin(LaunchKind.Test);
        Assert.IsTrue(test.TryStart());
        Assert.IsFalse(test.TryStart());
        Assert.IsTrue(LaunchGate.End(test, true));
        Assert.IsFalse(LaunchGate.Cancel(failed));
        Assert.IsFalse(LaunchGate.ReleaseScene(failed));
        Assert.AreSame(test, LaunchGate.Owner);
        Assert.IsTrue(WorldAuthority.IsAuthority);
        Assert.AreEqual(1, _starts);
    }

    [Test]
    public void ANullDeviceNeverAllowsGpuWork()
    {
        Assert.IsFalse(GraphicsDeviceAvailability.Allows(UnityEngine.Rendering.GraphicsDeviceType.Null, true));
        Assert.IsFalse(GraphicsDeviceAvailability.Allows(UnityEngine.Rendering.GraphicsDeviceType.Direct3D12, false));
        Assert.IsTrue(GraphicsDeviceAvailability.Allows(UnityEngine.Rendering.GraphicsDeviceType.Direct3D12, true));
    }
}
