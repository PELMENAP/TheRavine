using NUnit.Framework;
using TheRavine.EntityControl;

[Category("Core")]
public class PlayerControlTests
{
    [Test]
    public void RepeatedModalTransitionsAndDisposalAreSafe()
    {
        using var player = new PlayerEntity();
        Assert.AreEqual(PlayerControlMode.Suspended, player.ControlMode);
        for (int i = 0; i < 2; i++)
        {
            Assert.IsTrue(player.SetControlMode(PlayerControlMode.Active));
            Assert.IsFalse(player.SetControlMode(PlayerControlMode.Active));
            Assert.IsTrue(player.SetControlMode(PlayerControlMode.Dialogue));
            Assert.IsFalse(player.SetControlMode(PlayerControlMode.Dialogue));
            Assert.IsTrue(player.SetControlMode(PlayerControlMode.Suspended));
            Assert.IsFalse(player.SetControlMode(PlayerControlMode.Suspended));
        }
        player.Dispose();
        Assert.IsFalse(player.SetControlMode(PlayerControlMode.Active));
    }

    [Test]
    public void FocusBlocksGameplayUntilTheLastOverlayLeaves()
    {
        using var player = new PlayerEntity();
        object loading = new(), overlay = new();
        player.SetControlMode(PlayerControlMode.Active);
        try
        {
            Assert.IsTrue(PlayerUiInput.CanPlay(player));
            UiFocus.Set(loading, true);
            UiFocus.Set(overlay, true);
            Assert.IsFalse(PlayerUiInput.CanPlay(player));
            UiFocus.Set(loading, false);
            Assert.IsFalse(PlayerUiInput.CanPlay(player));
            UiFocus.Set(overlay, false);
            Assert.IsTrue(PlayerUiInput.CanPlay(player));
            player.SetControlMode(PlayerControlMode.Suspended);
            Assert.IsFalse(PlayerUiInput.CanPlay(player));
            player.SetControlMode(PlayerControlMode.Active);
            player.Dispose();
            Assert.IsFalse(PlayerUiInput.CanPlay(player));
        }
        finally
        {
            UiFocus.Set(loading, false);
            UiFocus.Set(overlay, false);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void MapSwitchCancelsBothHeldAndReleasedJump(bool held)
    {
        var charge = new JumpChargeDetector();
        charge.StartCharge();
        if (!held) charge.Release();
        charge.Cancel();
        charge.Release();
        Assert.IsFalse(charge.IsCharging);
        Assert.IsFalse(charge.JumpRequested);
        Assert.AreEqual(0f, charge.ChargeNormalized);
    }
}
