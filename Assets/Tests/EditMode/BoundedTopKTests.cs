using System;
using System.Linq;
using NUnit.Framework;

[Category("Core")]
public class BoundedTopKTests
{
    private static int[] Select(float[] scores, int k)
    {
        var top = new BoundedTopK<int>(k);
        for (int i = 0; i < scores.Length; i++) top.Offer(i, scores[i]);
        var result = new int[top.Count];
        for (int i = 0; i < result.Length; i++) result[i] = top.ItemAt(i);
        return result;
    }

    // Descending by score, earlier arrival first among equals.
    private static int[] Reference(float[] scores, int k)
        => Enumerable.Range(0, scores.Length).OrderByDescending(i => scores[i]).ThenBy(i => i).Take(k).ToArray();

    [Test]
    public void EmptyPopulationSelectsNothing()
    {
        Assert.AreEqual(0, Select(new float[0], 5).Length);
    }

    [Test]
    public void PopulationSmallerThanKIsSortedDescending()
    {
        var scores = new[] { 0.2f, 0.9f, 0.5f };
        CollectionAssert.AreEqual(new[] { 1, 2, 0 }, Select(scores, 5));
    }

    [Test]
    public void LargePopulationMatchesTheReferenceSort()
    {
        var rng = new Random(11);
        foreach (int n in new[] { 5, 6, 50, 1000, 20000 })
        {
            var scores = new float[n];
            for (int i = 0; i < n; i++) scores[i] = (float)rng.NextDouble() * 2f;
            CollectionAssert.AreEqual(Reference(scores, 5), Select(scores, 5), $"n = {n}");
        }
    }

    [Test]
    public void TiedScoresKeepArrivalOrderAndMatchTheReference()
    {
        var rng = new Random(3);
        foreach (int n in new[] { 4, 5, 9, 200 })
        {
            var scores = new float[n];
            for (int i = 0; i < n; i++) scores[i] = rng.Next(0, 3);
            CollectionAssert.AreEqual(Reference(scores, 5), Select(scores, 5), $"n = {n}");
        }

        var equal = new float[10];
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 4 }, Select(equal, 5));
    }

    [Test]
    public void ScoresAreReportedWithTheirItems()
    {
        var top = new BoundedTopK<string>(2);
        top.Offer("a", 1f);
        top.Offer("b", 3f);
        top.Offer("c", 2f);
        Assert.AreEqual(2, top.Count);
        Assert.AreEqual("b", top.ItemAt(0));
        Assert.AreEqual(3f, top.ScoreAt(0));
        Assert.AreEqual("c", top.ItemAt(1));
        Assert.AreEqual(2f, top.ScoreAt(1));
    }

    [Test]
    public void NaNRanksLastAndNeverBlocksAFiniteScore()
    {
        var scores = new[] { float.NaN, float.NaN, float.NaN, 1f, float.NaN, 0.5f };
        CollectionAssert.AreEqual(new[] { 3, 5, 0 }, Select(scores, 3));
    }

    [Test]
    public void ClearAllowsReuse()
    {
        var top = new BoundedTopK<int>(3);
        for (int i = 0; i < 10; i++) top.Offer(i, i);
        top.Clear();
        Assert.AreEqual(0, top.Count);
        top.Offer(7, 1f);
        Assert.AreEqual(1, top.Count);
        Assert.AreEqual(7, top.ItemAt(0));
    }

    [Test]
    [Category("Performance")]
    public void RepeatedSelectionAllocatesNothing()
    {
        var scores = new float[5000];
        var rng = new Random(2);
        for (int i = 0; i < scores.Length; i++) scores[i] = (float)rng.NextDouble();
        var items = new object[scores.Length];
        for (int i = 0; i < items.Length; i++) items[i] = new object();
        var top = new BoundedTopK<object>(5);

        AllocationAssert.Zero(() =>
        {
            top.Clear();
            for (int i = 0; i < scores.Length; i++) top.Offer(items[i], scores[i]);
            top.ItemAt(0);
        }, 16, "BoundedTopK.Offer");
    }
}
