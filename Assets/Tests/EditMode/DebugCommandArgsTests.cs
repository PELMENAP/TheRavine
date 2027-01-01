using NUnit.Framework;
using TheRavine.Base;

[Category("Core")]
public class DebugCommandArgsTests
{
    private static string[] Args(params string[] parts) => parts;

    [Test]
    public void SpawnAcceptsOneToSixtyFour()
    {
        Assert.AreEqual(DebugArgError.None, DebugCommandArgs.ParseSpawn(Args("~spawn", "1"), out int one));
        Assert.AreEqual(1, one);
        Assert.AreEqual(DebugArgError.None, DebugCommandArgs.ParseSpawn(Args("~spawn", "64"), out int many));
        Assert.AreEqual(64, many);
    }

    [Test]
    public void SpawnRefusesMissingNonNumericAndOutOfRange()
    {
        Assert.AreEqual(DebugArgError.Missing, DebugCommandArgs.ParseSpawn(Args("~spawn"), out _));
        Assert.AreEqual(DebugArgError.Missing, DebugCommandArgs.ParseSpawn(null, out _));
        Assert.AreEqual(DebugArgError.Missing, DebugCommandArgs.ParseSpawn(Args("~spawn", ""), out _));
        Assert.AreEqual(DebugArgError.NotNumber, DebugCommandArgs.ParseSpawn(Args("~spawn", "ten"), out _));
        Assert.AreEqual(DebugArgError.NotNumber, DebugCommandArgs.ParseSpawn(Args("~spawn", "1.5"), out _));
        Assert.AreEqual(DebugArgError.NotNumber, DebugCommandArgs.ParseSpawn(Args("~spawn", "99999999999"), out _));
        Assert.AreEqual(DebugArgError.OutOfRange, DebugCommandArgs.ParseSpawn(Args("~spawn", "0"), out _));
        Assert.AreEqual(DebugArgError.OutOfRange, DebugCommandArgs.ParseSpawn(Args("~spawn", "-3"), out _));
        Assert.AreEqual(DebugArgError.OutOfRange, DebugCommandArgs.ParseSpawn(Args("~spawn", "65"), out _));
        Assert.AreEqual(DebugArgError.TooMany, DebugCommandArgs.ParseSpawn(Args("~spawn", "2", "3"), out _));
    }

    [Test]
    public void GiveDefaultsToOne()
    {
        Assert.AreEqual(DebugArgError.None, DebugCommandArgs.ParseGive(Args("~give", "Stick"), out string id, out int amount));
        Assert.AreEqual("Stick", id);
        Assert.AreEqual(1, amount);
    }

    [Test]
    public void GiveReadsAnAmount()
    {
        Assert.AreEqual(DebugArgError.None, DebugCommandArgs.ParseGive(Args("~give", "wild-berry_2", "12"), out string id, out int amount));
        Assert.AreEqual("wild-berry_2", id);
        Assert.AreEqual(12, amount);
    }

    [Test]
    public void GiveRefusesBadInput()
    {
        Assert.AreEqual(DebugArgError.Missing, DebugCommandArgs.ParseGive(Args("~give"), out string id, out _));
        Assert.IsNull(id);
        Assert.AreEqual(DebugArgError.BadId, DebugCommandArgs.ParseGive(Args("~give", "../x"), out _, out _));
        Assert.AreEqual(DebugArgError.BadId, DebugCommandArgs.ParseGive(Args("~give", "two words"), out _, out _));
        Assert.AreEqual(DebugArgError.BadId, DebugCommandArgs.ParseGive(Args("~give", new string('a', DebugCommandArgs.MaxIdLength + 1)), out _, out _));
        Assert.AreEqual(DebugArgError.NotNumber, DebugCommandArgs.ParseGive(Args("~give", "Stick", "many"), out _, out _));
        Assert.AreEqual(DebugArgError.OutOfRange, DebugCommandArgs.ParseGive(Args("~give", "Stick", "0"), out _, out int amount));
        Assert.AreEqual(1, amount);
        Assert.AreEqual(DebugArgError.OutOfRange, DebugCommandArgs.ParseGive(Args("~give", "Stick", "-1"), out _, out _));
        Assert.AreEqual(DebugArgError.OutOfRange, DebugCommandArgs.ParseGive(Args("~give", "Stick", (DebugCommandArgs.MaxGiveParse + 1).ToString()), out _, out _));
        Assert.AreEqual(DebugArgError.TooMany, DebugCommandArgs.ParseGive(Args("~give", "Stick", "1", "2"), out _, out _));
    }

    [Test]
    public void TeleportReadsTwoOrThreeCoordinatesAndOffsets()
    {
        Assert.AreEqual(DebugArgError.None, DebugCommandArgs.ParseTeleport(Args("~tp", "12.5", "-40"), 1f, 2f, 3f, out float x, out float? y, out float z));
        Assert.AreEqual(12.5f, x);
        Assert.IsNull(y);
        Assert.AreEqual(-40f, z);

        Assert.AreEqual(DebugArgError.None, DebugCommandArgs.ParseTeleport(Args("~tp", "~10", "~", "~-3"), 1f, 2f, 3f, out x, out y, out z));
        Assert.AreEqual(11f, x);
        Assert.AreEqual(2f, y);
        Assert.AreEqual(0f, z);

        Assert.AreEqual(DebugArgError.None, DebugCommandArgs.ParseTeleport(Args("~tp", "i", "5", "6"), 1f, 2f, 3f, out x, out y, out z));
        Assert.AreEqual(5f, x);
        Assert.IsNull(y);
        Assert.AreEqual(6f, z);
    }

    [Test]
    public void TeleportRefusesBadInput()
    {
        Assert.AreEqual(DebugArgError.Missing, DebugCommandArgs.ParseTeleport(Args("~tp", "1"), 0f, 0f, 0f, out _, out _, out _));
        Assert.AreEqual(DebugArgError.TooMany, DebugCommandArgs.ParseTeleport(Args("~tp", "1", "2", "3", "4"), 0f, 0f, 0f, out _, out _, out _));
        Assert.AreEqual(DebugArgError.NotNumber, DebugCommandArgs.ParseTeleport(Args("~tp", "NaN", "2"), 0f, 0f, 0f, out _, out _, out _));
        Assert.AreEqual(DebugArgError.OutOfRange, DebugCommandArgs.ParseTeleport(Args("~tp", "1", "2000000"), 0f, 0f, 0f, out _, out _, out _));
        Assert.AreEqual(DebugArgError.OutOfRange, DebugCommandArgs.ParseTeleport(Args("~tp", "~900000", "0"), 900000f, 0f, 0f, out _, out _, out _));
    }

    [Test]
    public void StackLimitBoundsTheAmount()
    {
        Assert.AreEqual(DebugArgError.None, DebugCommandArgs.CheckStack(1, 16));
        Assert.AreEqual(DebugArgError.None, DebugCommandArgs.CheckStack(16, 16));
        Assert.AreEqual(DebugArgError.OutOfRange, DebugCommandArgs.CheckStack(17, 16));
        Assert.AreEqual(DebugArgError.OutOfRange, DebugCommandArgs.CheckStack(0, 16));
        Assert.AreEqual(DebugArgError.OutOfRange, DebugCommandArgs.CheckStack(1, 0));
    }
}
