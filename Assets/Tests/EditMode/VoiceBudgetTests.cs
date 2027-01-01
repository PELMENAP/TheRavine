using NUnit.Framework;
using TheRavine.SFX.Audio;

[Category("Core")]
public class VoiceBudgetTests
{
    private static VoiceBudget Default(int capacity = 28) => new(capacity, VoiceBudgetSettings.DefaultRules(), 0.05f);

    private static bool Take(VoiceBudget budget, VoiceCategory c, VoiceProtection p, float score, out VoiceTicket ticket, int group = 0)
    {
        var tickets = new VoiceTicket[1];
        bool ok = budget.TryAcquire(c, p, score, group, 1, tickets);
        ticket = tickets[0];
        return ok;
    }

    [Test]
    public void HoverFloodCannotTakeProtectedConfirmationSlots()
    {
        var budget = Default();
        int hovers = 0;
        while (hovers < 20 && Take(budget, VoiceCategory.Ui, VoiceProtection.None, 0.3f, out _)) hovers++;

        Assert.AreEqual(budget.MaxOf(VoiceCategory.Ui) - 2, hovers);
        Assert.IsTrue(Take(budget, VoiceCategory.Ui, VoiceProtection.Critical, 0.95f, out _));
        Assert.IsTrue(Take(budget, VoiceCategory.Ui, VoiceProtection.Critical, 0.95f, out _));
        Assert.AreEqual(budget.MaxOf(VoiceCategory.Ui), budget.Count(VoiceCategory.Ui));
    }

    [Test]
    public void CriticalConfirmationDisplacesAHoverWhenTheCategoryIsFull()
    {
        var budget = Default();
        for (int i = 0; i < 4; i++) Take(budget, VoiceCategory.Ui, VoiceProtection.None, 0.3f, out _);
        Take(budget, VoiceCategory.Ui, VoiceProtection.Critical, 0.95f, out _);
        Take(budget, VoiceCategory.Ui, VoiceProtection.Critical, 0.95f, out _);

        Assert.IsTrue(Take(budget, VoiceCategory.Ui, VoiceProtection.Critical, 0.95f, out _));
        Assert.AreEqual(1, budget.VictimCount);
        Assert.AreEqual(budget.MaxOf(VoiceCategory.Ui), budget.Count(VoiceCategory.Ui));
        Assert.AreEqual(3, budget.CriticalCount(VoiceCategory.Ui));
    }

    [Test]
    public void WorldBurstStaysWithinCategoryAndTotalLimits()
    {
        var budget = Default();
        var rng = new System.Random(7);
        for (int i = 0; i < 500; i++)
        {
            Take(budget, VoiceCategory.World, VoiceProtection.None, (float)rng.NextDouble(), out _);
            Assert.LessOrEqual(budget.Count(VoiceCategory.World), budget.MaxOf(VoiceCategory.World));
            Assert.LessOrEqual(budget.Total, budget.Capacity);
        }
    }

    [Test]
    public void MusicCrossfadeCountsBothTracks()
    {
        var rules = new[]
        {
            new VoiceCategoryRule(VoiceCategory.Music, 2, 3, 0, 0.8f),
            new VoiceCategoryRule(VoiceCategory.World, 0, 4, 0, 0.5f),
        };
        var budget = new VoiceBudget(4, rules, 0.05f);

        Assert.IsTrue(Take(budget, VoiceCategory.Music, VoiceProtection.Protected, 0.8f, out _));
        Assert.IsTrue(Take(budget, VoiceCategory.Music, VoiceProtection.Protected, 0.8f, out _));
        Assert.AreEqual(2, budget.Count(VoiceCategory.Music));
        Assert.AreEqual(2, budget.Total);

        int world = 0;
        while (world < 10 && Take(budget, VoiceCategory.World, VoiceProtection.None, 0.5f, out _)) world++;
        Assert.AreEqual(2, world);
        Assert.AreEqual(4, budget.Total);
    }

    [Test]
    public void UnfilledMusicReservationIsKeptFromWorldSounds()
    {
        var rules = new[]
        {
            new VoiceCategoryRule(VoiceCategory.Music, 2, 3, 0, 0.8f),
            new VoiceCategoryRule(VoiceCategory.World, 0, 4, 0, 0.5f),
        };
        var budget = new VoiceBudget(4, rules, 0.05f);

        int world = 0;
        while (world < 10 && Take(budget, VoiceCategory.World, VoiceProtection.None, 0.5f, out _)) world++;
        Assert.AreEqual(2, world);
        Assert.IsTrue(Take(budget, VoiceCategory.Music, VoiceProtection.Protected, 0.8f, out _));
        Assert.IsTrue(Take(budget, VoiceCategory.Music, VoiceProtection.Protected, 0.8f, out _));
    }

    [Test]
    public void StaleTicketLeavesTheCurrentLeaseAndCountsIntact()
    {
        var budget = Default();
        Assert.IsTrue(Take(budget, VoiceCategory.World, VoiceProtection.None, 0.5f, out VoiceTicket first));
        Assert.IsTrue(budget.Release(first));
        Assert.IsTrue(Take(budget, VoiceCategory.World, VoiceProtection.None, 0.5f, out VoiceTicket second));

        Assert.AreEqual(first.Slot, second.Slot);
        Assert.AreNotEqual(first.Generation, second.Generation);
        Assert.IsFalse(budget.Release(first));
        Assert.IsFalse(budget.Rescore(first, 0.9f));
        Assert.IsTrue(budget.IsCurrent(second));
        Assert.AreEqual(1, budget.Total);
        Assert.AreEqual(1, budget.Count(VoiceCategory.World));

        Assert.IsTrue(budget.Release(second));
        Assert.IsFalse(budget.Release(second));
        Assert.AreEqual(0, budget.Total);
        Assert.AreEqual(0, budget.Count(VoiceCategory.World));
    }

    [Test]
    public void ReplacementNeedsTheConfiguredImprovementAndTakesTheLowestScore()
    {
        var rules = new[] { new VoiceCategoryRule(VoiceCategory.World, 0, 2, 0, 0.5f) };
        var budget = new VoiceBudget(4, rules, 0.05f);
        Take(budget, VoiceCategory.World, VoiceProtection.None, 0.5f, out VoiceTicket a);
        Take(budget, VoiceCategory.World, VoiceProtection.None, 0.6f, out _);

        Assert.IsFalse(Take(budget, VoiceCategory.World, VoiceProtection.None, 0.52f, out _));
        Assert.IsTrue(Take(budget, VoiceCategory.World, VoiceProtection.None, 0.8f, out _));
        Assert.AreEqual(1, budget.VictimCount);
        Assert.AreEqual(a.Slot, budget.VictimAt(0));
        Assert.IsFalse(budget.IsCurrent(a));
    }

    [Test]
    public void RescoredActiveVoiceIsComparedOnTheSameScale()
    {
        var rules = new[] { new VoiceCategoryRule(VoiceCategory.World, 0, 1, 0, 0.5f) };
        var budget = new VoiceBudget(4, rules, 0.05f);
        Take(budget, VoiceCategory.World, VoiceProtection.None, 0.9f, out VoiceTicket active);

        Assert.IsFalse(Take(budget, VoiceCategory.World, VoiceProtection.None, 0.5f, out _));
        Assert.IsTrue(budget.Rescore(active, 0.1f));
        Assert.IsTrue(Take(budget, VoiceCategory.World, VoiceProtection.None, 0.5f, out _));
        Assert.IsFalse(budget.IsCurrent(active));
    }

    [Test]
    public void CriticalCueDisplacesAdmittedSpeechAndReportsItsGroup()
    {
        var rules = new[]
        {
            new VoiceCategoryRule(VoiceCategory.Speech, 0, 2, 0, 0.7f),
            new VoiceCategoryRule(VoiceCategory.Ui, 0, 2, 0, 0.9f),
        };
        var budget = new VoiceBudget(2, rules, 0.05f);
        var tickets = new VoiceTicket[2];
        Assert.IsTrue(budget.TryAcquire(VoiceCategory.Speech, VoiceProtection.Protected, 0.6f, 7, 2, tickets));

        Assert.IsTrue(Take(budget, VoiceCategory.Ui, VoiceProtection.Critical, 0.95f, out _));
        Assert.AreEqual(1, budget.VictimCount);
        Assert.AreEqual(7, budget.VictimGroupAt(0));
        Assert.AreEqual(1, budget.ReleaseGroup(7));
        Assert.AreEqual(1, budget.Total);
        Assert.AreEqual(0, budget.Count(VoiceCategory.Speech));
    }

    [Test]
    public void OrdinarySoundCannotDisplaceAnAdmittedPhrase()
    {
        var rules = new[]
        {
            new VoiceCategoryRule(VoiceCategory.Speech, 0, 2, 0, 0.7f),
            new VoiceCategoryRule(VoiceCategory.World, 0, 2, 0, 0.5f),
        };
        var budget = new VoiceBudget(2, rules, 0.05f);
        var tickets = new VoiceTicket[2];
        Assert.IsTrue(budget.TryAcquire(VoiceCategory.Speech, VoiceProtection.Protected, 0.1f, 3, 2, tickets));

        Assert.IsFalse(Take(budget, VoiceCategory.World, VoiceProtection.None, 1f, out _));
        Assert.AreEqual(0, budget.VictimCount);
        Assert.AreEqual(2, budget.Count(VoiceCategory.Speech));
    }

    [Test]
    public void RejectedUtteranceTakesNoVoiceAndEvictsNothing()
    {
        var rules = new[]
        {
            new VoiceCategoryRule(VoiceCategory.Speech, 0, 4, 0, 0.7f),
            new VoiceCategoryRule(VoiceCategory.World, 0, 3, 0, 0.5f),
        };
        var budget = new VoiceBudget(3, rules, 0.05f);
        for (int i = 0; i < 3; i++) Take(budget, VoiceCategory.World, VoiceProtection.None, 0.5f, out _);

        var tickets = new VoiceTicket[4];
        Assert.IsFalse(budget.TryAcquire(VoiceCategory.Speech, VoiceProtection.Protected, 0.9f, 5, 4, tickets));
        Assert.AreEqual(0, budget.VictimCount);
        Assert.AreEqual(3, budget.Count(VoiceCategory.World));
        Assert.AreEqual(3, budget.Total);
        Assert.AreEqual(0, budget.Count(VoiceCategory.Speech));
    }

    [Test]
    public void SecondPhraseIsRejectedAsAUnitWhenOnlyOneTokenFits()
    {
        var rules = new[] { new VoiceCategoryRule(VoiceCategory.Speech, 0, 3, 0, 0.7f) };
        var budget = new VoiceBudget(3, rules, 0.05f);
        var tickets = new VoiceTicket[2];

        Assert.IsTrue(budget.TryAcquire(VoiceCategory.Speech, VoiceProtection.Protected, 0.5f, 1, 2, tickets));
        Assert.IsFalse(budget.TryAcquire(VoiceCategory.Speech, VoiceProtection.Protected, 0.5f, 2, 2, tickets));
        Assert.AreEqual(2, budget.Total);
        Assert.AreEqual(0, budget.VictimCount);
    }

    [Test]
    public void ReleasingTheGroupFreesEveryToken()
    {
        var budget = Default();
        var tickets = new VoiceTicket[2];
        Assert.IsTrue(budget.TryAcquire(VoiceCategory.Speech, VoiceProtection.Protected, 0.5f, 9, 2, tickets));
        Assert.AreEqual(2, budget.ReleaseGroup(9));
        Assert.AreEqual(0, budget.Total);
        Assert.IsFalse(budget.IsCurrent(tickets[0]));
        Assert.AreEqual(0, budget.ReleaseGroup(9));
    }

    [Test]
    public void UnityPriorityIsLowerForHigherScores()
    {
        Assert.AreEqual(0, VoiceBudget.ToUnityPriority(1f));
        Assert.AreEqual(255, VoiceBudget.ToUnityPriority(0f));
        Assert.AreEqual(255, VoiceBudget.ToUnityPriority(float.NaN));
        Assert.AreEqual(0, VoiceBudget.ToUnityPriority(5f));
        Assert.Less(VoiceBudget.ToUnityPriority(0.9f), VoiceBudget.ToUnityPriority(0.1f));
    }

    [Test]
    public void CapacityFollowsTheRealVoiceCeilingMinusHeadroom()
    {
        Assert.AreEqual(28, VoiceBudget.CapacityFor(32, 4));
        Assert.AreEqual(1, VoiceBudget.CapacityFor(2, 4));
        Assert.AreEqual(VoiceBudget.MaxSlots, VoiceBudget.CapacityFor(512, 0));
    }
}
