using NUnit.Framework;
using TheRavine.Inventory;

[Category("Core")]
public class HudTextTests : RussianUiTests
{
    [Test]
    public void HeirFoundContinuesAsDescendant()
    {
        Assert.AreEqual("Вы погибли (голод). Вы продолжаете род в теле потомка", HudText.Succession(true, (byte)DeathCause.Starved));
    }

    [Test]
    public void NoHeirStartsElsewhere()
    {
        Assert.AreEqual("Вы погибли (пожар). Род прервался. Новая жизнь начнётся в другом месте.", HudText.Succession(false, (byte)DeathCause.Burn));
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
        Assert.AreEqual("Вы погибли (причина неизвестна). Род прервался. Новая жизнь начнётся в другом месте.", HudText.Succession(false, 255));
    }
}
