using System;
using System.Reflection;
using TheRavine.EntityControl;
using Unity.Mathematics;
using UnityEditor;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

[Category("Regression")]
public class ServiceContainerTests
{
    private sealed class Probe : IDisposable
    {
        public bool IsDisposed { get; private set; }
        public int DisposeCount { get; private set; }
        public void Dispose()
        {
            IsDisposed = true;
            DisposeCount++;
        }
    }

    [Test]
    public void PartialRegistrationRollsBackOnlyTheAcquiredServices()
    {
        var services = new ServiceContainer();
        var existing = new Probe();
        Assert.IsTrue(services.Register(existing));
        Assert.Throws<InvalidOperationException>(() =>
        {
            using var scope = new ServiceContainer.RegistrationScope(services);
            scope.Register(new EnergyLedger());
            scope.Register(new Probe());
        });
        Assert.IsFalse(services.TryGet(out EnergyLedger _));
        Assert.AreSame(existing, services.Get<Probe>());
        Assert.IsFalse(existing.IsDisposed);
        services.Clear();
        Assert.AreEqual(1, existing.DisposeCount);
    }

    [Test]
    public void StaleScopeCannotWithdrawAReplacementOrAReenteredSession()
    {
        var services = new ServiceContainer();
        var first = new ServiceContainer.RegistrationScope(services);
        first.Register(new EnergyLedger());
        var replacement = new EnergyLedger();
        services.Replace(replacement);
        first.Dispose();
        Assert.AreSame(replacement, services.Get<EnergyLedger>());
        services.ClearSession();
        var stale = new ServiceContainer.RegistrationScope(services);
        stale.Register(replacement);
        services.ClearSession();
        var current = new ServiceContainer.RegistrationScope(services);
        current.Register(replacement);
        stale.Dispose();
        first.Dispose();
        Assert.AreSame(replacement, services.Get<EnergyLedger>());
        current.Dispose();
        current.Dispose();
        Assert.IsFalse(services.TryGet(out EnergyLedger _));
    }

    [Test]
    public void OldSimulationCannotReleaseTheNewWorldRulesAndBuffers()
    {
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var rules = ScriptableObject.CreateInstance<SimulationRules>();
        var first = new GameObject("old simulation");
        var second = new GameObject("new simulation");
        first.SetActive(false);
        second.SetActive(false);
        var a = first.AddComponent<EntityManager>();
        var b = second.AddComponent<EntityManager>();
        void Open(EntityManager manager)
        {
            typeof(EntityManager).GetField("rules", fields).SetValue(manager, rules);
            typeof(EntityManager).GetField("speechAudio", fields).SetValue(manager, false);
            typeof(EntityManager).GetField("speechLabels", fields).SetValue(manager, false);
            typeof(EntityManager).GetField("maxPopulation", fields).SetValue(manager, 8);
            typeof(EntityManager).GetMethod("Awake", fields).Invoke(manager, null);
        }

        try
        {
            Open(a);
            var active = SimulationRules.Active;
            Assert.AreNotSame(rules, active);
            LogAssert.Expect(LogType.Error, new Regex("Another simulation already owns this world"));
            Open(b);
            Assert.AreSame(active, SimulationRules.Active);
            Assert.AreSame(a.Codex, ServiceLocator.GetService<WorldCodexService>());
            a.ReleaseServices();
            Assert.IsFalse(SimulationRules.IsBound);
            Open(b);
            var current = SimulationRules.Active;
            var buffer = ContextSlabs.Get(8);
            a.ReleaseServices();
            typeof(EntityManager).GetMethod("OnDestroy", fields).Invoke(a, null);
            Assert.AreSame(current, SimulationRules.Active);
            Assert.AreSame(buffer, ContextSlabs.Get(8));
            Assert.AreSame(b.Codex, ServiceLocator.GetService<WorldCodexService>());
        }
        finally
        {
            a.ReleaseServices();
            b.ReleaseServices();
            UnityEngine.Object.DestroyImmediate(first);
            UnityEngine.Object.DestroyImmediate(second);
            UnityEngine.Object.DestroyImmediate(rules);
        }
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
    public void ApplicationServicesSurviveRepeatedSessionsAndEachOwnerDisposesOnce()
    {
        var container = new ServiceContainer();
        var application = new Probe();
        Assert.IsTrue(container.Register(application, application: true));
        for (int i = 0; i < 3; i++)
        {
            var session = new Probe();
            Assert.IsTrue(container.Register<IDisposable>(session));
            Assert.IsTrue(container.Register<object>(session));
            container.ClearSession();
            container.ClearSession();
            Assert.AreEqual(1, session.DisposeCount);
            Assert.AreSame(application, container.Get<Probe>());
            Assert.IsFalse(application.IsDisposed);
        }
        container.Clear();
        container.Clear();
        Assert.AreEqual(1, application.DisposeCount);
    }

    [Test]
    public void SessionAliasDoesNotDisposeItsApplicationOwner()
    {
        var container = new ServiceContainer();
        var owner = new Probe();
        Assert.IsTrue(container.Register(owner, application: true));
        Assert.IsTrue(container.Register<IDisposable>(owner));
        container.ClearSession();
        Assert.IsFalse(container.TryGet<IDisposable>(out _));
        Assert.AreSame(owner, container.Get<Probe>());
        Assert.AreEqual(0, owner.DisposeCount);
        container.Clear();
        Assert.AreEqual(1, owner.DisposeCount);
    }

    [Test]
    public void SessionCleanupUnbindsPlayersAndReusesClientIds()
    {
        var players = new PlayerContainer();
        int removed = 0;
        players.PlayerUnregistered += _ => removed++;
        for (int i = 0; i < 2; i++)
        {
            using var player = new PlayerProbe(5);
            Assert.IsTrue(players.RegisterPlayer(player));
            Assert.AreSame(player, players.GetPlayerByName("player"));
            players.Clear();
            Assert.IsNull(players.GetPlayerById(5));
            Assert.IsNull(players.GetPlayerByName("player"));
            Assert.AreEqual(i + 1, removed);
        }
    }

    [Test]
    [Category("Performance")]
    public void LocatorSlotsTrackLifetimeAndStayIsolatedFromOtherContainers()
    {
        var services = ServiceLocator.Services;
        var local = new ServiceContainer();
        var first = new Probe();
        var replacement = new Probe();
        var session = new Probe();
        Assert.IsEmpty(services.GetRegisteredServices());
        try
        {
            Assert.IsTrue(ServiceLocator.Register(first, application: true));
            Assert.IsFalse(services.Register(replacement));
            Assert.AreSame(first, ServiceLocator.GetService<Probe>());
            Assert.AreSame(first, ServiceLocator.Replace(replacement));
            Assert.IsFalse(services.Unregister(first));
            Assert.IsTrue(local.Register(first));
            Assert.AreSame(first, local.Get<Probe>());
            Assert.AreSame(replacement, services.Get<Probe>());
            Assert.IsFalse(local.TryGet<IDisposable>(out _));
            local.Clear();
            Assert.AreSame(replacement, services.Get<Probe>());
            Assert.IsTrue(services.Register<IDisposable>(session));
            Assert.IsTrue(services.Unregister<IDisposable>(session));
            Assert.IsFalse(services.TryGet<IDisposable>(out _));
            Assert.IsTrue(services.Register<IDisposable>(session));
            Assert.AreSame(session, services.Get<IDisposable>());
            Assert.IsTrue(services.Register<object>(replacement));
            AllocationAssert.Zero(() =>
            {
                services.Get<Probe>();
                services.TryGet<IDisposable>(out _);
            }, 1024, "Service lookup");
            services.ClearSession();
            Assert.IsFalse(services.TryGet<IDisposable>(out _));
            Assert.IsFalse(services.TryGet<object>(out _));
            Assert.IsFalse(replacement.IsDisposed);
            Assert.AreSame(replacement, services.Get<Probe>());
            Assert.AreEqual(1, session.DisposeCount);
            services.Clear();
            Assert.IsFalse(services.TryGet<Probe>(out _));
            Assert.Throws<InvalidOperationException>(() => services.Get<Probe>());
            Assert.AreEqual(1, replacement.DisposeCount);
        }
        finally
        {
            services.Clear();
        }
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

[Category("Core")]
public class MobPrefabTests
{
    private static void Configure(EntityInfo info, GameObject prefab, float radius, float height, float offset)
    {
        using var settings = new SerializedObject(info);
        settings.FindProperty("_prefab").objectReferenceValue = prefab;
        settings.FindProperty("_bodyRadius").floatValue = radius;
        settings.FindProperty("_bodyHeight").floatValue = height;
        settings.FindProperty("_groundOffset").floatValue = offset;
        settings.ApplyModifiedPropertiesWithoutUndo();
    }

    [Test]
    public void DuplicateMobAndMissingTransformDoNotChangeNativeRowCount()
    {
        var host = new GameObject("mob registry");
        var info = ScriptableObject.CreateInstance<EntityInfo>();
        var controller = host.AddComponent<MobController>();
        using var logger = new RavineLogger(null, "mob-registry-test.log");
        using var mob = new MobEntity(info, null);
        var rules = TestRules.Bind();
        try
        {
            Assert.IsTrue(ServiceLocator.Services.Register(logger));
            controller.SetUpAsync(default).GetAwaiter().GetResult();
            mob.SetUp();
            mob.SetUp();
            var roam = host.AddComponent<RoamMoveController>();
            roam.Dispose();
            roam.Dispose();
            controller.AddMobToUpdate(mob);
            Assert.AreEqual(0, controller.GetEntityCount());
            mob.AddComponentToEntity(new TransformComponent(host.transform, host.transform));
            controller.AddMobToUpdate(mob);
            controller.AddMobToUpdate(mob);
            Assert.AreEqual(1, controller.GetEntityCount());
            controller.RemoveMobFromUpdate(mob);
            controller.BreakUp();
            Assert.AreEqual(0, controller.GetEntityCount());
            Assert.IsFalse(ServiceLocator.Services.TryGet(out MobController _));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
            UnityEngine.Object.DestroyImmediate(info);
            ServiceLocator.Services.Unregister(logger);
            TestRules.Release(rules);
        }
    }

    [Test]
    public void BodyLookupUsesPrefabIdentityAndFallsBackForMissingEntries()
    {
        var rules = TestRules.Bind();
        var owner = new GameObject("registry");
        var first = new GameObject("same name");
        var second = new GameObject("same name");
        var small = ScriptableObject.CreateInstance<EntityInfo>();
        var large = ScriptableObject.CreateInstance<EntityInfo>();
        var missing = ScriptableObject.CreateInstance<EntityInfo>();
        var entities = owner.AddComponent<TheRavine.EntityControl.EntitySystem>();
        try
        {
            Configure(small, first, 0.25f, 0.5f, 0.1f);
            Configure(large, second, 1f, 3f, 0.5f);
            const BindingFlags flags = BindingFlags.NonPublic;
            var type = entities.GetType();
            type.GetField("_mobInfo", flags | BindingFlags.Instance)
                .SetValue(entities, new EntityInfo[] { small, null, missing, large });
            type.GetMethod("RebuildMobIndex", flags | BindingFlags.Instance)
                .Invoke(entities, null);
            Assert.IsTrue(ServiceLocator.Services.Register(entities));

            var bodyOf = typeof(MobController)
                .GetMethod("BodyOf", flags | BindingFlags.Static);
            float3 Body(EntityInfo info)
            {
                using var mob = new MobEntity(info, null);
                return (float3)bodyOf.Invoke(null, new object[] { mob });
            }

            Assert.AreEqual(new float3(0.25f, 0.5f, 0.1f), Body(small));
            Assert.AreEqual(new float3(1f, 3f, 0.5f), Body(large));
            var fallback = new float3(SimulationRules.Frame.AgentBodyRadius, SimulationRules.Frame.AgentBodyHeight, 0f);
            Assert.AreEqual(fallback, Body(missing));
            Configure(missing, owner, 2f, 4f, 0f);
            Assert.AreEqual(fallback, Body(missing));
        }
        finally
        {
            ServiceLocator.Services.Unregister(entities);
            UnityEngine.Object.DestroyImmediate(owner);
            UnityEngine.Object.DestroyImmediate(first);
            UnityEngine.Object.DestroyImmediate(second);
            UnityEngine.Object.DestroyImmediate(small);
            UnityEngine.Object.DestroyImmediate(large);
            UnityEngine.Object.DestroyImmediate(missing);
            TestRules.Release(rules);
        }
    }
}
