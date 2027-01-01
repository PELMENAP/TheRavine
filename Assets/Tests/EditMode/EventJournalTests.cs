using NUnit.Framework;

[Category("Core")]
public class EventJournalTests : RussianUiTests
{
    [SetUp]
    public void SetUp() => EventJournal.Clear();

    [TearDown]
    public void TearDown() => EventJournal.Clear();

    [Test]
    public void TheNewestLineIsFirst_AndTheOldestIsDroppedWhenFull()
    {
        for (int i = 0; i < EventJournal.Capacity + 3; i++) EventJournal.Add("line " + i, false, i);

        Assert.AreEqual(EventJournal.Capacity, EventJournal.Count);
        Assert.AreEqual("line " + (EventJournal.Capacity + 2), EventJournal.At(0).Text);
        Assert.AreEqual("line 3", EventJournal.At(EventJournal.Capacity - 1).Text);
    }

    [Test]
    public void ARepeatSoonAfterCountsUp_AndALaterOneIsANewLine()
    {
        EventJournal.Add("hurt", false, 0.0);
        EventJournal.Add("hurt", true, 1.0);
        Assert.AreEqual(1, EventJournal.Count);
        Assert.AreEqual(2, EventJournal.At(0).Times);
        Assert.IsTrue(EventJournal.At(0).Urgent);
        Assert.AreEqual("hurt x2", EventJournal.Line(in EventJournal.At(0)));

        EventJournal.Add("hurt", false, 2.0 + EventJournal.MergeSeconds);
        Assert.AreEqual(2, EventJournal.Count);
        EventJournal.Add(null, false, 20.0);
        Assert.AreEqual(2, EventJournal.Count);
    }

    [Test]
    public void AgesReadInOneUnitUpToAnHour()
    {
        Assert.AreEqual("0 с", EventJournal.Age(-1.0));
        Assert.AreEqual("59 с", EventJournal.Age(59.9));
        Assert.AreEqual("2 мин", EventJournal.Age(125.0));
        Assert.AreEqual("1 ч 5 мин", EventJournal.Age(3900.0));
    }
}
