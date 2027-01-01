using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

[Category("Core")]
public class AgentSoaRegistryTests
{
    private sealed class Probe : IAgentSoaTable
    {
        public readonly string Name;
        public readonly List<string> Calls;
        public int LastIndex = -1;
        public int LastLast = -1;

        public Probe(string name, List<string> calls)
        {
            Name = name;
            Calls = calls;
        }

        public void RemoveSwapBack(int index, int last)
        {
            LastIndex = index;
            LastLast = last;
            Calls?.Add(Name);
        }
    }

    [Test]
    public void TablesAreCalledOnceEachInRegistrationOrder()
    {
        var calls = new List<string>();
        var registry = new AgentSoaRegistry();
        registry.Register("a", new Probe("a", calls));
        registry.Register("b", new Probe("b", calls));
        registry.Register("c", new Probe("c", calls));

        registry.RemoveSwapBack(2, 9);

        CollectionAssert.AreEqual(new[] { "a", "b", "c" }, calls);
        Assert.AreEqual(3, registry.Count);
        Assert.AreEqual("b", registry.NameAt(1));
    }

    [Test]
    public void RegisteringTheSameTableTwiceIsRejected()
    {
        var registry = new AgentSoaRegistry();
        var probe = new Probe("a", null);
        registry.Register("a", probe);

        Assert.Throws<InvalidOperationException>(() => registry.Register("again", probe));
        Assert.Throws<InvalidOperationException>(() => registry.Register("a", new Probe("other", null)));
        Assert.AreEqual(1, registry.Count);
    }

    [Test]
    public void NullTablesAreRejectedUnlessRegisteredAsOptional()
    {
        var registry = new AgentSoaRegistry();
        Assert.Throws<ArgumentNullException>(() => registry.Register("missing", null));

        registry.RegisterIfPresent("optional", null);
        Assert.AreEqual(0, registry.Count);

        var probe = new Probe("on", null);
        registry.RegisterIfPresent("on", probe);
        Assert.AreEqual(1, registry.Count);
        Assert.IsTrue(registry.Contains(probe));
    }

    [Test]
    public void ASealedRegistryAcceptsNoMoreTables()
    {
        var registry = new AgentSoaRegistry();
        registry.Register("a", new Probe("a", null));
        registry.Seal();

        Assert.IsTrue(registry.IsSealed);
        Assert.Throws<InvalidOperationException>(() => registry.Register("b", new Probe("b", null)));
    }

    [Test]
    public void RegistryGrowsPastItsInitialCapacity()
    {
        var registry = new AgentSoaRegistry();
        var probes = new List<Probe>();
        for (int i = 0; i < 40; i++)
        {
            var probe = new Probe("t" + i, null);
            probes.Add(probe);
            registry.Register(probe.Name, probe);
        }

        registry.RemoveSwapBack(1, 5);
        Assert.AreEqual(40, registry.Count);
        Assert.IsTrue(probes.All(p => p.LastIndex == 1 && p.LastLast == 5));
    }

    [Test]
    [Category("Performance")]
    public void RemovalDoesNotAllocate()
    {
        var registry = new AgentSoaRegistry();
        for (int i = 0; i < 10; i++) registry.Register("t" + i, new Probe("t" + i, null));
        AllocationAssert.Zero(() => registry.RemoveSwapBack(1, 4), 500, "AgentSoaRegistry.RemoveSwapBack");
    }

    [Test]
    public void ExperimentLogsAllocateOnlyTheEnabledLogs()
    {
        Assert.IsNull(AgentExperimentLogs.Create(4, false, 0));

        var descriptorsOnly = AgentExperimentLogs.Create(4, true, 0);
        var motifsOnly = AgentExperimentLogs.Create(4, false, 3);
        var both = AgentExperimentLogs.Create(4, true, 3);
        try
        {
            Assert.IsNotNull(descriptorsOnly.Descriptors);
            Assert.IsNull(descriptorsOnly.Motifs);
            Assert.IsNull(motifsOnly.Descriptors);
            Assert.IsNotNull(motifsOnly.Motifs);
            Assert.IsNotNull(both.Descriptors);
            Assert.IsNotNull(both.Motifs);
        }
        finally
        {
            descriptorsOnly.Dispose();
            motifsOnly.Dispose();
            both.Dispose();
        }
    }

    [Test]
    public void ExperimentLogsResetAndRemovalReachEveryEnabledLog()
    {
        var logs = AgentExperimentLogs.Create(3, true, 3);
        try
        {
            for (int i = 0; i < 3; i++)
            {
                logs.Reset(i);
                for (int k = 0; k <= i; k++)
                {
                    logs.Descriptors.NoteSpeech(i);
                    logs.Motifs.NoteAction(i, (int)EntityAction.Eat, 0);
                }
            }

            logs.RemoveSwapBack(0, 2);

            Assert.AreEqual(3, logs.Descriptors.SpeechCount(0));
            Assert.AreEqual(0, logs.Descriptors.SpeechCount(2));
            Assert.AreEqual((int)EntityAction.Eat, logs.Motifs.LastAction(0));
            Assert.AreEqual(-1, logs.Motifs.LastAction(2));

            logs.Reset(1);
            Assert.AreEqual(0, logs.Descriptors.SpeechCount(1));
            Assert.AreEqual(-1, logs.Motifs.LastAction(1));
        }
        finally
        {
            logs.Dispose();
        }
    }

    // Every class of the game assembly that has a swap-back removal over agent rows is either a registered table
    // or named here with the reason it is not one. A new table that forgets IAgentSoaTable fails this test.
    private static readonly Dictionary<Type, string> NotAgentRowTables = new Dictionary<Type, string>
    {
        { typeof(SurveySystem), "batch-local scratch, rebuilt every batch" },
        { typeof(MotionSystem), "ownership map of active movers, moved by AgentRows before the list swaps" },
        { typeof(AgentSoaRegistry), "the registry itself forwards the removal to its tables" },
        { typeof(NativeColumn<>), "a column of one table, moved by that table" },
    };

    private static IEnumerable<Type> GameTypes() => typeof(AgentSoaRegistry).Assembly.GetTypes().Where(t => t.IsClass && !t.IsAbstract);

    private static bool HasRowRemoval(Type type)
        => type.GetMethod("RemoveSwapBack", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(int), typeof(int) }, null) != null;

    [Test]
    public void EveryTypeWithARowRemovalIsATableOrAnExplainedException()
    {
        var offenders = new List<string>();
        foreach (var type in GameTypes())
        {
            if (!HasRowRemoval(type)) continue;
            if (typeof(IAgentSoaTable).IsAssignableFrom(type) || NotAgentRowTables.ContainsKey(type)) continue;
            offenders.Add(type.FullName);
        }
        Assert.IsEmpty(offenders, "RemoveSwapBack(int, int) without IAgentSoaTable: " + string.Join(", ", offenders));
    }

    [Test]
    public void EveryTableTypeIsRegisteredByTheProductionRegistryBuilder()
    {
        var covered = typeof(AgentRows).GetMethod(nameof(AgentRows.BuildRegistry)).GetParameters().Select(p => p.ParameterType).ToList();
        covered.AddRange(typeof(AgentExperimentLogs).GetProperties().Select(p => p.PropertyType));
        var unregistered = new List<string>();
        foreach (var type in GameTypes())
        {
            if (!typeof(IAgentSoaTable).IsAssignableFrom(type)) continue;
            if (!covered.Contains(type)) unregistered.Add(type.FullName);
        }
        Assert.IsEmpty(unregistered, "IAgentSoaTable types missing from AgentRows.BuildRegistry: " + string.Join(", ", unregistered));
    }

    [Test]
    public void OptionalTablesAreRegisteredOnlyWhenPresent()
    {
        var rules = TestRules.Bind();
        var instincts = new InstinctSystem(4);
        var boids = new BoidSystem(4);
        var utility = new UtilityPriorSystem(4);
        var thresholds = new CasteThresholdSystem(4);
        var atlas = SkillAtlas.BuildDefault();
        var skills = new SkillGraphStore(4, atlas.Count);
        var speech = new SpeechBus(4, new List<EntityModel>());
        var novelty = new NoveltyProgressSystem(4);
        try
        {
            var registry = AgentRows.BuildRegistry(instincts, boids, utility, thresholds, skills, speech, null, novelty);

            Assert.IsTrue(registry.Contains(instincts));
            Assert.IsTrue(registry.Contains(skills));
            Assert.IsTrue(registry.Contains(novelty));
            Assert.AreEqual(7, registry.Count);

            var help = new HelpLog(4, 2);
            try
            {
                var withHelp = AgentRows.BuildRegistry(instincts, boids, utility, thresholds, skills, speech, null, novelty, help);
                Assert.AreEqual(8, withHelp.Count);
                Assert.IsTrue(withHelp.Contains(help));
            }
            finally
            {
                help.Dispose();
            }
        }
        finally
        {
            instincts.Dispose();
            boids.Dispose();
            utility.Dispose();
            thresholds.Dispose();
            skills.Dispose();
            speech.Dispose();
            novelty.Dispose();
            UnityEngine.Object.DestroyImmediate(atlas);
            TestRules.Release(rules);
        }
    }
}
