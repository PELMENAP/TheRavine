using System;
using System.IO;
using NUnit.Framework;
using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.Inventory;

using Random = System.Random;

// A flaw follows its unit through the inventory, the ledger, both saves and every use.
[Category("Core")]
public class ItemQualityTests
{
    private static readonly ItemQuality Rough = new(40, 3);
    private static readonly ItemQuality Working = new(10, 6);

    private SimulationRules _rules;
    private CraftFixtures _things;
    private IInventoryItemInfo _block;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _things = new CraftFixtures();
        _block = _things.Item(CraftFixtures.Block);
    }

    [TearDown]
    public void TearDown()
    {
        _things.Destroy();
        TestRules.Release(_rules);
    }

    private static DefaultItem Item(IInventoryItemInfo info, int amount, ItemQuality quality)
    {
        var item = new DefaultItem((InventoryItemInfo)info);
        item.state.amount = amount;
        item.state.quality = quality;
        return item;
    }

    private static SerializableInventorySlot Slot(string title, int amount, ItemQuality quality)
        => new() { title = title, amount = amount, isEmpty = false, maxStack = 10, flaw = quality.Flaw, defect = quality.Defect };

    [Test]
    public void OnlyAFlawWithItsDefectIsAQuality()
    {
        Assert.IsTrue(ItemQuality.IsValid(0, 0));
        Assert.IsTrue(ItemQuality.IsValid(99, 12));
        Assert.IsTrue(ItemQuality.IsValid(37, 1), "another step of the rules is no error");
        Assert.IsFalse(ItemQuality.IsValid(100, 1));
        Assert.IsFalse(ItemQuality.IsValid(5, 13));
        Assert.IsFalse(ItemQuality.IsValid(5, 0));
        Assert.IsFalse(ItemQuality.IsValid(0, 1));
        Assert.AreEqual(Rough, ItemQuality.FromKey(Rough.Key));
    }

    [Test]
    public void TwoQualitiesDoNotStackAndACloneKeepsItsOwn()
    {
        using var proxy = new EventDrivenInventoryProxy(6);
        Assert.IsTrue(proxy.TryToAdd(this, Item(_block, 2, ItemQuality.Sound)));
        Assert.IsTrue(proxy.TryToAdd(this, Item(_block, 3, Rough)));
        Assert.IsTrue(proxy.TryToAdd(this, Item(_block, 1, Rough)));
        Assert.AreEqual(2, proxy.Slots[0].amount);
        Assert.AreEqual(4, proxy.Slots[1].amount);
        Assert.AreEqual(Rough, proxy.Slots[1].quality);
        Assert.IsTrue(proxy.Slots[2].isEmpty);

        Assert.IsTrue(proxy.TrySplit(this, proxy.Slots[1], 1, out InventorySlot split));
        Assert.AreEqual(Rough, split.quality);
        Assert.AreEqual(Rough, proxy.Slots[1].item.Clone().state.quality);

        proxy.TransitFromSlotToSlot(this, proxy.Slots[1], proxy.Slots[0]);
        Assert.AreEqual(2, ItemStocks.CountOf(proxy, _block.id, ItemQuality.Sound), "a swap mixes nothing");
        Assert.AreEqual(4, ItemStocks.CountOf(proxy, _block.id, Rough));
    }

    [Test]
    public void ADebitWithoutAQualityTakesTheMostFlawedFirstOnBothSides()
    {
        var ledger = new PlayerItemLedger();
        using var proxy = new EventDrivenInventoryProxy(6);
        foreach (var (amount, quality) in new[] { (2, ItemQuality.Sound), (2, Working), (2, Rough) })
        {
            ledger.Credit(_block, amount, quality);
            Assert.IsTrue(proxy.TryToAdd(this, Item(_block, amount, quality)));
        }
        Assert.AreEqual(6, ledger.Count(_block));
        Assert.IsTrue(ledger.TryDebit(_block, 3));
        Assert.AreEqual(3, InventoryMirror.Consume(proxy, this, _block.id, 3));

        foreach (IItemStock stock in new IItemStock[] { ledger, proxy })
        {
            Assert.AreEqual(0, stock.CountOf(_block.id, Rough));
            Assert.AreEqual(1, stock.CountOf(_block.id, Working));
            Assert.AreEqual(2, stock.CountOf(_block.id, ItemQuality.Sound));
        }
        Assert.IsFalse(ledger.TryDebit(_block, 2, Working));
        Assert.AreEqual(3, ledger.Count(_block));
    }

    [Test]
    public void ALayoutCannotMakeAFlawedUnitSound()
    {
        var ledger = new PlayerItemLedger();
        ledger.Credit(_block, 2, ItemQuality.Sound);
        ledger.Credit(_block, 3, Rough);
        var kinds = new[] { SlotKind.Bag, SlotKind.Bag, SlotKind.Bag };
        bool Offer(params SerializableInventorySlot[] slots) => ledger.TryUpdateLayout(slots, kinds, id => id == _block.id ? _block : null);

        Assert.IsFalse(Offer(Slot(_block.id, 5, ItemQuality.Sound), new(), new()));
        Assert.IsFalse(Offer(Slot(_block.id, 3, ItemQuality.Sound), Slot(_block.id, 2, Rough), new()));
        Assert.IsFalse(Offer(Slot(_block.id, 2, ItemQuality.Sound), Slot(_block.id, 3, Working), new()));
        Assert.IsFalse(Offer(Slot(_block.id, 2, ItemQuality.Sound), Slot(_block.id, 3, new ItemQuality(40, 0)), new()));
        Assert.AreEqual(3, ledger.Count(_block, Rough));

        Assert.IsTrue(Offer(Slot(_block.id, 1, Rough), Slot(_block.id, 2, ItemQuality.Sound), Slot(_block.id, 2, Rough)));
        var restored = new PlayerItemLedger();
        Assert.IsTrue(restored.Restore(ledger.Capture()));
        Assert.AreEqual(3, restored.Count(_block, Rough));
        Assert.AreEqual(2, restored.Count(_block, ItemQuality.Sound));
    }

    [Test]
    public void TheWorldSaveKeepsAQualityAndAnOlderSlotIsSound()
    {
        byte[] bytes = SaveCodec.Serialize(Slot("stone", 3, Rough));
        var loaded = SaveCodec.Deserialize<SerializableInventorySlot>(bytes);
        Assert.AreEqual(Rough, new ItemQuality(loaded.flaw, loaded.defect));

        // A slot of before had four fields; the first byte counts them and the two new ones are the last bytes.
        Assert.AreEqual(6, bytes[SaveArchive.HeaderBytes]);
        // Fixed legacy bytes: ~5 UTF-8 bytes, five code units, amount, isEmpty, maxStack.
        byte[] legacy = { 6, 250, 255, 255, 255, 5, 0, 0, 0, 115, 116, 111, 110, 101, 3, 0, 0, 0, 0, 10, 0, 0, 0, 40, 3 };
        var migrated = SaveCodec.Deserialize<SerializableInventorySlot>(legacy);
        Assert.AreEqual(Rough, new ItemQuality(migrated.flaw, migrated.defect));
        byte[] older = new byte[legacy.Length - 2];
        Array.Copy(legacy, older, older.Length);
        older[0] = 4;
        var old = SaveCodec.Deserialize<SerializableInventorySlot>(older);
        Assert.AreEqual("stone", old.title);
        Assert.AreEqual(3, old.amount);
        Assert.AreEqual(10, old.maxStack);
        Assert.AreEqual(ItemQuality.Sound, new ItemQuality(old.flaw, old.defect));
    }

    [Test]
    public void TheProfileKeepsAQualityAndVersionSevenIsSound()
    {
        string world = "quality_" + Guid.NewGuid().ToString("N").Substring(0, 16);
        Assert.IsTrue(WorldRegistry.TryGetSafeWorldDirectory(world, out string root));
        try
        {
            var store = new PlayerProfileStore(world);
            PlayerProfileData profile = store.Issue(out _);
            profile.Inventory = new[] { Slot("stone", 3, Rough) };
            store.Save(profile);
            Assert.IsTrue(store.TryLoad(profile.Id, out PlayerProfileData loaded));
            Assert.AreEqual(Rough, new ItemQuality(loaded.Inventory[0].flaw, loaded.Inventory[0].defect));

            string path = Path.Combine(root, "players", profile.Id.ToString("N") + ".player");
            byte[] bytes = File.ReadAllBytes(path);
            // The magic, the version, the id, the token hash, the body flag, position, health and energy, the slot count; then the slot of "stone".
            const int Header = 4 + 4 + 16 + 32 + 1 + 5 * 4 + 4;
            const int Flaw = Header + 1 + 4 + 4 + 5 + 4;
            Assert.AreEqual(Rough.Flaw, bytes[Flaw]);
            Assert.AreEqual(Rough.Defect, bytes[Flaw + 1]);
            // Version 7 also lacks the recipes at the end.
            byte[] older = new byte[bytes.Length - 2 - sizeof(ulong)];
            Array.Copy(bytes, older, Flaw);
            Array.Copy(bytes, Flaw + 2, older, Flaw, older.Length - Flaw);
            BitConverter.GetBytes(7).CopyTo(older, 4);
            File.WriteAllBytes(path, older);
            Assert.IsTrue(store.TryLoad(profile.Id, out PlayerProfileData old));
            Assert.AreEqual(3, old.Inventory[0].amount);
            Assert.AreEqual(ItemQuality.Sound, new ItemQuality(old.Inventory[0].flaw, old.Inventory[0].defect));

            foreach (var (flaw, defect) in new (byte, byte)[] { (100, 1), (5, 13), (5, 0), (0, 1) })
            {
                profile.Inventory[0].flaw = flaw;
                profile.Inventory[0].defect = defect;
                Assert.Throws<ArgumentException>(() => store.Save(profile), $"{flaw}/{defect}");
            }
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [TestCase(10)]
    [TestCase(40)]
    [TestCase(55)]
    public void TheMeanUseOfAFlawedThingIsItsShare(int flaw)
    {
        const int Rolls = 20000;
        const float Uses = 40f;
        var random = new Random(7);
        float Roll() => (float)random.NextDouble();
        var quality = new ItemQuality((byte)flaw, CraftLaw.DefectOf((int)MaterialAxis.Binding, false));
        float share = CraftLaw.ShareOf(quality);

        int whole = 0, healthy = 0;
        var toxic = new ItemQuality((byte)flaw, CraftLaw.DefectOf((int)MaterialAxis.Bioactivity, true));
        for (int i = 0; i < Rolls; i++)
        {
            if (CraftLaw.Settle(quality, Roll())) whole++;
            if (!CraftLaw.Poisons(toxic, CraftChannel.Yield | CraftChannel.Poison, Roll())) healthy++;
        }
        Assert.AreEqual(share, whole / (float)Rolls, share * .05f);
        Assert.AreEqual(share, healthy / (float)Rolls, share * .05f);

        long used = 0;
        const int Things = 4000;
        for (int i = 0; i < Things; i++)
            do used++;
            while (!CraftLaw.Breaks(Uses, quality, CraftChannel.Life, Roll()));
        Assert.AreEqual(Uses * share, used / (double)Things, Uses * share * .05);
    }

    // The world keeps no quality, so what is picked up again is sound; what fell apart is gone.
    [Test]
    public void PuttingDownAndPickingUpMakesNoUseOutOfNothing()
    {
        const int Units = 20000;
        var random = new Random(11);
        int sound = 0;
        for (int i = 0; i < Units; i++)
            if (CraftLaw.Settle(Rough, (float)random.NextDouble())) sound++;
        float before = Units * CraftLaw.ShareOf(Rough);
        Assert.AreEqual(before, sound, before * .05f);
        Assert.IsTrue(CraftLaw.Settle(ItemQuality.Sound, .9999f), "a sound unit always stays whole");
    }

    [Test]
    public void ADefectFallsOnAChannelTheThingHas()
    {
        const CraftChannel Food = CraftChannel.Yield | CraftChannel.Poison;
        byte crumbles = CraftLaw.DefectOf((int)MaterialAxis.Binding, false), weak = CraftLaw.DefectOf((int)MaterialAxis.Energy, false);
        byte toxic = CraftLaw.DefectOf((int)MaterialAxis.Bioactivity, true), blunt = CraftLaw.DefectOf((int)MaterialAxis.Hardness, false);
        Assert.AreEqual(CraftChannel.Life, CraftLaw.Loss(crumbles, CraftChannel.Life | CraftChannel.Yield));
        Assert.AreEqual(CraftChannel.Yield, CraftLaw.Loss(crumbles, Food));
        Assert.AreEqual(CraftChannel.Yield, CraftLaw.Loss(weak, CraftChannel.Life | CraftChannel.Yield));
        Assert.AreEqual(CraftChannel.Poison, CraftLaw.Loss(toxic, Food));
        Assert.AreEqual(CraftChannel.Life, CraftLaw.Loss(blunt, CraftChannel.Life));
        Assert.AreEqual(CraftChannel.Effect, CraftLaw.Loss(blunt, CraftChannel.Life | CraftChannel.Effect));
        Assert.AreEqual(CraftChannel.None, CraftLaw.Loss(0, Food));
        Assert.AreEqual(.6f, CraftLaw.YieldOf(new ItemQuality(40, weak), CraftChannel.Yield), 1e-5f);
        Assert.AreEqual(1f, CraftLaw.YieldOf(new ItemQuality(40, toxic), Food), "one defect touches one channel");
    }

    private static PlayerBody Eater(out DigestionComponent digestion)
    {
        var stats = new StatsComponent();
        stats.FillComponent(100f, 100f);
        var body = new PlayerBody();
        var genes = GeneticParameters.Neutral;
        genes.SatedFill = .9f;
        body.Configure(in genes, 0f, 0u, stats, new MortalityComponent(stats), null, SimulationRules.Active);
        digestion = new DigestionComponent();
        digestion.Configure(1000f);
        return body;
    }

    [Test]
    public void ARationFeedsByItsYieldAndItsFlaw()
    {
        ref readonly SimulationRules.RulesFrame r = ref SimulationRules.Frame;
        ObjectInfo ration = _things.Registry.Get(CraftFixtures.Ration), bolete = _things.Registry.Get(CraftFixtures.Bolete);
        var weak = new ItemQuality(40, CraftLaw.DefectOf((int)MaterialAxis.Energy, false));
        var toxic = new ItemQuality(40, CraftLaw.DefectOf((int)MaterialAxis.Bioactivity, true));

        float Eat(ObjectInfo info, ItemQuality quality, float roll, out float damage)
        {
            PlayerBody body = Eater(out DigestionComponent digestion);
            var ledger = new PlayerItemLedger();
            ledger.Credit(info.InventoryItemInfo, 1, quality);
            Assert.AreEqual(EatResult.Ok, PlayerEating.Try(body, digestion, info, ledger, in SimulationRules.Frame, out float taken, out damage, quality, roll));
            Assert.AreEqual(0, ledger.Count(info.InventoryItemInfo));
            return taken;
        }

        float plain = Eat(bolete, ItemQuality.Sound, 0f, out _), sound = Eat(ration, ItemQuality.Sound, 0f, out _);
        Assert.AreEqual(plain * 1.5f, sound, 1e-3f);
        Assert.AreEqual(sound * .6f, Eat(ration, weak, 0f, out float none), 1e-3f);
        Assert.AreEqual(0f, none);
        Assert.AreEqual(sound, Eat(ration, toxic, .5f, out none), 1e-3f);
        Assert.AreEqual(0f, none);
        Eat(ration, toxic, .7f, out float hurt);
        Assert.AreEqual(r.ToxicDamage, hurt);
        Assert.AreEqual(ObjectTraits.Derive(bolete, in r).Nutrition * 1.5f, ObjectTraits.Derive(ration, in r).Nutrition, 1e-4f);
    }

    [Test]
    public void SoundAndFlawedReservationsDoNotCountOneUnitTwice()
    {
        var reservation = new SpendReservation();
        // Five held, two of them sound: three flawed ones may be spent without touching the sound.
        reservation.Reserve("a", 3);
        Assert.IsTrue(reservation.FitsSound("a", 2, 5, 2));
        reservation.Reserve("a", 1);
        Assert.IsFalse(reservation.FitsSound("a", 2, 5, 2));
        Assert.IsTrue(reservation.FitsSound("a", 1, 5, 2));
        reservation.Reserve("a", 1, true);
        Assert.IsFalse(reservation.FitsSound("a", 1, 5, 2));
        reservation.Release("a", 4);
        Assert.IsTrue(reservation.FitsSound("a", 1, 5, 2));
        Assert.IsFalse(reservation.FitsSound("a", 2, 5, 2));
    }
}
