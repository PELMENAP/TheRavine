using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TheRavine.Base;

[Category("Regression")]
public class SceneSessionTests
{
    private sealed class Service : ISetAble
    {
        public int Starts, Stops;
        public bool Fail;
        public UniTaskCompletionSource Gate;
        public CancellationToken Token;

        public UniTask SetUpAsync(CancellationToken token)
        {
            Token = token;
            Starts++;
            if (Fail) throw new InvalidOperationException();
            return Gate == null ? UniTask.CompletedTask : Gate.Task;
        }

        public void BreakUp() => Stops++;
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void ShutdownWaitsForCurrentStageAndNeverStartsTheNext(int stage)
    {
        var scene = new SceneSession();
        var services = new[] { new Service(), new Service(), new Service() };
        services[stage].Gate = new UniTaskCompletionSource();
        var init = scene.InitializeAsync(new[] { services[0] }, new[] { services[1] }, new[] { services[2] });
        var stop = scene.ShutdownAsync();
        var again = scene.ShutdownAsync();
        Assert.IsTrue(services[stage].Token.IsCancellationRequested);
        Assert.AreEqual(UniTaskStatus.Pending, stop.Status);
        Assert.AreEqual(0, services[stage].Stops);
        services[stage].Gate.TrySetResult();
        Assert.Throws<OperationCanceledException>(() => init.GetAwaiter().GetResult());
        stop.GetAwaiter().GetResult();
        again.GetAwaiter().GetResult();
        for (int i = 0; i < services.Length; i++)
        {
            Assert.AreEqual(i <= stage ? 1 : 0, services[i].Starts);
            Assert.AreEqual(services[i].Starts, services[i].Stops);
        }
    }

    [Test]
    public void FailedSetupCleansPartialServiceAndFreshSessionCanStart()
    {
        var a = new Service();
        var b = new Service { Fail = true };
        var c = new Service();
        var first = new SceneSession();
        var init = first.InitializeAsync(new[] { a }, new[] { b }, new[] { c });
        var failure = Assert.Throws<InvalidOperationException>(() => init.GetAwaiter().GetResult());
        StringAssert.Contains("World[0] Service", failure.Message);
        Assert.AreEqual(1, a.Stops, "failed initialization rolls back before the caller retries");
        Assert.AreEqual(1, b.Stops);
        first.ShutdownAsync().GetAwaiter().GetResult();
        Assert.AreEqual(1, a.Stops);
        Assert.AreEqual(1, b.Stops);
        Assert.AreEqual(0, c.Starts);

        b.Fail = false;
        var next = new SceneSession();
        var repeated = new[] { b, b };
        Assert.IsTrue(next.InitializeAsync(repeated, repeated, new[] { c }).GetAwaiter().GetResult());
        Assert.IsFalse(next.InitializeAsync(repeated, repeated, repeated).GetAwaiter().GetResult());
        next.ShutdownAsync().GetAwaiter().GetResult();
        next.ShutdownAsync().GetAwaiter().GetResult();
        Assert.AreEqual(2, b.Starts);
        Assert.AreEqual(2, b.Stops);
        Assert.AreEqual(1, c.Stops);
    }

    [Test]
    public void TenSessionsDoNotShareCancellationOrRestartStoppedServices()
    {
        var service = new Service();
        var stage = new[] { service };
        for (int i = 1; i <= 10; i++)
        {
            var session = new SceneSession();
            Assert.IsTrue(session.InitializeAsync(stage, stage, stage).GetAwaiter().GetResult());
            Assert.IsFalse(service.Token.IsCancellationRequested);
            session.ShutdownAsync().GetAwaiter().GetResult();
            Assert.IsTrue(service.Token.IsCancellationRequested);
            Assert.IsFalse(session.InitializeAsync(stage, stage, stage).GetAwaiter().GetResult());
            Assert.AreEqual(i, service.Starts);
            Assert.AreEqual(i, service.Stops);
        }
    }
}
