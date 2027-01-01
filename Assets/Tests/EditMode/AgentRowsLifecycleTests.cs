using System;
using System.Collections.Generic;
using NUnit.Framework;
using TheRavine.EntitySystem.AI.Perception;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.TestTools;

// The production removal coordinator (AgentRows with the production registry builder) against a reference keyed by
// stable entity id. Every value an agent carries is a pure function of its id, so after any sequence of spawns and
// removals each row must hold exactly the values of the agent that sits in it, and every vacated row must be clean.
[Category("Regression")]
public class AgentRowsLifecycleTests
{
    private const int Capacity = 48;
    private const int ColonyCount = 3;

    private SimulationRules _rules;

    [SetUp]
    public void SetUp() => _rules = TestRules.Bind();

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private static UtilityFeatures Features(int id) => new UtilityFeatures { Hunger = 1f + id % 5, Fill = 0.5f, WinterApproach = 0.25f };

    private static BoidAgent Boid(int id, int colony) => new BoidAgent
    {
        Position = new float2(id * 0.3f, id % 3), Heading = new float2(1f, 0f), Weights = new float3(1f, 1f, 1f),
        Colony = colony, Active = 1, Plan = 0, Night = 0,
    };

    private static float3 PositionOf(int id) => new float3(id, 0f, 2f * id);

    private sealed class World : IDisposable
    {
        public readonly List<EntityModel> Entities = new List<EntityModel>();
        public readonly ColonyRegistry Registry = new ColonyRegistry();
        public readonly ColonyState[] Colonies = new ColonyState[ColonyCount];
        public readonly MotionSystem Motion = new MotionSystem(Capacity);
        public readonly InstinctSystem Instincts = new InstinctSystem(Capacity);
        public readonly BoidSystem Boids = new BoidSystem(Capacity);
        public readonly UtilityPriorSystem Utility = new UtilityPriorSystem(Capacity);
        public readonly CasteThresholdSystem Thresholds = new CasteThresholdSystem(Capacity);
        public readonly SkillGraphStore Skills;
        public readonly SpeechBus Speech;
        public readonly AgentExperimentLogs Logs;
        public readonly NoveltyProgressSystem Novelty;
        public readonly HelpLog Help;
        public readonly KnowledgeSystem Knowledge;
        public readonly EntitySpatialGrid Grid = new EntitySpatialGrid();
        public readonly AgentRows Rows;
        public readonly bool OptionalOn;

        // Reference: the colony each live agent belongs to, by stable id.
        public readonly Dictionary<int, int> ColonyOf = new Dictionary<int, int>();
        public readonly Dictionary<int, EntityModel> ModelOf = new Dictionary<int, EntityModel>();

        private readonly SkillAtlas _atlas;
        private readonly SkillGraphTopology _topology;
        private int _nextId = 1;

        public World(bool optionalOn)
        {
            OptionalOn = optionalOn;
            for (int c = 0; c < ColonyCount; c++) Colonies[c] = Registry.Add(float2.zero, null, 8);
            _atlas = SkillAtlas.BuildDefault();
            _topology = SkillGraphTopology.Create(_atlas, default);
            Skills = new SkillGraphStore(Capacity, _atlas.Count);
            Speech = new SpeechBus(Capacity, Entities);
            if (optionalOn)
            {
                Logs = AgentExperimentLogs.Create(Capacity, true, 3);
                Novelty = new NoveltyProgressSystem(Capacity);
                Help = new HelpLog(Capacity, 2);
                Knowledge = new KnowledgeSystem(Capacity);
            }
            var tables = AgentRows.BuildRegistry(Instincts, Boids, Utility, Thresholds, Skills, Speech, Logs, Novelty, Help, Knowledge);
            Rows = new AgentRows(Entities, Motion, Grid, tables, Capacity);
        }

        public int Count => Entities.Count;

        // What RegisterEntity writes at spawn, with values derived from the new agent's id.
        public EntityModel Spawn(int colonyIndex)
        {
            int id = _nextId++;
            var colony = Colonies[colonyIndex];
            var model = new EntityModel();
            model.AssignId(id);
            model.Rebind(colony);

            int row = Rows.Append(model, PositionOf(id));
            colony.AddMember(model);

            var genes = default(InstinctGenes);
            Instincts.Reset(row, in genes);
            Instincts.SetState(row, new InstinctState
            {
                Latches = (uint)(id * 3), NextHungerInterrupt = id + 0.5f, NextStartle = id,
                Held = (uint)id, Will = id + 0.25f, HeldPlan = id, NextContest = new float4x4((float)id),
            });
            Utility.Write(row, Features(id));
            Thresholds.Reset(row, new float4(id));
            Skills.Reset(row, _atlas.PositionOf(id % _atlas.Count), _topology, _atlas);
            Skills.SetLevel(row, 2, 10f * id, id);
            Skills.SetColony(row, colonyIndex);
            Speech.Reset(row, colonyIndex, id, id % 2 == 0, (ColonyArm)(id % 2));
            Boids.Write(row, Boid(id, colonyIndex));
            if (OptionalOn)
            {
                Logs.Reset(row);
                for (int k = 0; k <= id % 4; k++)
                {
                    Logs.Descriptors.NoteSpeech(row);
                    Logs.Motifs.NoteAction(row, id % 3 == 0 ? (int)EntityAction.Eat : (int)EntityAction.Idle, 0);
                }
                Novelty.Reset(row);
                Novelty.Step(row, 1f + id, 0.2f, 0.02f);
                Novelty.Step(row, 3f + id, 0.2f, 0.02f);
                Help.Reset(row);
                Help.NoteReceived(row, 1000 + id, id, 0f, 300f);
                Knowledge.Reset(row);
                var x = new float[KnowledgeSystem.Features];
                for (int k = 0; k <= id % 4; k++) Knowledge.Push(row, x, k);
            }

            ColonyOf[id] = colonyIndex;
            ModelOf[id] = model;
            return model;
        }

        public bool Remove(EntityModel model)
        {
            RunJobs();
            int id = model.EntityId;
            bool removed = Rows.Remove(model, model.Colony);
            if (removed)
            {
                ColonyOf.Remove(id);
                ModelOf.Remove(id);
            }
            return removed;
        }

        public void RunJobs()
        {
            if (Count == 0) return;
            Utility.Schedule(0, Count).Complete();
            Boids.Run(Count);
        }

        public EntityModel Pick(System.Random rng) => Entities[rng.Next(Entities.Count)];

        public void Dispose()
        {
            foreach (var model in ModelOf.Values) model.Dispose();
            Instincts.Dispose();
            Boids.Dispose();
            Utility.Dispose();
            Thresholds.Dispose();
            Skills.Dispose();
            Speech.Dispose();
            Logs?.Dispose();
            Novelty?.Dispose();
            Help?.Dispose();
            Motion.Dispose();
            Grid.Dispose();
            _topology.Dispose();
            UnityEngine.Object.DestroyImmediate(_atlas);
            Registry.Dispose();
        }
    }

    // Every row against the reference, and every vacated row against the reset state.
    private static void AssertMatchesReference(World w, int previousCount)
    {
        Assert.AreEqual(-1, w.Rows.FirstBrokenRow(), "ManagerIndex invariant");
        Assert.AreEqual(w.ColonyOf.Count, w.Count);
        Assert.AreEqual(0, w.Rows.Violations);

        var seen = new HashSet<int>();
        for (int row = 0; row < w.Count; row++)
        {
            var model = w.Entities[row];
            int id = model.EntityId;
            Assert.IsTrue(seen.Add(id), $"agent {id} sits in two rows");
            Assert.IsTrue(w.ColonyOf.TryGetValue(id, out int colonyIndex), $"row {row} holds unknown agent {id}");

            Assert.AreEqual(row, model.ManagerIndex, $"ManagerIndex of {id}");
            Assert.AreSame(w.Colonies[colonyIndex], model.Colony);
            Assert.AreEqual(row, w.Colonies[colonyIndex].Members[model.ColonySlot], $"colony slot of {id}");

            Assert.AreEqual(PositionOf(id), w.Motion.PositionOf(row), $"position of {id}");

            var state = w.Instincts.StateOf(row);
            Assert.AreEqual((uint)(id * 3), state.Latches, $"instinct latches of {id}");
            Assert.AreEqual(id + 0.5f, state.NextHungerInterrupt, $"hunger interrupt of {id}");
            Assert.AreEqual((float)id, state.NextStartle, $"startle of {id}");
            Assert.AreEqual((uint)id, state.Held, $"held reflexes of {id}");
            Assert.AreEqual(id + 0.25f, state.Will, $"will of {id}");
            Assert.AreEqual(id, state.HeldPlan, $"plan of the will of {id}");
            Assert.AreEqual(new float4x4((float)id), state.NextContest, $"contest timers of {id}");

            Assert.AreEqual(new float4(id), w.Thresholds.Get(row), $"thresholds of {id}");
            Assert.AreEqual(10f * id, w.Skills.Level(row, 2), $"skill level of {id}");
            Assert.AreEqual(colonyIndex, w.Skills.ColonyOf(row), $"skill colony of {id}");
            Assert.AreEqual(colonyIndex, w.Speech.ColonyOf(row), $"speech colony of {id}");
            Assert.AreEqual((ColonyArm)(id % 2), w.Speech.ArmOf(row), $"speech arm of {id}");

            if (!w.OptionalOn) continue;
            Assert.AreEqual(id % 4 + 1, w.Logs.Descriptors.SpeechCount(row), $"descriptor speech of {id}");
            Assert.AreEqual(id % 3 == 0 ? (int)EntityAction.Eat : (int)EntityAction.Idle, w.Logs.Motifs.LastAction(row), $"motif history of {id}");
            Assert.AreEqual(id % 4 + 1, w.Knowledge.ObservationCount(row), $"observations of {id}");
            Assert.AreEqual((float)id, w.Help.Balance(row, 1000 + id, 0f, 300f), 1e-4f, $"help balance of {id}");
            Assert.Greater(w.Novelty.Slow(row), 0f, $"novelty of {id}");
        }

        for (int c = 0; c < ColonyCount; c++)
        {
            var members = w.Colonies[c].Members;
            for (int slot = 0; slot < members.Length; slot++)
            {
                var model = w.Entities[members[slot]];
                Assert.AreEqual(slot, model.ColonySlot);
                Assert.AreEqual(c, w.ColonyOf[model.EntityId]);
            }
        }

        AssertJobInputsFollowTheirAgents(w);
        for (int row = w.Count; row < previousCount; row++) AssertRowIsClean(w, row);
    }

    // Utility and boid inputs are not readable; run both jobs and compare with systems fed the expected rows directly.
    private static void AssertJobInputsFollowTheirAgents(World w)
    {
        if (w.Count == 0) return;
        var utility = new UtilityPriorSystem(Capacity);
        var boids = new BoidSystem(Capacity);
        try
        {
            for (int row = 0; row < w.Count; row++)
            {
                int id = w.Entities[row].EntityId;
                utility.Write(row, Features(id));
                boids.Write(row, Boid(id, w.ColonyOf[id]));
            }
            w.RunJobs();
            utility.Schedule(0, w.Count).Complete();
            boids.Run(w.Count);

            for (int row = 0; row < w.Count; row++)
            {
                var actual = w.Utility.Output(row);
                var expected = utility.Output(row);
                for (int p = 0; p < expected.Length; p++) Assert.AreEqual(expected[p], actual[p], 1e-6f, $"utility row {row} plan {p}");

                var a = w.Boids.Output(row);
                var e = boids.Output(row);
                Assert.AreEqual(e.Neighbors, a.Neighbors, $"boid neighbours row {row}");
                Assert.AreEqual(e.Steer.x, a.Steer.x, 1e-5f);
                Assert.AreEqual(e.Steer.y, a.Steer.y, 1e-5f);
            }
        }
        finally
        {
            utility.Dispose();
            boids.Dispose();
        }
    }

    // A row at or past Count that an earlier agent left must read as freshly reset.
    private static void AssertRowIsClean(World w, int row)
    {
        Assert.AreEqual(float3.zero, w.Motion.PositionOf(row), $"position of vacated row {row}");
        var state = w.Instincts.StateOf(row);
        Assert.AreEqual(0u, state.Latches, $"instinct latches of vacated row {row}");
        Assert.AreEqual(0f, state.NextStartle);
        Assert.AreEqual(0u, state.Held);
        Assert.AreEqual(0f, state.Will);
        Assert.AreEqual(0, state.HeldPlan);
        Assert.AreEqual(float4x4.zero, state.NextContest);
        Assert.AreEqual(0f, w.Instincts.StateOf(row).NextHungerInterrupt);
        var output = w.Instincts.Output(row);
        Assert.AreEqual(InstinctBits.NoReflex, output.Reflex, $"instinct output of vacated row {row}");
        Assert.AreEqual(1, output.NeedsDecision);
        Assert.AreEqual(float4.zero, w.Thresholds.Get(row), $"thresholds of vacated row {row}");
        Assert.AreEqual(0f, w.Skills.Level(row, 2), $"skill level of vacated row {row}");
        Assert.AreEqual(0, w.Skills.ColonyOf(row));
        Assert.AreEqual(0, w.Speech.ColonyOf(row), $"speech colony of vacated row {row}");
        Assert.AreEqual(ColonyArm.Control, w.Speech.ArmOf(row));
        var plans = w.Utility.Output(row);
        for (int p = 0; p < plans.Length; p++) Assert.AreEqual(0f, plans[p], $"utility output of vacated row {row}");
        Assert.AreEqual(0, w.Boids.Output(row).Neighbors, $"boid output of vacated row {row}");

        if (!w.OptionalOn) return;
        Assert.AreEqual(0, w.Logs.Descriptors.SpeechCount(row), $"descriptor speech of vacated row {row}");
        Assert.AreEqual(-1, w.Logs.Motifs.LastAction(row), $"motif history of vacated row {row}");
        Assert.AreEqual(0, w.Knowledge.ObservationCount(row), $"observations of vacated row {row}");
        Assert.AreEqual(0, w.Help.Count(row), $"help entries of vacated row {row}");
        Assert.AreEqual(0f, w.Novelty.Slow(row), $"novelty of vacated row {row}");
    }

    private static void Fill(World w, int n)
    {
        for (int i = 0; i < n; i++) w.Spawn(i % ColonyCount);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FirstMiddleAndLastRowsLeaveEveryOtherAgentComplete(bool optionalOn)
    {
        using var w = new World(optionalOn);
        Fill(w, 12);
        AssertMatchesReference(w, 12);

        int before = w.Count;
        Assert.IsTrue(w.Remove(w.Entities[0]));
        AssertMatchesReference(w, before);

        before = w.Count;
        Assert.IsTrue(w.Remove(w.Entities[w.Count / 2]));
        AssertMatchesReference(w, before);

        before = w.Count;
        Assert.IsTrue(w.Remove(w.Entities[w.Count - 1]));
        AssertMatchesReference(w, before);
        Assert.AreEqual(9, w.Count);
    }

    [TestCase(false)]
    [TestCase(true)]
    [Category("Fuzz")]
    public void RandomRemovalsAndRespawnsMatchTheReference(bool optionalOn)
    {
        using var w = new World(optionalOn);
        var rng = new System.Random(20260519);
        Fill(w, 20);
        int high = w.Count;

        for (int step = 0; step < 600; step++)
        {
            bool spawn = w.Count == 0 || (w.Count < Capacity && rng.Next(100) < 45);
            if (spawn) w.Spawn(rng.Next(ColonyCount));
            else Assert.IsTrue(w.Remove(w.Pick(rng)));

            high = Math.Max(high, w.Count);
            if (step % 7 == 0) AssertMatchesReference(w, high);
        }
        AssertMatchesReference(w, Capacity);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AgentSpawnedIntoAReusedSlotSeesNothingOfItsPredecessor(bool optionalOn)
    {
        using var w = new World(optionalOn);
        Fill(w, 9);
        var victim = w.Entities[8];
        int victimId = victim.EntityId;

        Assert.IsTrue(w.Remove(victim));
        AssertRowIsClean(w, 8);

        var heir = w.Spawn(2);
        Assert.AreEqual(8, heir.ManagerIndex);
        Assert.AreNotEqual(victimId, heir.EntityId);
        AssertMatchesReference(w, 9);
    }

    [Test]
    public void RemovingTheOnlyAgentEmptiesThePopulation()
    {
        using var w = new World(true);
        var only = w.Spawn(1);

        Assert.IsTrue(w.Remove(only));

        Assert.AreEqual(0, w.Count);
        Assert.AreEqual(-1, only.ManagerIndex);
        Assert.AreEqual(0, w.Colonies[1].MemberCount);
        AssertRowIsClean(w, 0);
        Assert.IsFalse(w.Remove(only), "a second removal finds nothing to remove");
        Assert.AreEqual(0, w.Rows.Violations);
    }

    [Test]
    public void ShutdownRemovalFromTheLastRowEmptiesEveryTable()
    {
        using var w = new World(true);
        Fill(w, 30);

        while (w.Count > 0) Assert.IsTrue(w.Remove(w.Entities[w.Count - 1]));

        Assert.AreEqual(-1, w.Rows.FirstBrokenRow());
        for (int row = 0; row < 30; row++) AssertRowIsClean(w, row);
        for (int c = 0; c < ColonyCount; c++) Assert.AreEqual(0, w.Colonies[c].MemberCount);
    }

    [Test]
    public void SeveralDeathsInOneTickWindowKeepEveryRowResolvable()
    {
        using var w = new World(true);
        Fill(w, 24);
        var dying = new List<EntityModel> { w.Entities[3], w.Entities[4], w.Entities[23], w.Entities[0], w.Entities[11] };

        int before = w.Count;
        foreach (var model in dying) Assert.IsTrue(w.Remove(model));

        Assert.AreEqual(19, w.Count);
        foreach (var model in dying) Assert.AreEqual(-1, model.ManagerIndex);
        AssertMatchesReference(w, before);
    }

    [Test]
    public void ColonyMigrationKeepsRowsAndMembershipConsistent()
    {
        using var w = new World(false);
        Fill(w, 15);
        var mover = w.Entities[3];
        int id = mover.EntityId;

        w.Colonies[0].RemoveMember(mover, w.Entities);
        w.Colonies[2].AddMember(mover);
        mover.Rebind(w.Colonies[2]);
        w.ColonyOf[id] = 2;
        w.Skills.SetColony(mover.ManagerIndex, 2);
        w.Speech.SetColony(mover.ManagerIndex, 2);

        int before = w.Count;
        Assert.IsTrue(w.Remove(w.Entities[0]));
        Assert.IsTrue(w.Remove(mover));
        Assert.IsTrue(w.Remove(w.Entities[w.Count - 1]));
        AssertMatchesReference(w, before);
    }

    [Test]
    public void ColonyExtinctionRemovesEveryRowOfTheColonyAndNothingElse()
    {
        using var w = new World(true);
        Fill(w, 30);
        var doomed = new List<EntityModel>();
        foreach (var model in w.Entities)
            if (model.Colony == w.Colonies[1]) doomed.Add(model);

        int before = w.Count;
        foreach (var model in doomed) Assert.IsTrue(w.Remove(model));

        Assert.AreEqual(0, w.Colonies[1].MemberCount);
        Assert.AreEqual(30 - doomed.Count, w.Count);
        AssertMatchesReference(w, before);
    }

    [Test]
    public void AppendBeyondCapacityIsRefusedAndLeavesNoRow()
    {
        using var w = new World(false);
        Fill(w, Capacity);
        var extra = new EntityModel();
        extra.AssignId(9999);
        try
        {
            Assert.Throws<InvalidOperationException>(() => w.Rows.Append(extra, float3.zero));

            Assert.AreEqual(Capacity, w.Count);
            Assert.AreEqual(-1, extra.ManagerIndex);
            Assert.AreEqual(-1, w.Rows.RowOf(extra), "a model that never got a row resolves to none");
            Assert.AreEqual(-1, w.Rows.FirstBrokenRow());
        }
        finally
        {
            extra.Dispose();
        }
    }

    [Test]
    public void AStaleManagerIndexIsReportedAndRemovesNothing()
    {
        using var w = new World(true);
        Fill(w, 10);
        using var impostor = new EntityModel();
        impostor.AssignId(777);
        impostor.ManagerIndex = 3;
        var victim = w.Entities[3];
        var before = new List<EntityModel>(w.Entities);

        LogAssert.Expect(LogType.Error, "[AgentRows] removal refused: ManagerIndex 3 of agent 777 does not point at it");
        Assert.IsFalse(w.Rows.Remove(impostor, null));

        Assert.AreEqual(1, w.Rows.Violations);
        CollectionAssert.AreEqual(before, w.Entities);
        Assert.AreSame(victim, w.Entities[3]);
        Assert.AreEqual(3, victim.ManagerIndex);
        Assert.AreEqual(-1, w.Rows.RowOf(impostor));
        AssertMatchesReferenceIgnoringViolations(w);
    }

    private static void AssertMatchesReferenceIgnoringViolations(World w)
    {
        Assert.AreEqual(-1, w.Rows.FirstBrokenRow());
        Assert.AreEqual(w.ColonyOf.Count, w.Count);
        for (int row = 0; row < w.Count; row++) Assert.AreEqual(10f * w.Entities[row].EntityId, w.Skills.Level(row, 2));
    }

    [Test]
    public void RemovedAgentsLeaveTheGridStaleAndOutOfItsSnapshot()
    {
        using var w = new World(false);
        Fill(w, 12);
        w.Grid.Rebuild(w.Entities.ToArray(), w.Count, 100f, w.Motion.Positions);
        Assert.IsTrue(w.Grid.IsReady);

        var victim = w.Entities[5];
        var snapshotWithVictim = w.Entities.ToArray();
        int count = w.Count;
        Assert.IsTrue(w.Remove(victim));
        victim.Dispose();

        Assert.IsTrue(w.Grid.IsStale, "removal invalidates the grid snapshot");
        Assert.AreEqual(-1, victim.GridSlot);

        w.Grid.Rebuild(snapshotWithVictim, count, 100f, w.Motion.Positions);
        for (int slot = 0; slot < count; slot++) Assert.AreNotSame(victim, w.Grid.ModelAt(slot), "a removed agent is not in the rebuilt grid");
        for (int row = 0; row < w.Count; row++)
        {
            var model = w.Entities[row];
            Assert.AreSame(model, w.Grid.ModelAt(model.GridSlot));
            Assert.AreEqual(row, w.Grid.Ids[model.GridSlot]);
        }
    }

    [Test]
    public void SpeechInboxMovesWithItsListener()
    {
        using var w = new World(false);
        Fill(w, 4);
        for (int row = 0; row < w.Count; row++)
            w.Speech.Reset(row, w.ColonyOf[w.Entities[row].EntityId], w.Entities[row].EntityId, false, ColonyArm.Control);
        w.Grid.Rebuild(w.Entities.ToArray(), w.Count, 100f, w.Motion.Positions);

        w.Speech.Emit(new Utterance
        {
            Tokens = 0x1234, Len = SimulationRules.SpeechLen, Loudness = 255, Context = 0, Speaker = 0, Pos = float2.zero, Time = 1f,
        });
        w.Speech.Flush(w.Grid, 1.0);
        int heard = 0;
        for (int row = 1; row < w.Count; row++) if (InboxHolds(w, row, 0x1234)) heard++;
        Assume.That(heard, Is.GreaterThan(0), "the utterance reached nobody; the inbox cannot be checked");

        int listener = -1;
        for (int row = w.Count - 1; row >= 1; row--)
            if (InboxHolds(w, row, 0x1234)) { listener = row; break; }
        int listenerId = w.Entities[listener].EntityId;

        Assert.IsTrue(w.Remove(w.Entities[1]));
        int moved = w.ModelOf[listenerId].ManagerIndex;
        Assert.IsTrue(InboxHolds(w, moved, 0x1234), "the listener keeps its inbox after relocation");
        if (listener == w.Count) Assert.IsFalse(InboxHolds(w, listener, 0x1234), "the vacated row has an empty inbox");
    }

    private static bool InboxHolds(World w, int row, ushort tokens)
    {
        for (int s = 0; s < SimulationRules.SpeechInbox; s++)
        {
            var u = w.Speech.InboxAt(row, s);
            if (u.Len != 0 && u.Tokens == tokens) return true;
        }
        return false;
    }

    [Test]
    [Category("Performance")]
    public void RemovalAndReinsertionAllocateNothingAfterWarmUp()
    {
        using var w = new World(true);
        Fill(w, 36);
        var positions = new float3(1f, 0f, 2f);

        AllocationAssert.Zero(() =>
        {
            var model = w.Entities[2];
            var colony = model.Colony;
            w.Rows.Remove(model, colony);
            w.Rows.Append(model, positions);
            colony.AddMember(model);
        }, 300, "AgentRows removal through the registry");
    }

    [Test]
    public void RemovingQueuedOwnerDoesNotTransferSearchDuringSwapBack()
    {
        using var w = new World(false);
        Fill(w, 2);
        using var nav = new SpatialMemory.Navigation();
        var field = typeof(EntityModel).GetField("_memory", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        foreach (var e in w.Entities)
        {
            var m = new SpatialMemory(default, nav);
            field.SetValue(e, m);
            m.Restore(new TheRavine.Base.PopulationSnapshot.Agent
            {
                RegionSize = SimulationRules.Frame.SpatialCellSize,
                Regions = new[] { new TheRavine.Base.PopulationSnapshot.Region { Visits = 1 } }
            });
            m.Route(float2.zero, new float2(20, 0), MoveIntent.ReturnNest, out _);
        }
        var survivor = w.Entities[1].Memory;
        Assert.AreEqual(2, nav.Pending);
        Assert.IsTrue(w.Remove(w.Entities[0]));
        Assert.AreSame(survivor, w.Entities[0].Memory);
        Assert.AreEqual(1, nav.Pending);
        Assert.IsTrue(w.Remove(w.Entities[0]));
        Assert.AreEqual(0, nav.Pending);
    }
}
