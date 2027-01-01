using System;
using NUnit.Framework;
using Unity.Mathematics;

using TheRavine.EntityControl;

// What a thing in the hands does for a blow and a flame, and how long it lasts.
[Category("Core")]
public class HeldThingTests
{
    private const float Bare = 30f;

    private static readonly byte Brittle = CraftLaw.DefectOf((int)MaterialAxis.Hardness, true);
    private static readonly byte Blunt = CraftLaw.DefectOf((int)MaterialAxis.Hardness, false);
    private static readonly byte Heavy = CraftLaw.DefectOf((int)MaterialAxis.Mass, true);
    private static readonly byte BurnsWeakly = CraftLaw.DefectOf((int)MaterialAxis.Energy, false);

    private SimulationRules _rules;
    private CraftFixtures _things;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _things = new CraftFixtures();
        _things.AddHeldThings();
    }

    [TearDown]
    public void TearDown()
    {
        _things.Destroy();
        TestRules.Release(_rules);
    }

    private HeldThing Held(int id, byte flaw = 0, byte defect = 0) => new(_things.Registry.Get(id), new ItemQuality(flaw, defect));

    private static double MeanLife(Func<float, bool> breaks, int units = 20000)
    {
        var random = new Unity.Mathematics.Random(20251225u);
        long uses = 0;
        for (int i = 0; i < units; i++)
        {
            do uses++;
            while (!breaks(random.NextFloat()));
        }
        return uses / (double)units;
    }

    [Test]
    public void TheMeanLifeIsTheExpectedOneTimesTheShare()
    {
        HeldThing sound = Held(CraftFixtures.Maul), brittle = Held(CraftFixtures.Maul, 40, Brittle), blunt = Held(CraftFixtures.Maul, 40, Blunt);
        Assert.AreEqual(40d, MeanLife(sound.BlowBreaks), 40d * .05d);
        Assert.AreEqual(24d, MeanLife(brittle.BlowBreaks), 24d * .05d);
        Assert.AreEqual(40d, MeanLife(blunt.BlowBreaks), 40d * .05d, "a blunt one strikes weaker and lasts as long");
        Assert.AreEqual(24d, MeanLife(blunt.MiningBreaks), 24d * .05d, "mining has only the life to lose");

        const float Dt = .25f;
        HeldThing torch = Held(CraftFixtures.Torch), brief = Held(CraftFixtures.Torch, 25, CraftLaw.DefectOf((int)MaterialAxis.Energy, true));
        Assert.AreEqual(160d, MeanLife(roll => torch.FlameBreaks(Dt, roll), 4000) * Dt, 160d * .05d);
        Assert.AreEqual(120d, MeanLife(roll => brief.FlameBreaks(Dt, roll), 4000) * Dt, 120d * .05d);
    }

    [Test]
    public void OnlyADefectOfTheEffectWeakensTheBlowAndOnlyAHeavyOneCostsMore()
    {
        Assert.AreEqual(1f, default(HeldThing).StrikeMul);
        Assert.AreEqual(1f, Held(CraftFixtures.Torch, 40, Blunt).StrikeMul);
        Assert.AreEqual(1.5f, Held(CraftFixtures.Maul).StrikeMul, 1e-5f);
        Assert.AreEqual(1.3f, Held(CraftFixtures.Maul, 40, Blunt).StrikeMul, 1e-5f);
        Assert.AreEqual(1.5f, Held(CraftFixtures.Maul, 40, Brittle).StrikeMul, 1e-5f);

        Assert.AreEqual(10f, default(HeldThing).StrikeCost(10f));
        Assert.AreEqual(10f, Held(CraftFixtures.Maul, 40, Blunt).StrikeCost(10f), 1e-4f);
        Assert.AreEqual(12.5f, Held(CraftFixtures.Maul, 20, Heavy).StrikeCost(10f), 1e-4f);
    }

    // An agent brings its thing by EntityModel.Held, a player by PlayerBody.Hand: the same value into the same call.
    [Test]
    public void EqualBodiesWithEqualMaulsStrikeEquallyHard()
    {
        var body = new PlayerBody();
        HeldThing agent = Held(CraftFixtures.Maul);
        body.SetHand(Held(CraftFixtures.Maul));
        HeldThing player = body.Hand;
        float dealt = CombatLaw.Damage(Bare, 1f, 1f, false, 1f, 0, _rules, in agent);
        Assert.AreEqual(1.5f * Bare, dealt, 1e-3f);
        Assert.AreEqual(dealt, CombatLaw.Damage(Bare, 1f, 1f, false, 1f, 0, _rules, in player));
        Assert.AreEqual(Bare, CombatLaw.Damage(Bare, 1f, 1f, false, 1f, 0, _rules), 1e-3f);
    }

    [Test]
    public void TheOwnerHearsOfAUnitThatBrokeAndBareHandsNeverBreak()
    {
        var body = new PlayerBody();
        int broke = 0;
        body.BindHandBreak(() => broke++);
        body.NoteBlowLanded();
        Assert.AreEqual(0, broke);

        ObjectInfo maul = _things.Registry.Get(CraftFixtures.Maul);
        CraftFixtures.Hold(maul, 1.5f, 1f, 0f);
        body.SetHand(new HeldThing(maul, ItemQuality.Sound));
        body.NoteBlowLanded();
        Assert.AreEqual(1, broke);
    }

    [Test]
    public void AFlameWarmsBurnsOutAndAWeakOneWarmsLess()
    {
        ref readonly SimulationRules.RulesFrame r = ref SimulationRules.Frame;
        var warmth = new WarmthField(4f, 64);
        HeldThing torch = Held(CraftFixtures.Torch), weak = Held(CraftFixtures.Torch, 40, BurnsWeakly), maul = Held(CraftFixtures.Maul);

        Assert.IsFalse(CreatureCore.StepHeldFlame(warmth, null, float2.zero, in maul, 1f, 0f, in r));
        Assert.AreEqual(0f, warmth.Total);
        Assert.IsFalse(CreatureCore.StepHeldFlame(warmth, null, float2.zero, in torch, 1f, .5f, in r));
        Assert.AreEqual(r.HeldFlameHeatPerSecond, warmth.Total, 1e-5f);
        Assert.IsTrue(CreatureCore.StepHeldFlame(warmth, null, float2.zero, in torch, 1f, 0f, in r));

        Assert.AreEqual(.6f, weak.FlameHeat(1f), 1e-5f);
        Assert.IsFalse(weak.FlameBreaks(0f, 0f), "no time, no wear");
    }

    [Test]
    public void AnEmberWithoutALifeNeverBurnsOut()
    {
        ObjectInfo ember = _things.Registry.Get(CraftFixtures.Torch);
        typeof(ObjectInfo).GetField("flameSeconds", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(ember, 0f);
        Assert.IsFalse(new HeldThing(ember, ItemQuality.Sound).FlameBreaks(1000f, 0f));
    }
}
