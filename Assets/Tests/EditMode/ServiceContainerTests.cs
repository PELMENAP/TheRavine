using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public class ServiceContainerTests
{
    private sealed class Probe : IDisposable
    {
        public bool IsDisposed { get; private set; }
        public void Dispose() => IsDisposed = true;
    }

    private sealed class PlayerProbe : TheRavine.EntityControl.AEntity
    {
        public PlayerProbe(ulong id) => AddComponentToEntity(new MainComponent("player", null, id));
        public override void Init() { }
        public override void SetUp() { }
        public override void UpdateEntityCycle() { }
    }

    [Test]
    public void PlayerRegistrationUsesOwnerAndAllowsReplacementAfterDespawn()
    {
        var players = new PlayerContainer();
        var host = new PlayerProbe(0);
        var local = new PlayerProbe(7);
        var replacement = new PlayerProbe(7);
        int registered = 0, unregistered = 0;
        players.PlayerRegistered += _ => registered++;
        players.PlayerUnregistered += _ => unregistered++;
        Assert.IsTrue(players.RegisterPlayer(host));
        Assert.IsTrue(players.RegisterPlayer(local));
        Assert.IsTrue(players.TryGetPlayerById(7, out var selected));
        Assert.AreSame(local, selected);
        Assert.IsFalse(players.RegisterPlayer(replacement));
        Assert.IsTrue(players.UnregisterPlayer(local));
        Assert.IsFalse(players.UnregisterPlayer(local));
        Assert.IsTrue(players.RegisterPlayer(replacement));
        Assert.AreSame(replacement, players.GetPlayerById(7));
        Assert.AreSame(host, players.GetPlayerById(0));
        Assert.AreEqual(3, registered);
        Assert.AreEqual(1, unregistered);
        host.Dispose();
        local.Dispose();
        replacement.Dispose();
    }

    [Test]
    public void DuplicateRegistrationIsRejected()
    {
        var container = new ServiceContainer();
        Assert.IsTrue(container.Register(new Probe()));
        Assert.IsFalse(container.Register(new Probe()));
        Assert.IsFalse(container.Register<Probe>(null));
    }

    [Test]
    public void UnregisterRemovesOnlyOwnInstance()
    {
        var container = new ServiceContainer();
        var owner     = new Probe();
        Assert.IsTrue(container.Register(owner));

        Assert.IsFalse(container.Unregister(new Probe()));
        Assert.IsTrue(container.TryGet(out Probe current));
        Assert.AreSame(owner, current);

        Assert.IsTrue(container.Unregister(owner));
        Assert.IsFalse(container.TryGet(out Probe _));
    }

    [Test]
    public void ReplaceSwapsInstanceAndReturnsPrevious()
    {
        var container = new ServiceContainer();
        var first     = new Probe();
        var second    = new Probe();

        Assert.IsNull(container.Replace(first));
        Assert.AreSame(first, container.Replace(second));
        Assert.IsTrue(container.TryGet(out Probe current));
        Assert.AreSame(second, current);
        Assert.IsNull(container.Replace<Probe>(null));
        Assert.IsTrue(container.TryGet(out current));
        Assert.AreSame(second, current);
    }

    [Test]
    public void SceneReentryRegistersWithoutRefusal()
    {
        var container = new ServiceContainer();
        for (int scene = 0; scene < 3; scene++)
        {
            var service = new Probe();
            Assert.IsTrue(container.Register(service), $"вход {scene}");
            Assert.IsTrue(container.Unregister(service), $"выход {scene}");
        }
    }

    [Test]
    public void ClearKeepsSkillBuffersAliveForPopulationTeardown()
    {
        var container = new ServiceContainer();
        using var store = new SkillGraphStore(1, 1);
        var ownedProbe = new Probe();
        Assert.IsTrue(container.Register(store, disposeOnClear: false));
        Assert.IsTrue(container.Register(ownedProbe));
        Assert.AreSame(store, container.Get<SkillGraphStore>());

        container.Clear();

        Assert.IsFalse(container.TryGet(out SkillGraphStore _));
        Assert.IsTrue(ownedProbe.IsDisposed);
        Assert.DoesNotThrow(() => store.RemoveSwapBack(0, 0));
    }

    [Test]
    public void LocatorLogsRefusal()
    {
        var first = new Probe();
        Assert.IsTrue(ServiceLocator.Register(first));
        try
        {
            LogAssert.Expect(LogType.Error, new Regex("отказ регистрации Probe"));
            Assert.IsFalse(ServiceLocator.Register(new Probe()));
        }
        finally
        {
            ServiceLocator.Services.Unregister(first);
        }
    }
}
