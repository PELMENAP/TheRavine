using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

[Category("Core")]
public class NeuronRecyclingTests
{
    private static readonly int[] Sizes = { 4, 6, 5, 3 };

    private SimulationRules _rules;

    [SetUp]
    public void SetUp()
    {
        SimulationClock.Reset();
        _rules = ScriptableObject.CreateInstance<SimulationRules>();
        SimulationRules.Bind(_rules);
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(_rules);
        SimulationRules.Bind(null);
        SimulationClock.Reset();
    }

    private void Set(string field, object value)
    {
        typeof(SimulationRules).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(_rules, value);
        SimulationRules.Bind(_rules);
    }

    private static PlasticitySettings Settings(bool recycle, int maturity) => new PlasticitySettings
    {
        Track         = true,
        Recycle       = recycle,
        UtilityDecay  = 0.5f,
        DormantRatio  = 0.1f,
        Maturity      = maturity,
        CheckInterval = 1,
        RecycleShare  = 0.2f,
        BiasRange     = 0.1f,
    };

    [Test]
    public void SelectDormantCountsSilentNeuronsAndPicksTheMatureLowest()
    {
        float[] utility = { 1f, 1f, 0.01f, 1f, 0f, 1f };
        int[] age = { 10, 10, 10, 10, 0, 10 };
        var picked = new int[2];

        int taken = NeuronRecycler.SelectDormant(utility, age, 0.1f, 5, picked, out int dormant);
        Assert.AreEqual(2, dormant);
        Assert.AreEqual(1, taken);
        Assert.AreEqual(2, picked[0]);

        age[4] = 10;
        taken = NeuronRecycler.SelectDormant(utility, age, 0.1f, 5, new int[1], out dormant);
        Assert.AreEqual(2, dormant);
        Assert.AreEqual(1, taken);

        var one = new int[1];
        NeuronRecycler.SelectDormant(utility, age, 0.1f, 5, one, out _);
        Assert.AreEqual(4, one[0], "the lowest utility wins when the budget is one");
    }

    [Test]
    public void SilentLayerIsNotJudged()
    {
        float[] utility = new float[5];
        int[] age = { 9, 9, 9, 9, 9 };
        int taken = NeuronRecycler.SelectDormant(utility, age, 0.1f, 0, new int[5], out int dormant);
        Assert.AreEqual(0, taken);
        Assert.AreEqual(0, dormant);
    }

    [Test]
    public void RecycleRedrawsIncomingAndZeroesOnlyOutgoingWeights()
    {
        var lay = new PerceptronLayout(Sizes, 1, 2, 0);
        var w = new float[lay.WeightTotal];
        var b = new float[lay.BiasTotal];
        for (int i = 0; i < w.Length; i++) w[i] = 1f;
        for (int i = 0; i < b.Length; i++) b[i] = 1f;

        const int layer = 1, neuron = 2;
        NeuronRecycler.Recycle(w, b, lay, layer, neuron, 0.1f);

        var incoming = new HashSet<int>();
        int row = lay.RowIndex(layer, neuron);
        for (int k = 0; k < Sizes[layer] << 1; k++) incoming.Add(row + k);

        var outgoing = new HashSet<int>();
        for (int m = 0; m < Sizes[layer + 2]; m++)
        {
            int r = lay.RowIndex(layer + 1, m);
            outgoing.Add(r + (neuron << 1));
            outgoing.Add(r + (neuron << 1) + 1);
        }

        bool redrawn = false;
        for (int i = 0; i < w.Length; i++)
        {
            if (outgoing.Contains(i)) Assert.AreEqual(0f, w[i], $"outgoing weight {i}");
            else if (incoming.Contains(i)) redrawn |= w[i] != 1f;
            else Assert.AreEqual(1f, w[i], $"weight {i} of another neuron");
        }
        Assert.IsTrue(redrawn);

        int bi = lay.BiasIndex(layer, neuron);
        for (int i = 0; i < b.Length; i++)
        {
            if (i == bi) Assert.LessOrEqual(Mathf.Abs(b[i]), 0.1f);
            else if (i == (bi | 1)) Assert.AreEqual(0f, b[i]);
            else Assert.AreEqual(1f, b[i], $"bias {i} of another neuron");
        }
    }

    [Test]
    public void OutputNeuronsAreNeverRecycled()
    {
        var lay = new PerceptronLayout(Sizes, 1, 2, 0);
        var w = new float[lay.WeightTotal];
        var b = new float[lay.BiasTotal];
        for (int i = 0; i < w.Length; i++) w[i] = 1f;

        NeuronRecycler.Recycle(w, b, lay, lay.L - 1, 0, 0.1f);
        foreach (float v in w) Assert.AreEqual(1f, v);
    }

    [Test]
    public void PerceptronRecyclesASilentNeuronOnceItIsMature()
    {
        using var mlp = new DelayedPerceptron(Sizes);
        Assert.AreEqual(11, mlp.HiddenNeurons);
        Assert.IsFalse(mlp.PlasticityMeasured);

        var grad = new float[mlp.Layout.HiddenSum];
        for (int i = 0; i < grad.Length; i++) grad[i] = 1f;
        grad[3] = 0f;

        double before = mlp.WeightNormSq();
        int version = mlp.WeightVersion;
        var s = Settings(true, 2);

        mlp.StepPlasticity(grad, in s);
        Assert.IsTrue(mlp.PlasticityMeasured);
        Assert.AreEqual(1, mlp.DormantNeurons);
        Assert.AreEqual(0, mlp.NeuronsRecycled, "an immature neuron is kept");

        mlp.StepPlasticity(grad, in s);
        Assert.AreEqual(1, mlp.NeuronsRecycled);
        Assert.Greater(mlp.WeightVersion, version);
        Assert.AreNotEqual(before, mlp.WeightNormSq());
    }

    [Test]
    public void TrackingWithoutRecyclingOnlyMeasures()
    {
        using var mlp = new DelayedPerceptron(Sizes);
        var grad = new float[mlp.Layout.HiddenSum];
        for (int i = 0; i < grad.Length; i++) grad[i] = 1f;
        grad[7] = 0f;

        double before = mlp.WeightNormSq();
        var s = Settings(false, 0);
        for (int i = 0; i < 5; i++) mlp.StepPlasticity(grad, in s);

        Assert.AreEqual(1, mlp.DormantNeurons);
        Assert.AreEqual(0, mlp.NeuronsRecycled);
        Assert.AreEqual(before, mlp.WeightNormSq());
    }

    [Test]
    public void ArmIsDrawnAndNamed()
    {
        Set("armNeuronRecyclingFraction", 1f);
        for (int i = 0; i < 20; i++) Assert.AreEqual(ColonyArm.NeuronRecycling, ColonyArms.Draw(_rules, false));
        Assert.AreEqual(ColonyArm.Control, ColonyArms.Draw(_rules, true));
        Assert.AreEqual("neuron_recycling", ColonyArms.Name(ColonyArm.NeuronRecycling));
    }

    [Test]
    public void BrainReportsNothingBeforeAMeasurement()
    {
        ContextSlabs.Reserve(8);
        var brain = new SharedHierarchicalBrain(InputVectorizer.VectorSize, 32);
        try
        {
            brain.SetArm(ColonyArm.NeuronRecycling, false);
            Assert.IsTrue(brain.RecyclesNeurons);
            Assert.AreEqual(-1f, brain.DormantShare);
            Assert.AreEqual(0, brain.TakeNeuronsRecycled());

            brain.SetArm(ColonyArm.Control, false);
            Assert.IsFalse(brain.RecyclesNeurons);
        }
        finally
        {
            brain.Dispose();
            ContextSlabs.DisposeAll();
        }
    }

    [Test]
    public void LogHeaderEndsTheRowWithPlasticityColumns()
    {
        string header = SimulationLog.BuildHeader(false, false);
        StringAssert.Contains(",rest_fail_blocked,dormant_share,neurons_recycled,", header);
    }
}
