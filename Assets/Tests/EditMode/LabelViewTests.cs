using NUnit.Framework;
using Unity.Mathematics;

[Category("Core")]
public class LabelViewTests
{
    [TearDown]
    public void TearDown() => LabelView.ClearObserver();

    [Test]
    public void AHealthyCreatureShowsNoState()
    {
        Assert.AreEqual(LabelState.None, LabelView.StateOf(false, 1f, 0.35f, false, false));
        Assert.IsEmpty(LabelView.Text(LabelState.None));
    }

    [Test]
    public void OnlyTheMostPressingStateIsNamed()
    {
        Assert.AreEqual(LabelState.Panic, LabelView.StateOf(true, 0.1f, 0.35f, true, true));
        Assert.AreEqual(LabelState.Hurt, LabelView.StateOf(false, 0.1f, 0.35f, true, true));
        Assert.AreEqual(LabelState.Hungry, LabelView.StateOf(false, 1f, 0.35f, true, true));
        Assert.AreEqual(LabelState.Sick, LabelView.StateOf(false, 1f, 0.35f, false, true));
    }

    [Test]
    public void ANameStaysALittleLongerThanItTakesToAppear()
    {
        Assert.IsFalse(LabelView.IsNear(float2.zero, 10f, false), "no observer, no name");

        LabelView.SetObserver(float2.zero);
        Assert.IsTrue(LabelView.IsNear(new float2(9f, 0f), 10f, false));
        Assert.IsFalse(LabelView.IsNear(new float2(11f, 0f), 10f, false));
        Assert.IsTrue(LabelView.IsNear(new float2(11f, 0f), 10f, true));
        Assert.IsFalse(LabelView.IsNear(new float2(13f, 0f), 10f, true));
    }
}
