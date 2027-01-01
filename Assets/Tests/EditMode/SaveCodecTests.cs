using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using TheRavine.Base;

[Category("Regression")]
public class SaveCodecTests
{
    [Test]
    [Category("Performance")]
    public void ValueChangesOnlyOnTransitionAndStopsOnDisposal()
    {
        var value = new ObservableValue<int>(1);
        int notifications = 0;
        void Note(int _) => notifications++;
        value.Changed += Note;
        value.Value = 1;
        value.Value = 2;
        Assert.AreEqual(1, notifications);
        AllocationAssert.Zero(() => value.Value ^= 1, 100, "Value event");
        value.Changed -= Note;
        int before = notifications;
        value.Value = 4;
        value.Changed += Note;
        value.Dispose();
        value.Value = 5;
        Assert.AreEqual(before, notifications);
    }

    [Test]
    public void LegacyWorldWithEconomyMigratesWithoutReinterpretingNullableOrVectors()
    {
        using var buffer = new MemoryStream();
        using var w = new BinaryWriter(buffer);
        w.Write((byte)15);
        w.Write(42);
        w.Write(16);
        w.Write(1f);
        w.Write(2f);
        w.Write(3f);
        w.Write(4);
        w.Write(0.5f);
        w.Write(true);
        w.Write(1234L);
        w.Write(-1); // inventory
        w.Write(-1); // rule multipliers
        w.Write(byte.MaxValue); // skills
        w.Write(byte.MaxValue); // codex
        w.Write(true);
        w.Write(false);
        w.Write(2);
        w.Write((ushort)'Я');
        w.Write((ushort)'!');
        w.Write(-1);
        w.Write((byte)5);
        w.Write(1);
        w.Write(1234567890123L);
        w.Write(1);
        w.Write(3);
        w.Write(1);
        w.Write(999L);
        w.Write(1);
        w.Write(3.5f);

        var old = SaveCodec.Deserialize<WorldState>(buffer.ToArray());
        var world = SaveCodec.Deserialize<WorldState>(SaveCodec.Serialize(old));
        Assert.AreEqual(42, world.seed);
        Assert.AreEqual(3f, world.playerPosition.z);
        Assert.AreEqual(false, world.starterKitIssued);
        Assert.AreEqual("Я!", world.worldIdentity);
        Assert.IsNull(world.legacyProfileWorldId);
        Assert.AreEqual(1234567890123L, world.economy.vault);
        Assert.AreEqual(3, world.economy.colonyIds[0]);
        Assert.AreEqual(999L, world.economy.treasuries[0]);
        Assert.AreEqual(3.5f, world.economy.stone[0]);
        Assert.AreEqual(0, world.lineGeneration);
    }

    [Test]
    public void ListsReadBothLegacyEncodingsAndPreserveEmptyAndNullEntries()
    {
        byte[] old = { 4,0,0,0, 253,255,255,255, 1,0,0,0, 208,175, 1,0,0,0, 65,0, 0,0,0,0, 255,255,255,255 };
        var list = SaveCodec.Deserialize<List<string>>(old);
        CollectionAssert.AreEqual(new string[] { "Я", "A", "", null }, list);
        CollectionAssert.AreEqual(list, SaveCodec.Deserialize<List<string>>(SaveCodec.Serialize(list)));
    }

    [Test]
    public void LegacyConfigurationBeforeEconomyKeepsTheFeatureOff()
    {
        // Null strings have the same representation in both formats.
        var config = new WorldConfiguration { worldName = null, version = null, featureEconomy = true };
        byte[] current = SaveCodec.Serialize(config);
        var legacy = new byte[current.Length - SaveArchive.HeaderBytes - 1 - sizeof(int)];
        Array.Copy(current, SaveArchive.HeaderBytes, legacy, 0, legacy.Length);
        Assert.AreEqual(24, legacy[0]);
        legacy[0] = 22;
        var old = SaveCodec.Deserialize<WorldConfiguration>(legacy);
        Assert.IsFalse(old.featureEconomy);
        Assert.AreEqual(-1, old.startingSettlements);
        Assert.AreEqual(3, SaveCodec.Deserialize<WorldConfiguration>(current).startingSettlements);
        Assert.AreEqual(config.createdTime, old.createdTime);
        Assert.IsTrue(SaveCodec.Deserialize<WorldConfiguration>(current).featureEconomy);
        Array.Resize(ref current, current.Length - 1);
        Assert.Throws<InvalidDataException>(() => SaveCodec.Deserialize<WorldConfiguration>(current));
    }

    [Test]
    public void UnknownVersionWrongRootExcessCountsAndTrailingBytesAreRejected()
    {
        byte[] bytes = SaveCodec.Serialize(new WorldConfiguration());
        Assert.Throws<InvalidDataException>(() => SaveCodec.Deserialize<WorldState>(bytes));
        byte[] extended = new byte[bytes.Length + 1];
        bytes.CopyTo(extended, 0);
        Assert.Throws<InvalidDataException>(() => SaveCodec.Deserialize<WorldConfiguration>(extended));
        bytes[4]++;
        Assert.Throws<InvalidDataException>(() => SaveCodec.Deserialize<WorldConfiguration>(bytes));
        Assert.Throws<InvalidDataException>(() => SaveCodec.Deserialize<List<string>>(BitConverter.GetBytes(int.MaxValue)));
        Assert.Throws<InvalidDataException>(() => SaveCodec.Deserialize<string>(BitConverter.GetBytes(int.MaxValue)));
        Assert.Throws<NotSupportedException>(() => SaveCodec.Serialize(1));
    }
}
