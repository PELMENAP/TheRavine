using NUnit.Framework;
using TheRavine.Inventory;

public class HudTextTests
{
    [Test]
    public void HeirFoundContinuesAsDescendant()
    {
        Assert.AreEqual("You died (starvation). You continue as a descendant.", HudText.Succession(true, (byte)DeathCause.Starved));
    }

    [Test]
    public void NoHeirStartsElsewhere()
    {
        Assert.AreEqual("You died (fire). The line ends. A new body begins elsewhere.", HudText.Succession(false, (byte)DeathCause.Burn));
    }

    [Test]
    public void EveryCauseHasItsOwnName()
    {
        var seen = new System.Collections.Generic.HashSet<string>();
        foreach (DeathCause cause in System.Enum.GetValues(typeof(DeathCause)))
        {
            string name = HudText.CauseName((byte)cause);
            Assert.AreNotEqual(HudText.UnknownCause, name, cause.ToString());
            Assert.IsTrue(seen.Add(name), cause.ToString());
        }
    }

    [Test]
    public void UnknownCauseByteReadsAsUnknown()
    {
        Assert.AreEqual(HudText.UnknownCause, HudText.CauseName(200));
        Assert.AreEqual("You died (unknown cause). The line ends. A new body begins elsewhere.", HudText.Succession(false, 255));
    }
}
