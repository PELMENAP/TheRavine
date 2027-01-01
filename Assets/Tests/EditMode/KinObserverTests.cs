using NUnit.Framework;

[Category("Core")]
public class KinObserverTests
{
    [SetUp]
    public void SetUp() => KinObserver.Clear();

    [TearDown]
    public void TearDown() => KinObserver.Clear();

    [Test]
    public void ObserverWithoutAColonyHasNoKin()
    {
        Assert.IsFalse(KinObserver.IsKin(0));
        Assert.IsFalse(KinObserver.IsKin(3));
        Assert.IsFalse(KinObserver.IsKin(-1));
    }

    [Test]
    public void OnlyTheObserversColonyIsKin()
    {
        KinObserver.Set(3);

        Assert.IsTrue(KinObserver.IsKin(3));
        Assert.IsFalse(KinObserver.IsKin(2));
        Assert.IsFalse(KinObserver.IsKin(-1));
    }

    [Test]
    public void ChangingTheObservedBodyMovesTheKinMark()
    {
        KinObserver.Set(3);
        KinObserver.Set(5);

        Assert.IsFalse(KinObserver.IsKin(3));
        Assert.IsTrue(KinObserver.IsKin(5));
        KinObserver.Set(-4);
        Assert.AreEqual(ColonyPhenotype.NoColony, KinObserver.ColonyId);
        Assert.IsFalse(KinObserver.IsKin(5));
    }
}
