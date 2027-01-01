using NUnit.Framework;
using TheRavine.Base;
using TheRavine.EntityControl;

[Category("Core")]
public class MusicTests
{
    private readonly WellbeingSettings _settings = WellbeingSettings.Default;
    private WellbeingState _state;

    [SetUp]
    public void SetUp() => _state = default;

    private bool Well(float health, float energy, double now) => WellbeingRule.Evaluate(health, energy, now, in _settings, ref _state);

    [Test]
    public void ABodyIsWellOnlyAfterItStayedFedAndHealthy()
    {
        Assert.IsFalse(Well(1f, 1f, 10d));
        Assert.IsFalse(Well(1f, 1f, 10d + _settings.SettleSeconds * 0.5d));
        Assert.IsTrue(Well(1f, 1f, 10d + _settings.SettleSeconds));
    }

    [Test]
    public void ABreakStartsTheWaitAgain()
    {
        Well(1f, 1f, 0d);
        Assert.IsFalse(Well(1f, _settings.EnergyFrom - 0.01f, _settings.SettleSeconds));
        Assert.IsFalse(Well(1f, 1f, _settings.SettleSeconds + 1d));
        Assert.IsTrue(Well(1f, 1f, 2d * _settings.SettleSeconds + 1d));
    }

    [Test]
    public void ASmallLossIsForgivenAndAClearOneIsNot()
    {
        Well(1f, 1f, 0d);
        Assert.IsTrue(Well(1f, 1f, _settings.SettleSeconds));
        Assert.IsTrue(Well(_settings.HealthLost, _settings.EnergyLost, 100d));
        Assert.IsFalse(Well(_settings.HealthLost - 0.01f, 1f, 101d));
        Assert.IsFalse(Well(1f, 1f, 102d));
    }

    [Test]
    public void AnUnknownBodyIsNotWell()
    {
        Assert.IsFalse(Well(float.NaN, 1f, 0d));
        Assert.IsFalse(Well(0f, 0f, 1000d));
    }

    [Test]
    public void TheStationGoesOnByTheClock()
    {
        float[] lengths = { 100f, 0f, 50f };
        AssertAt(lengths, 0d, 0, 0f);
        AssertAt(lengths, 99d, 0, 99f);
        AssertAt(lengths, 100d, 2, 0f);
        AssertAt(lengths, 149d, 2, 49f);
        AssertAt(lengths, 150d, 0, 0f);
        AssertAt(lengths, 1510d, 0, 10f);
    }

    [Test]
    public void AStationWithoutSongsIsSilent()
    {
        Assert.IsFalse(RadioProgramme.TryLocate(null, 5d, out _, out _));
        Assert.IsFalse(RadioProgramme.TryLocate(new float[0], 5d, out _, out _));
        Assert.IsFalse(RadioProgramme.TryLocate(new[] { 0f, 0f }, 5d, out _, out _));
    }

    [Test]
    public void TheNextSongPassesOverAMissingOne()
    {
        float[] lengths = { 100f, 0f, 50f };
        Assert.AreEqual(2, RadioProgramme.Next(lengths, 0));
        Assert.AreEqual(0, RadioProgramme.Next(lengths, 2));
        Assert.AreEqual(0, RadioProgramme.Next(new[] { 100f }, 0));
    }

    [Test]
    public void SoundsHaveASwitchAndALoudnessButNoSize()
    {
        foreach (UiElement element in new[] { UiElement.MusicSound, UiElement.RadioSound, UiElement.BraamSound })
        {
            Assert.AreEqual(ViewGroup.Sound, ViewText.GroupOf(element));
            Assert.IsFalse(ViewText.HasSize(element));
            Assert.IsFalse(ViewText.HasPlace(element));
        }
        Assert.IsTrue(ViewText.HasSize(UiElement.MiningBar));
    }

    [Test]
    public void OnlyTheRareDeedsAreGreat()
    {
        Assert.IsTrue(ChronicleView.IsGreat((byte)Deed.Child));
        Assert.IsTrue(ChronicleView.IsGreat((byte)Deed.DeepLine));
        Assert.IsFalse(ChronicleView.IsGreat((byte)Deed.Hearth));
        Assert.IsFalse(ChronicleView.IsGreat((byte)Deed.Count));
    }

    private static void AssertAt(float[] lengths, double time, int index, float offset)
    {
        Assert.IsTrue(RadioProgramme.TryLocate(lengths, time, out int found, out float at));
        Assert.AreEqual(index, found);
        Assert.AreEqual(offset, at, 1e-3f);
    }
}
