using System.IO;
using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

[Category("Core")]
public class SkillInputTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp()
    {
        SimulationClock.Reset();
        _rules = TestRules.Bind();
    }

    [TearDown]
    public void TearDown()
    {
        TestRules.Release(_rules);
        SimulationClock.Reset();
    }

    private static float[] Vectorize(float[] skills)
    {
        var vectorizer = new InputVectorizer(100f, 100f);
        var times = new double[ActionCatalog.Count];
        var frame = new VectorizerFrame
        {
            Health = 50f, Energy = 50f,
            SpeechBag = new float[SimulationRules.SpeechVocab],
            PlanRewardEma = new float[PlanCatalog.Count],
            Predisposition = new[] { 0.25f, -0.5f, 0.75f },
            Skills = skills,
        };
        return (float[])vectorizer.Vectorize(in frame, times, in TerrainSample.Invalid).Clone();
    }

    [Test]
    public void SkillSlotsFollowThePredispositionAndPrecedeTheThings()
    {
        Assert.AreEqual(38, InputVectorizer.SkillSlots);
        Assert.AreEqual((int)SkillChannel.Count - 1, InputVectorizer.SkillSlots);
        Assert.AreEqual(InputVectorizer.PredispositionOffset + SimulationRules.PredispositionSize, InputVectorizer.SkillOffset);
        Assert.AreEqual(InputVectorizer.SkillOffset + InputVectorizer.SkillSlots, InputVectorizer.TraitOffset);
    }

    [Test]
    public void EncodeWritesLogOfEachChannelClampedAtTheSlotOfChannelMinusOne()
    {
        var m = SkillModifiers.Neutral;
        m.Speed = math.exp(0.5f);
        m.MoveEnergyCost = math.exp(-2f);
        m.ReproduceCost = math.exp(3f);
        var dst = new float[InputVectorizer.SkillSlots];
        SkillInput.Encode(in m, 1f, dst);
        Assert.AreEqual(0.5f, dst[(int)SkillChannel.Speed - 1], 1e-5f);
        Assert.AreEqual(-1f, dst[(int)SkillChannel.MoveEnergyCost - 1], 1e-6f);
        Assert.AreEqual(1f, dst[(int)SkillChannel.ReproduceCost - 1], 1e-6f);
        Assert.AreEqual(0f, dst[(int)SkillChannel.Attack - 1]);

        SkillInput.Encode(in m, 2f, dst);
        Assert.AreEqual(1f, dst[(int)SkillChannel.Speed - 1], 1e-6f);
        SkillInput.Encode(in m, 0f, dst);
        for (int i = 0; i < dst.Length; i++) Assert.AreEqual(0f, dst[i]);
    }

    [Test]
    public void GetMirrorsMultiplyForEveryChannel()
    {
        var m = SkillModifiers.Neutral;
        for (int c = 1; c < (int)SkillChannel.Count; c++)
        {
            m.Multiply((SkillChannel)c, 1f + c);
            Assert.AreEqual(1f + c, m.Get((SkillChannel)c), 1e-6f, ((SkillChannel)c).ToString());
        }
    }

    [Test]
    public void VectorizerReadsTheEncodedSkillsAtSkillOffset()
    {
        var m = SkillModifiers.Neutral;
        m.Attack = math.exp(0.25f);
        m.Carry = math.exp(-0.75f);
        var skills = new float[InputVectorizer.SkillSlots];
        SkillInput.Encode(in m, 1f, skills);

        var v = Vectorize(skills);
        Assert.AreEqual(InputVectorizer.VectorSize, v.Length);
        Assert.AreEqual(0.25f, v[InputVectorizer.SkillOffset + (int)SkillChannel.Attack - 1], 1e-5f);
        Assert.AreEqual(-0.75f, v[InputVectorizer.SkillOffset + (int)SkillChannel.Carry - 1], 1e-5f);
        Assert.AreEqual(0.75f, v[InputVectorizer.PredispositionOffset + 2], "предрасположенность не затронута");
    }

    [Test]
    public void NeutralAndNullSkillsWriteZeros()
    {
        var neutral = new float[InputVectorizer.SkillSlots];
        SkillInput.Encode(SkillModifiers.Neutral, 1f, neutral);
        foreach (var skills in new[] { neutral, null })
        {
            var v = Vectorize(skills);
            for (int i = 0; i < InputVectorizer.SkillSlots; i++) Assert.AreEqual(0f, v[InputVectorizer.SkillOffset + i], $"slot {i}");
        }
    }

    [Test]
    public void BlindColonyWritesZerosWhileTheSkillsStillChangeStats()
    {
        var so = new SerializedFieldSetter(_rules);
        so.Set("armSkillBlindFraction", 1f);
        var registry = new ColonyRegistry();
        try
        {
            var blind = registry.Add(float2.zero, null, 4);
            Assert.AreEqual(ColonyArm.SkillBlind, blind.Arm);

            var m = SkillModifiers.Neutral;
            m.Health = 1.5f;
            m.Speed = math.exp(0.5f);
            var encoded = new float[InputVectorizer.SkillSlots];
            SkillInput.Encode(in m, 1f, encoded);

            Assert.IsNull(SkillInput.ForColony(blind, encoded));
            var v = Vectorize(SkillInput.ForColony(blind, encoded));
            for (int i = 0; i < InputVectorizer.SkillSlots; i++) Assert.AreEqual(0f, v[InputVectorizer.SkillOffset + i]);

            var baseTuning = new EntityTuning { MaxHealth = 100f, MaxEnergy = 100f, MoveSpeed = 1f, RunSpeed = 2f };
            var neutralTuning = EntityTuning.Express(in baseTuning, GeneticParameters.Neutral, CasteModifiers.Neutral, SkillModifiers.Neutral);
            var skilledTuning = EntityTuning.Express(in baseTuning, GeneticParameters.Neutral, CasteModifiers.Neutral, in m);
            Assert.Greater(skilledTuning.MaxHealth, neutralTuning.MaxHealth);

            so.Set("armSkillBlindFraction", 0f);
            var seeing = registry.Add(float2.zero, null, 4);
            Assert.AreEqual(ColonyArm.Control, seeing.Arm);
            Assert.AreSame(encoded, SkillInput.ForColony(seeing, encoded));
            Assert.AreEqual(0.5f, Vectorize(SkillInput.ForColony(seeing, encoded))[InputVectorizer.SkillOffset + (int)SkillChannel.Speed - 1], 1e-5f);
        }
        finally
        {
            registry.Dispose();
        }
    }

    [Test]
    public void SkillIndexIsTheMeanAbsoluteSlot()
    {
        Assert.AreEqual(0f, SkillInput.Index(null));
        var slots = new float[InputVectorizer.SkillSlots];
        slots[0] = 0.5f;
        slots[3] = -0.5f;
        Assert.AreEqual(1f / InputVectorizer.SkillSlots, SkillInput.Index(slots), 1e-6f);
    }

    [Test]
    public void CorrelationOfKnownPairs()
    {
        var up = new CorrelationAccumulator();
        var down = new CorrelationAccumulator();
        for (int i = 1; i <= 6; i++)
        {
            up.Add(i, 2f * i + 1f);
            down.Add(i, 10f - i);
        }
        Assert.IsTrue(up.TryGet(5, out float r));
        Assert.AreEqual(1f, r, 1e-5f);
        Assert.IsTrue(down.TryGet(5, out r));
        Assert.AreEqual(-1f, r, 1e-5f);

        var mixed = new CorrelationAccumulator();
        float[] x = { 1f, 2f, 3f, 4f, 5f };
        float[] y = { 2f, 1f, 4f, 3f, 5f };
        for (int i = 0; i < 5; i++) mixed.Add(x[i], y[i]);
        Assert.IsTrue(mixed.TryGet(5, out r));
        Assert.AreEqual(0.8f, r, 1e-5f);
    }

    [Test]
    public void CorrelationIsEmptyForFewMembersOrZeroVariance()
    {
        var few = new CorrelationAccumulator();
        for (int i = 0; i < 4; i++) few.Add(i, i);
        Assert.IsFalse(few.TryGet(5, out _));

        var flatX = new CorrelationAccumulator();
        var flatY = new CorrelationAccumulator();
        for (int i = 0; i < 8; i++)
        {
            flatX.Add(1f, i);
            flatY.Add(i, 3f);
        }
        Assert.IsFalse(flatX.TryGet(5, out _));
        Assert.IsFalse(flatY.TryGet(5, out _));
    }

    [Test]
    public void LogHeaderPlacesTheCorrelationAfterAvgFitnessAndRowsAgree()
    {
        var registry = new ColonyRegistry();
        var writer = new StringWriter();
        SimulationLog log = null;
        try
        {
            registry.Add(float2.zero, null, 8);
            log = new SimulationLog(writer);
            log.Sample(10.0, registry, 0, null, null, null);
            log.Dispose();

            var lines = writer.ToString().Split('\n', System.StringSplitOptions.RemoveEmptyEntries);
            var header = lines[0].TrimEnd('\r').Split(',');
            int fitness = System.Array.IndexOf(header, "avg_fitness");
            Assert.GreaterOrEqual(fitness, 0);
            Assert.AreEqual("skill_fitness_corr", header[fitness + 1]);
            for (int i = 1; i < lines.Length; i++)
                Assert.AreEqual(header.Length, lines[i].TrimEnd('\r').Split(',').Length, $"строка {i}");
            Assert.AreEqual("", lines[1].TrimEnd('\r').Split(',')[fitness + 1]);
        }
        finally
        {
            log?.Dispose();
            registry.Dispose();
        }
    }

    private readonly struct SerializedFieldSetter
    {
        private readonly SimulationRules _rules;

        public SerializedFieldSetter(SimulationRules rules) => _rules = rules;

        public void Set(string field, object value)
        {
            typeof(SimulationRules).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(_rules, value);
            SimulationRules.Bind(_rules);
        }
    }
}
