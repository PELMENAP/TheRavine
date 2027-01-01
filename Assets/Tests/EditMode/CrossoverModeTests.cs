using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.EntityControl;

[Category("Core")]
public class CrossoverModeTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        SimulationClock.Reset();
    }

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    private void SetField(string name, object value)
    {
        typeof(SimulationRules).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_rules, value);
        SimulationRules.Bind(_rules);
    }

    private ColonyState NewColony(ColonyRegistry registry, float fraction, int x, bool wild = false)
    {
        SetField("linkedCrossoverFraction", fraction);
        return registry.Add(new float2(x, 0f), null, 4, wild);
    }

    private sealed class Breeder : IBreeder
    {
        public int EntityId { get; set; }
        public ColonyState Colony { get; set; }
        public bool IsWild => false;
        public bool IsAvailable => true;
        public bool Accounted => true;
        public Vector3 Position { get; set; }
        public StatsComponent Stats { get; } = new();
        public TheRavine.EntityControl.Virology.VirologyComponent Virology => null;
        public GeneticParameters Genes => GeneticParameters.Neutral;
        public uint MateLoci => 0u;
        public ulong LineageId => 0UL;
        public float SelectionFitness => 0f;
        public bool IsCourting => true;
        public float ReproduceEnergyCost => 1f;
        public float ReproduceHealthCost => 1f;
        public float DetectionRadius => 10f;

        public Breeder() => Stats.FillComponent(100f, 100f);
    }

    private static PlayerBody NewBody(ColonyState colony)
    {
        var stats = new StatsComponent();
        stats.FillComponent(100f, 100f);
        var genes = GeneticParameters.Neutral;
        var body = new PlayerBody();
        body.Configure(in genes, 0f, 0u, stats, new MortalityComponent(stats), null, SimulationRules.Active);
        body.SetColony(colony);
        return body;
    }

    [Test]
    public void SeededDrawIsAboutHalfLinkedAtHalfAndNeverLinkedAtZero()
    {
        var registry = new ColonyRegistry();
        try
        {
            int linked = 0;
            for (int i = 0; i < 1000; i++)
            {
                SetField("linkedCrossoverFraction", 0.5f);
                var colony = CrossoverModes.Draw(SimulationRules.Active, false);
                if (colony == CrossoverMode.Linked) linked++;
            }
            Assert.That(linked, Is.InRange(430, 570));

            SetField("linkedCrossoverFraction", 0f);
            for (int i = 0; i < 1000; i++)
                Assert.AreEqual(CrossoverMode.Uniform, CrossoverModes.Draw(SimulationRules.Active, false));
            SetField("linkedCrossoverFraction", 1f);
            Assert.AreEqual(CrossoverMode.Uniform, CrossoverModes.Draw(SimulationRules.Active, true));
        }
        finally { registry.Dispose(); }
    }

    [Test]
    public void RegisteredColoniesAreDrawnWithTheFractionAndTheWildOneIsUniform()
    {
        var registry = new ColonyRegistry();
        try
        {
            SetField("linkedCrossoverFraction", 1f);
            Assert.AreEqual(CrossoverMode.Linked, registry.Add(new float2(0f, 0f), null, 4).Crossover);
            Assert.AreEqual(CrossoverMode.Uniform, registry.Add(new float2(10f, 0f), null, 4, true).Crossover);
            SetField("linkedCrossoverFraction", 0f);
            Assert.AreEqual(CrossoverMode.Uniform, registry.Add(new float2(20f, 0f), null, 4).Crossover);
        }
        finally { registry.Dispose(); }
    }

    [Test]
    public void ModeIsDrawnIndependentlyOfTheArm()
    {
        var registry = new ColonyRegistry();
        try
        {
            SetField("armNullPolicyFraction", 1f);
            var colony = NewColony(registry, 1f, 0);
            Assert.AreEqual(ColonyArm.NullPolicy, colony.Arm);
            Assert.AreEqual(CrossoverMode.Linked, colony.Crossover);
        }
        finally { registry.Dispose(); }
    }

    [Test]
    public void SavedColonyKeepsItsMode()
    {
        var registry = new ColonyRegistry();
        try
        {
            SetField("linkedCrossoverFraction", 0f);
            var saved = new TheRavine.Base.PopulationSnapshot.Colony { Id = 5, Crossover = (byte)CrossoverMode.Linked };
            Assert.AreEqual(CrossoverMode.Linked, registry.Add(new float2(0f, 0f), null, 4, false, saved).Crossover);
        }
        finally { registry.Dispose(); }
    }

    [Test]
    public void ResolveUsesTheModeOfTheColonyForAnAgentAndForAPlayerBody()
    {
        var registry = new ColonyRegistry();
        try
        {
            var linked = NewColony(registry, 1f, 0);
            var uniform = NewColony(registry, 0f, 10);
            var mate = new Breeder { Colony = uniform };

            var agent = new Breeder { Colony = linked };
            Assert.AreEqual(CrossoverMode.Linked, BirthRule.Resolve(agent, mate, false, default, SimulationRules.Active).Crossover);
            agent.Colony = uniform;
            Assert.AreEqual(CrossoverMode.Uniform, BirthRule.Resolve(agent, mate, false, default, SimulationRules.Active).Crossover);

            Assert.AreEqual(CrossoverMode.Linked, BirthRule.Resolve(NewBody(linked), mate, false, default, SimulationRules.Active).Crossover);
            Assert.AreEqual(CrossoverMode.Uniform, BirthRule.Resolve(NewBody(uniform), mate, false, default, SimulationRules.Active).Crossover);
        }
        finally { registry.Dispose(); }
    }

    [Test]
    public void ResolveFallsBackToTheMateColonyThenToUniform()
    {
        var registry = new ColonyRegistry();
        try
        {
            var linked = NewColony(registry, 1f, 0);
            var homeless = new Breeder();
            var mate = new Breeder { Colony = linked };
            Assert.AreEqual(CrossoverMode.Linked, BirthRule.Resolve(homeless, mate, false, default, SimulationRules.Active).Crossover);
            Assert.AreEqual(CrossoverMode.Uniform, BirthRule.Resolve(homeless, new Breeder(), false, default, SimulationRules.Active).Crossover);
        }
        finally { registry.Dispose(); }
    }

    [Test]
    public void DonorAndFissionParentMustShareTheMode()
    {
        var registry = new ColonyRegistry();
        try
        {
            var linkedA = NewColony(registry, 1f, 0);
            var linkedB = NewColony(registry, 1f, 10);
            var uniformA = NewColony(registry, 0f, 20);
            var uniformB = NewColony(registry, 0f, 30);

            linkedB.AddMember(new EntityModel { ManagerIndex = 0 });
            Assert.IsNull(ColonyPopulation.PickDonor(registry, uniformA));
            Assert.AreSame(linkedB, ColonyPopulation.PickDonor(registry, linkedA));
            uniformB.AddMember(new EntityModel { ManagerIndex = 1 });
            Assert.AreSame(uniformB, ColonyPopulation.PickDonor(registry, uniformA));

            linkedB.Count((int)Caste.Worker, 40);
            uniformB.Count((int)Caste.Worker, 90);
            Assert.AreSame(linkedB, ColonyPopulation.PickFissionParent(registry, linkedA, 24));
            Assert.AreSame(uniformB, ColonyPopulation.PickFissionParent(registry, uniformA, 24));
            Assert.IsNull(ColonyPopulation.PickFissionParent(registry, uniformB, 24));
        }
        finally { registry.Dispose(); }
    }

    [Test]
    public void ModeNamesAreStable()
    {
        Assert.AreEqual("uniform", CrossoverModes.Name(CrossoverMode.Uniform));
        Assert.AreEqual("linked", CrossoverModes.Name(CrossoverMode.Linked));
    }
}
