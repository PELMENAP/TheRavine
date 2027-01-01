using System;
using NUnit.Framework;

[Category("Regression")]
public class SlotPacketTests
{
    private static SlotPacket Spun(int grids)
    {
        var packet = new SlotPacket
        {
            Verb = CasinoVerb.Spin, Result = CasinoResult.Ok, Win = 12, Balance = 345, MaxCost = 5, HouseColony = 3,
            Grids = new byte[grids * SlotLaw.Cells],
        };
        for (int i = 0; i < packet.Grids.Length; i++) packet.Grids[i] = (byte)(i % SlotLaw.Symbols);
        return packet;
    }

    [TestCase(1)]
    [TestCase(SlotLaw.MaxGrids)]
    public void ASpinCrossesTheWire(int grids)
    {
        SlotPacket sent = Spun(grids);
        byte[] data = sent.Encode();
        Assert.LessOrEqual(data.Length, SlotPacket.MaxBytes);
        Assert.IsTrue(SlotPacket.TryDecode(data, out SlotPacket read));

        Assert.AreEqual(CasinoVerb.Spin, read.Verb);
        Assert.AreEqual(CasinoResult.Ok, read.Result);
        Assert.AreEqual(12, read.Win);
        Assert.AreEqual(345, read.Balance);
        Assert.AreEqual(5, read.MaxCost);
        Assert.AreEqual(3, read.HouseColony);
        CollectionAssert.AreEqual(sent.Grids, read.Grids);
    }

    [Test]
    public void EveryRefusalAndAnInfoCrossTheWireWithoutGrids()
    {
        foreach (CasinoResult result in Enum.GetValues(typeof(CasinoResult)))
        {
            var verb = result == CasinoResult.Ok ? CasinoVerb.Info : CasinoVerb.Spin;
            Assert.IsTrue(SlotPacket.TryDecode(new SlotPacket { Verb = verb, Result = result }.Encode(), out SlotPacket read), $"{result}");
            Assert.AreEqual(result, read.Result);
            Assert.IsEmpty(read.Grids);
        }
    }

    [Test]
    public void ADamagedPacketIsDropped()
    {
        byte[] data = Spun(2).Encode();
        Assert.IsFalse(SlotPacket.TryDecode(null, out _));
        for (int length = 0; length < data.Length; length++)
            Assert.IsFalse(SlotPacket.TryDecode(data[..length], out _), $"cut at {length}");
        var longer = new byte[data.Length + 1];
        data.CopyTo(longer, 0);
        Assert.IsFalse(SlotPacket.TryDecode(longer, out _));
        Assert.IsFalse(SlotPacket.TryDecode(Spun(SlotLaw.MaxGrids + 1).Encode(), out _), "too many grids");

        void Broken(Action<SlotPacket> damage, string what)
        {
            SlotPacket packet = Spun(1);
            damage(packet);
            Assert.IsFalse(SlotPacket.TryDecode(packet.Encode(), out _), what);
        }

        Broken(p => p.Grids[4] = SlotLaw.Symbols, "a symbol above the last");
        Broken(p => p.Verb = CasinoVerb.Spin + 1, "verb");
        Broken(p => p.Result = CasinoResult.HouseShort + 1, "result");
        Broken(p => p.Result = CasinoResult.NoMoney, "a refusal with grids");
        Broken(p => p.Grids = Array.Empty<byte>(), "a spin without grids");
        Broken(p => p.Win = -1, "win");
        Broken(p => p.Balance = -1, "balance");
        Broken(p => p.MaxCost = -1, "cover");
        Broken(p => p.HouseColony = -1, "house");
        data[0]++;
        Assert.IsFalse(SlotPacket.TryDecode(data, out _), "version");
    }
}
