using System.Collections.Generic;
using NUnit.Framework;
using TheRavine.Base;

[Category("Core")]
public class CommandHistoryTests
{
    [Test]
    public void WalksBackAndForthAndEndsWithAnEmptyLine()
    {
        var history = new CommandHistory();
        Assert.IsFalse(history.TryPrevious(out _));

        history.Add("~help");
        history.Add("~time noon");
        history.Add("~time noon");

        Assert.IsTrue(history.TryPrevious(out string entry));
        Assert.AreEqual("~time noon", entry);
        Assert.IsTrue(history.TryPrevious(out entry));
        Assert.AreEqual("~help", entry);
        Assert.IsTrue(history.TryPrevious(out entry));
        Assert.AreEqual("~help", entry);
        Assert.IsTrue(history.TryNext(out entry));
        Assert.AreEqual("~time noon", entry);
        Assert.IsTrue(history.TryNext(out entry));
        Assert.AreEqual("", entry);
        Assert.IsFalse(history.TryNext(out _));
    }

    [Test]
    public void DropsTheOldestEntryOverTheCapacity()
    {
        var history = new CommandHistory();
        for (int i = 0; i <= CommandHistory.Capacity; i++) history.Add("line " + i);

        string oldest = null;
        for (int i = 0; i < CommandHistory.Capacity * 2; i++) history.TryPrevious(out oldest);
        Assert.AreEqual("line 1", oldest);
    }

    [Test]
    public void CompletesToTheLongestCommonStart()
    {
        string[] names = { "~help", "~save", "~set", "~spawn" };
        var matches = new List<string>();

        Assert.AreEqual("~help", CommandHistory.Complete(names, "~HE", matches));
        Assert.AreEqual(1, matches.Count);
        Assert.AreEqual("~s", CommandHistory.Complete(names, "~s", matches));
        Assert.AreEqual(3, matches.Count);
        Assert.AreEqual("~zzz", CommandHistory.Complete(names, "~zzz", matches));
        Assert.AreEqual(0, matches.Count);
    }
}
