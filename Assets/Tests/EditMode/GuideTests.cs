using System;
using System.Collections.Generic;
using NUnit.Framework;

using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.Inventory;

[Category("Core")]
public class GuideTests : RussianUiTests
{
    private const float Range = 10f;

    private sealed class FakeStore : IIntStore
    {
        public int Mask;

        public int Load(string key, int fallback) => key == "ravine.guide" ? Mask : fallback;

        public void Save(string key, int mask)
        {
            Assert.AreEqual("ravine.guide", key);
            Mask = mask;
        }
    }

    private static int Learned(params GuideTopic[] topics)
    {
        int mask = 0;
        foreach (GuideTopic topic in topics) mask |= GuideRule.Bit(topic);
        return mask;
    }

    private static GuideLesson Select(in GuideFacts facts, int learned) => GuideRule.Select(in facts, learned, learned, Range);

    private static GuideFacts Member() => new() { Body = true, HasColony = true, NestSeen = true, NestDistance = 40f };

    [Test]
    public void EveryLessonHasATopicAndText()
    {
        var facts = new GuideFacts();
        for (int i = 1; i < (int)GuideLesson.Count; i++)
        {
            var lesson = (GuideLesson)i;
            Assert.Less((int)GuideRule.TopicOf(lesson), (int)GuideTopic.Count, lesson.ToString());
            Assert.IsNotEmpty(GuideView.Reason(lesson, in facts), lesson.ToString());
            Assert.IsNotEmpty(GuideView.Act(lesson, in facts), lesson.ToString());
        }
        Assert.AreEqual(GuideTopic.Count, GuideRule.TopicOf(GuideLesson.None));
    }

    [Test]
    public void TextFitsTheCapWithTheLongestValues()
    {
        string name = new('x', 200);
        for (int sector = 0; sector < 8; sector++)
        {
            var facts = new GuideFacts
            {
                NestDistance = 99999f, FoodDistance = 99999f, SiteDistance = 99999f, JoinSecondsLeft = 99999f,
                NestSector = sector, FoodSector = sector, SiteSector = sector,
                FoodName = name, TaskItemName = name, MaterialName = name, FuelSourceName = name,
            };
            for (int i = 1; i < (int)GuideLesson.Count; i++)
            {
                string text = GuideView.Act((GuideLesson)i, in facts);
                Assert.Less(text.Length, GuideView.MaxText, text);
            }
        }
    }

    [Test]
    public void MovingComesFirst()
    {
        var facts = new GuideFacts { Body = true, Hungry = true, HasFood = true };
        Assert.AreEqual(GuideLesson.Move, Select(in facts, 0));
        Assert.AreEqual(GuideLesson.Eat, Select(in facts, Learned(GuideTopic.Move)));
    }

    [Test]
    public void HungerWithoutFoodLeadsToFoodInSightOnly()
    {
        var facts = new GuideFacts { Body = true, Hungry = true, FoodSeen = true, FoodDistance = 30f };
        Assert.AreEqual(GuideLesson.FindFood, Select(in facts, Learned(GuideTopic.Move)));
        facts.FoodSeen = false;
        Assert.AreEqual(GuideLesson.None, Select(in facts, Learned(GuideTopic.Move)));
    }

    [Test]
    public void AStrangerIsLedToANestAndThroughTheStay()
    {
        int learned = Learned(GuideTopic.Move, GuideTopic.PickUp);
        var facts = new GuideFacts { Body = true, JoinSeconds = 60f, JoinSecondsLeft = 60f };
        Assert.AreEqual(GuideLesson.None, Select(in facts, learned));
        facts.NestSeen = true;
        Assert.AreEqual(GuideLesson.FindNest, Select(in facts, learned));
        facts.JoinSecondsLeft = 20f;
        Assert.AreEqual(GuideLesson.JoinNest, Select(in facts, learned));
    }

    [Test]
    public void ATaskIsTaughtStepByStep()
    {
        int learned = Learned(GuideTopic.Move, GuideTopic.PickUp, GuideTopic.Colony);
        GuideFacts facts = Member();
        facts.HasTask = true;
        facts.TaskKind = TaskKind.BringFood;
        Assert.AreEqual(GuideLesson.GetFood, Select(in facts, learned));
        facts.HasTaskItem = true;
        Assert.AreEqual(GuideLesson.SelectItem, Select(in facts, learned));
        facts.TaskItemActive = true;
        Assert.AreEqual(GuideLesson.CarryHome, Select(in facts, learned));
        facts.AtNest = true;
        Assert.AreEqual(GuideLesson.Deposit, Select(in facts, learned));
    }

    [Test]
    public void FuelIsAskedForOnlyWhereItCanBeFound()
    {
        GuideFacts facts = Member();
        facts.HasTask = true;
        facts.TaskKind = TaskKind.BringFuel;
        int learned = Learned(GuideTopic.Move, GuideTopic.PickUp, GuideTopic.Colony);
        Assert.AreEqual(GuideLesson.None, Select(in facts, learned));
        facts.FuelSourceName = "Branch";
        Assert.AreEqual(GuideLesson.GetFuel, Select(in facts, learned));
        StringAssert.Contains("Branch", GuideView.Act(GuideLesson.GetFuel, in facts));
        facts.FuelSourceName = null;
        facts.FuelSeen = true;
        Assert.AreEqual(GuideLesson.GetFuel, Select(in facts, learned));
    }

    [Test]
    public void ATerminalIsExplainedOnlyBesideOne()
    {
        int learned = Learned(GuideTopic.Move, GuideTopic.PickUp);
        var facts = new GuideFacts { Body = true };
        Assert.AreEqual(GuideLesson.None, Select(in facts, learned));
        facts.AtTerminal = true;
        Assert.AreEqual(GuideLesson.Terminal, Select(in facts, learned));
        Assert.AreEqual(GuideLesson.None, Select(in facts, learned | Learned(GuideTopic.Terminal)));
        StringAssert.Contains(KeyHints.Of(HintAction.Market).Keys, GuideView.Act(GuideLesson.Terminal, in facts));
    }

    [Test]
    public void ASlotMachineIsExplainedOnlyBesideOneAndAfterTheTerminal()
    {
        int learned = Learned(GuideTopic.Move, GuideTopic.PickUp);
        var facts = new GuideFacts { Body = true };
        Assert.AreEqual(GuideLesson.None, Select(in facts, learned));
        facts.AtSlotMachine = true;
        Assert.AreEqual(GuideLesson.SlotMachine, Select(in facts, learned));
        Assert.AreEqual(GuideLesson.None, Select(in facts, learned | Learned(GuideTopic.SlotMachine)));
        StringAssert.Contains(KeyHints.Of(HintAction.Slot).Keys, GuideView.Act(GuideLesson.SlotMachine, in facts));
        facts.AtTerminal = true;
        Assert.AreEqual(GuideLesson.Terminal, Select(in facts, learned));
    }

    [Test]
    public void SkillsWaitForTheFirstWorkForTheColony()
    {
        int learned = Learned(GuideTopic.Move, GuideTopic.PickUp, GuideTopic.Colony);
        GuideFacts facts = Member();
        Assert.AreEqual(GuideLesson.None, Select(in facts, learned));
        Assert.AreEqual(GuideLesson.Skills, Select(in facts, learned | Learned(GuideTopic.Deposit)));
        Assert.AreEqual(GuideLesson.Chronicle, Select(in facts, learned | Learned(GuideTopic.Deposit, GuideTopic.Skills)));
    }

    [Test]
    public void ALearnedTopicIsSavedAndStaysAwayAfterALoad()
    {
        var store = new FakeStore();
        new GuideState(store).Learn(GuideTopic.Move);

        var next = new GuideState(store);
        Assert.IsTrue(next.IsLearned(GuideTopic.Move));
        Assert.IsFalse(next.IsLearned(GuideTopic.Eat));
    }

    [Test]
    public void AnIgnoredLessonRestsAndComesBack()
    {
        GuideSettings settings = GuideSettings.Default;
        var state = new GuideState(new FakeStore());
        var facts = new GuideFacts();
        double now = 100d;
        Assert.AreEqual(GuideLesson.Move, state.Step(in facts, now, in settings));

        GuideLesson lesson = GuideLesson.Move;
        double end = now + settings.ShowSeconds + 1d;
        while (now < end) lesson = state.Step(in facts, now += 0.25d, in settings);
        Assert.AreNotEqual(GuideLesson.Move, lesson);

        Assert.AreEqual(GuideLesson.Move, state.Step(in facts, now + settings.RestSeconds + 1d, in settings));
    }

    [Test]
    public void TheWayToANestDoesNotTimeOutWhileThePlayerNears()
    {
        GuideSettings settings = GuideSettings.Default;
        var state = new GuideState(new FakeStore { Mask = Learned(GuideTopic.Move, GuideTopic.PickUp) });
        var facts = new GuideFacts { Body = true, NestSeen = true, NestDistance = 500f };
        double end = settings.ShowSeconds * 3d;
        for (double now = 1d; now < end; now += 0.25d)
        {
            facts.NestDistance -= 1f;
            Assert.AreEqual(GuideLesson.FindNest, state.Step(in facts, now, in settings));
        }
    }

    [Test]
    public void AStayThatRestartsInTheNestRests()
    {
        GuideSettings settings = GuideSettings.Default;
        var state = new GuideState(new FakeStore { Mask = Learned(GuideTopic.Move, GuideTopic.PickUp) });
        var facts = new GuideFacts { Body = true, JoinSeconds = 60f, JoinSecondsLeft = 1f };
        Assert.AreEqual(GuideLesson.JoinNest, state.Step(in facts, 1d, in settings));
        facts.JoinSecondsLeft = 59f;
        Assert.AreEqual(GuideLesson.None, state.Step(in facts, 1.25d, in settings));
    }

    [Test]
    public void OffKeepsWhatIsLearnedAndResetForgetsIt()
    {
        GuideSettings settings = GuideSettings.Default;
        var store = new FakeStore();
        var state = new GuideState(store);
        var facts = new GuideFacts();
        state.Learn(GuideTopic.Rest);
        state.SetEnabled(false);
        Assert.AreEqual(GuideLesson.None, state.Step(in facts, 1d, in settings));
        Assert.IsFalse(new GuideState(store).Enabled);
        Assert.IsTrue(state.IsLearned(GuideTopic.Rest));

        state.Reset();
        Assert.IsTrue(state.Enabled);
        Assert.IsFalse(state.IsLearned(GuideTopic.Rest));
    }

    [Test]
    public void EveryDepositResultHasItsOwnText()
    {
        var seen = new HashSet<string>();
        foreach (FuelDepositResult result in Enum.GetValues(typeof(FuelDepositResult)))
        {
            string text = HudText.DepositResult((byte)result);
            Assert.AreNotEqual(HudText.UnknownResult, text, result.ToString());
            Assert.IsTrue(seen.Add(text), result.ToString());
        }
        Assert.AreEqual(HudText.UnknownResult, HudText.DepositResult(200));
    }

    [Test]
    public void ABirthAndAFailedCourtshipReadApart()
    {
        Assert.AreEqual(HudText.ChildBorn, HudText.Birth(BirthOutcome.Born));
        Assert.AreEqual("Детёныш не родился — нет согласной пары", HudText.Birth(BirthOutcome.Failed(ColonyStats.BirthFailure.NoConsent)));
        Assert.AreEqual("Ухаживание невозможно — нет свободных мест", HudText.CourtRefusal((byte)CourtResult.NoFreeSlot));
    }
}
