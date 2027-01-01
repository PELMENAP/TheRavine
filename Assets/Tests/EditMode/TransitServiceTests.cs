using System.Reflection;
using NUnit.Framework;
using TheRavine.Base;
using Unity.Mathematics;
using UnityEngine;

[Category("Core")]
public class TransitServiceTests
{
    private sealed class FlatWorld : ICaravanWorld
    {
        public float Speed(float2 from, float2 to) => 1f;
        public int Bodies(float2 position, float radius, int[] accounts) => 0;
        public int Recruit(float2 position, float radius, int count, int[] excluded, int excludedCount) => 0;
        public void Follow(int account, float2 position) { }
    }

    private static readonly int PlayerAccount = CodexAuthor.ForPlayer(1);
    private SimulationRules _rules;
    private ColonyRegistry _colonies;
    private WorldEconomy _economy;
    private EnergyLedger _ledger;

    private void Set(string name, object value)
    {
        typeof(SimulationRules).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(_rules, value);
        SimulationRules.Bind(_rules);
    }

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        Set("economyEnabled", true);
        Set("caravansEnabled", true);
        Set("transitEnabled", true);
        Set("transitSpeed", 25f);
        Set("transitDwellSeconds", 4f);
        Set("transitMinHeadway", 40f);
        Set("transitStopDistance", 100f);
        Set("transitStopRadius", 6f);
        Set("transitCarriageCapacity", 8);
        Set("transitFare", 5L);
        Set("caravanSpeed", 20f);
        Set("nestStorageNorm", 200f);
        Set("nestRaidPortion", 10f);

        _colonies = new ColonyRegistry();
        _colonies.Add(new float2(0f, 0f), null, 8).AddMember(new EntityModel());
        _colonies.Add(new float2(500f, 0f), null, 8).AddMember(new EntityModel());
        _colonies.Add(new float2(250f, 450f), null, 8).AddMember(new EntityModel());

        _economy = new WorldEconomy(_colonies, _rules);
        Assert.IsTrue(_economy.Load(null));
        _economy.Bind(true);
        _ledger = new EnergyLedger();
        _economy.Caravans.World = new FlatWorld();
        _economy.Caravans.Energy = _ledger;

        _colonies[0].Nest.Storage = 300f;
        _colonies[1].Nest.Storage = 0f;
        _colonies[2].Nest.Storage = 0f;
        _economy.Accounts.Mint(WorldEconomy.AccountOf(_colonies[1]), 1000);
        _economy.Accounts.Mint(PlayerAccount, 500);

        SeedNetwork();
    }

    [TearDown]
    public void TearDown()
    {
        _colonies.Dispose();
        TestRules.Release(_rules);
    }

    private void SeedNetwork()
    {
        var ids = new int[_colonies.Count];
        var nests = new float2[_colonies.Count];
        for (int i = 0; i < _colonies.Count; i++)
        {
            ids[i] = _colonies[i].ColonyId;
            nests[i] = _colonies[i].Nest.Position;
        }
        var net = TransitNetwork.BuildFromColonies(
            ids, nests,
            _rules.TransitStopDistance,
            _rules.TransitStopCandidates,
            _rules.TransitPoleSpacing,
            _rules.TransitPoleHeight,
            _rules.TransitPoleBaseClearance,
            _rules.TransitWireSag,
            _ => true, _ => 10f, _ => 0f);
        _economy.Transit.Seed(net);
    }

    private void Conserved() => Assert.AreEqual(0L, _economy.Accounts.Ledger.Residual(_economy.Accounts.Stock));

    [Test]
    public void Seed_SpacesCarriagesUniformlyByArcLength()
    {
        var transit = _economy.Transit;
        Assert.AreEqual(3, transit.CarriageCount);
        float expectedSpacing = transit.Network.TotalLength / 3f;
        for (int i = 0; i < transit.CarriageCount; i++)
            Assert.AreEqual(i * expectedSpacing, transit.GetCarriage(i).ArcDistance, 1e-2f);
    }

    [Test]
    public void Step_EnforcesDwellAndMinimumHeadwayAntiBunching()
    {
        var transit = _economy.Transit;
        // Put carriage 0 right behind carriage 1 with headway limit active.
        var c0 = transit.GetCarriage(0);
        var c1 = transit.GetCarriage(1);
        c0.DwellLeft = 0f;
        c0.DwellStopIndex = -1;
        c1.DwellLeft = 20f;
        c1.DwellStopIndex = 1;
        c0.ArcDistance = transit.Network.WrapArc(c1.ArcDistance - 50f);

        for (int i = 0; i < 40; i++) transit.Step(0.25f);

        float gap = transit.Network.ForwardDistance(c0.ArcDistance, c1.ArcDistance);
        Assert.GreaterOrEqual(gap, _rules.TransitMinHeadway - 0.1f);
        Assert.IsTrue(c1.IsDwelling);
    }

    [Test]
    public void PlayerAndAgent_ShareIdenticalBoardingAlightingAndFareRules()
    {
        var transit = _economy.Transit;
        long vaultBefore = _economy.Accounts.BalanceOf(MoneyAccounts.Vault);
        long playerBefore = _economy.Accounts.BalanceOf(PlayerAccount);
        int agentAccount = 42;
        _economy.Accounts.Mint(agentAccount, 100);

        Assert.AreEqual(TransitResult.Ok, transit.TryBoard(PlayerAccount, 0, 1, out int pCar));
        Assert.AreEqual(TransitResult.Ok, transit.TryBoard(agentAccount, 0, 1, out int aCar));
        Assert.AreEqual(pCar, aCar);
        Assert.AreEqual(playerBefore - 5, _economy.Accounts.BalanceOf(PlayerAccount));
        Assert.AreEqual(95, _economy.Accounts.BalanceOf(agentAccount));
        Assert.AreEqual(vaultBefore + 10, _economy.Accounts.BalanceOf(MoneyAccounts.Vault));
        Conserved();

        Assert.AreEqual(TransitResult.AlreadyAboard, transit.TryBoard(PlayerAccount, 0, 1, out _));
        Assert.AreEqual(TransitResult.Ok, transit.TryAlight(PlayerAccount, pCar, out int stop));
        Assert.AreEqual(0, stop);
        Assert.AreEqual(TransitResult.Ok, transit.TryAlight(agentAccount, aCar, out _));
    }

    [Test]
    public void Caravan_RidesAllThreePhases_ProtectsAirborneCargo_AndConservesEnergyAndMoney()
    {
        var seller = _colonies[0];
        var buyer = _colonies[1];
        int buyerAccount = WorldEconomy.AccountOf(buyer);
        long vaultBefore = _economy.Accounts.BalanceOf(MoneyAccounts.Vault);

        Assert.AreEqual(DealResult.Ok, _economy.Caravans.Order(buyerAccount, buyer, seller, CargoKind.Food, 50f, 100, out _));
        Assert.AreEqual(TransitPhase.ToStop, _economy.Caravans.At(0).TransitPhase);

        bool sawWaiting = false;
        bool sawRiding = false;
        bool sawFromStop = false;
        float biteWhileAirborne = 0f;

        for (int step = 0; step < 600 && _economy.Caravans.Count > 0; step++)
        {
            _economy.Transit.Step(0.5f);
            _economy.Caravans.Step(0.5f, _colonies);
            if (_economy.Caravans.Count == 0) break;

            var c = _economy.Caravans.At(0);
            if (c.TransitPhase == TransitPhase.Waiting) sawWaiting = true;
            if (c.TransitPhase == TransitPhase.Riding)
            {
                sawRiding = true;
                biteWhileAirborne += _economy.Caravans.Bite(c.Position, -1, 999, 10f, c.Id);
            }
            if (c.TransitPhase == TransitPhase.FromStop) sawFromStop = true;

            Assert.AreEqual(300f, seller.Nest.Storage + buyer.Nest.Storage + _economy.Caravans.FoodInTransit, 1e-3f);
            Assert.AreEqual(0f, c.Stuck, 1e-3f);
        }

        Assert.IsTrue(sawWaiting);
        Assert.IsTrue(sawRiding);
        Assert.IsTrue(sawFromStop);
        Assert.AreEqual(0f, biteWhileAirborne);
        Assert.AreEqual(0, _economy.Caravans.Count);
        Assert.AreEqual(50f, buyer.Nest.Storage, 1e-3f);
        Assert.AreEqual(300f, seller.Nest.Storage + buyer.Nest.Storage + _economy.Caravans.FoodInTransit, 1e-3f);
        Assert.AreEqual(vaultBefore + _rules.TransitFare, _economy.Accounts.BalanceOf(MoneyAccounts.Vault));
        Conserved();
    }

    [Test]
    public void Caravan_BuyerExtinctMidRide_ReturnsCargoToSeller()
    {
        var seller = _colonies[0];
        var buyer = _colonies[1];
        int buyerAccount = WorldEconomy.AccountOf(buyer);

        Assert.AreEqual(DealResult.Ok, _economy.Caravans.Order(buyerAccount, buyer, seller, CargoKind.Food, 40f, 80, out _));
        bool killed = false;
        for (int step = 0; step < 800 && _economy.Caravans.Count > 0; step++)
        {
            _economy.Transit.Step(0.5f);
            _economy.Caravans.Step(0.5f, _colonies);
            if (!killed && _economy.Caravans.Count > 0 && _economy.Caravans.At(0).TransitPhase == TransitPhase.Riding)
            {
                _economy.Caravans.Close(buyerAccount);
                killed = true;
            }
        }
        Assert.IsTrue(killed);
        Assert.AreEqual(0, _economy.Caravans.Count);
        Assert.AreEqual(300f, seller.Nest.Storage, 1e-3f);
        Conserved();
    }

    [Test]
    public void SaveCodec_RoundTripsWorldStateWithAndWithoutTransit()
    {
        var save = _economy.Transit.Capture();
        var state = new WorldState { seed = 77, transit = save };
        var loaded = SaveCodec.Deserialize<WorldState>(SaveCodec.Serialize(state));
        Assert.IsNotNull(loaded.transit);
        Assert.AreEqual(save.stops.Length, loaded.transit.stops.Length);
        Assert.AreEqual(save.carriages.Length, loaded.transit.carriages.Length);
        Assert.AreEqual(save.nextId, loaded.transit.nextId);

        var restored = new TransitService(_economy.Accounts, _rules);
        Assert.IsTrue(restored.Restore(loaded.transit, _ => 10f, _ => 0f));
        Assert.AreEqual(_economy.Transit.CarriageCount, restored.CarriageCount);
        Assert.AreEqual(_economy.Transit.Network.TotalLength, restored.Network.TotalLength, 1e-2f);

        var withoutTransit = new WorldState { seed = 78, transit = null };
        var loadedNull = SaveCodec.Deserialize<WorldState>(SaveCodec.Serialize(withoutTransit));
        Assert.IsNull(loadedNull.transit);
    }

    [Test]
    public void SnapshotCodec_RoundTripsValidEntriesAndRejectsMalformedPackets()
    {
        var buf = new byte[TransitSnapshotCodec.MaxMessageSize];
        var entry = new TransitSnapshotCodec.Entry
        {
            Id = 7, SpanIndex = 12, U = 0.42f, Dwell = true, PassengerCount = 3, CargoCount = 2
        };
        TransitSnapshotCodec.WriteEntry(buf, 0, entry);
        TransitSnapshotCodec.WriteHeader(buf, 1, 1000);
        int len = TransitSnapshotCodec.HeaderSize + TransitSnapshotCodec.EntrySize;

        Assert.IsTrue(TransitSnapshotCodec.TryReadHeader(buf, len, out int count, out int ttl));
        Assert.AreEqual(1, count);
        Assert.AreEqual(1000, ttl);
        Assert.IsTrue(TransitSnapshotCodec.TryReadEntry(buf, 0, out var read));
        Assert.AreEqual(entry.Id, read.Id);
        Assert.AreEqual(entry.SpanIndex, read.SpanIndex);
        Assert.AreEqual(entry.U, read.U, 1e-6f);
        Assert.AreEqual(entry.Dwell, read.Dwell);
        Assert.AreEqual(entry.PassengerCount, read.PassengerCount);
        Assert.AreEqual(entry.CargoCount, read.CargoCount);

        // Wrong version / truncated length
        buf[0] = 99;
        Assert.IsFalse(TransitSnapshotCodec.TryReadHeader(buf, len, out _, out _));
        buf[0] = TransitSnapshotCodec.Version;
        Assert.IsFalse(TransitSnapshotCodec.TryReadHeader(buf, len - 1, out _, out _));

        // Bad u (> 1)
        var bad = entry;
        bad.U = 1.5f;
        TransitSnapshotCodec.WriteEntry(buf, 0, bad);
        Assert.IsFalse(TransitSnapshotCodec.TryReadEntry(buf, 0, out _));

        // Bad dwell byte
        TransitSnapshotCodec.WriteEntry(buf, 0, entry);
        buf[TransitSnapshotCodec.HeaderSize + 12] = 2;
        Assert.IsFalse(TransitSnapshotCodec.TryReadEntry(buf, 0, out _));

        // Bad id (<= 0)
        bad = entry;
        bad.Id = 0;
        TransitSnapshotCodec.WriteEntry(buf, 0, bad);
        Assert.IsFalse(TransitSnapshotCodec.TryReadEntry(buf, 0, out _));
    }

    [Test]
    public void SimulationRules_ValidatesTransitBounds()
    {
        Set("transitStopDistance", 120f);
        Set("transitMinColonySpacing", 50f);
        typeof(SimulationRules).GetMethod("OnValidate", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(_rules, null);
        Assert.Greater(_rules.TransitMinColonySpacing, 2f * _rules.TransitStopDistance);

        Set("transitSpeed", float.NaN);
        Set("transitFare", -10L);
        Set("transitLineHeightMultiplier", float.NaN);
        typeof(SimulationRules).GetMethod("OnValidate", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(_rules, null);
        Assert.Greater(_rules.TransitSpeed, 0f);
        Assert.AreEqual(0L, _rules.TransitFare);
        Assert.AreEqual(4f, _rules.TransitLineHeightMultiplier, 1e-3f);
        Assert.AreEqual(_rules.TransitPoleHeight * 4f, _rules.TransitLinePoleHeight, 1e-3f);
    }

    [Test]
    public void Caravan_CannotAffordFareAtStop_FallsBackToWalkingInsteadOfDeadlock()
    {
        var seller = _colonies[0];
        var buyer = _colonies[1];
        int buyerAccount = WorldEconomy.AccountOf(buyer);

        Assert.AreEqual(DealResult.Ok, _economy.Caravans.Order(buyerAccount, buyer, seller, CargoKind.Food, 30f, 50, out _));
        // Drain buyer's treasury before the caravan reaches the stop so transitFare (5) fails with NoMoney.
        long remaining = _economy.Accounts.BalanceOf(buyerAccount);
        if (remaining > 0) _economy.Accounts.TryTransfer(buyerAccount, MoneyAccounts.Vault, remaining, MoneyReason.Refund);

        bool sawWalkFallback = false;
        for (int step = 0; step < 600 && _economy.Caravans.Count > 0; step++)
        {
            _economy.Transit.Step(0.5f);
            _economy.Caravans.Step(0.5f, _colonies);
            if (_economy.Caravans.Count > 0 && _economy.Caravans.At(0).TransitPhase == TransitPhase.Walk)
                sawWalkFallback = true;
        }

        Assert.IsTrue(sawWalkFallback);
        Assert.AreEqual(0, _economy.Caravans.Count);
        Assert.AreEqual(30f, buyer.Nest.Storage, 1e-3f);
        Conserved();
    }

    [Test]
    public void Caravan_RidingState_SurvivesCaptureRestoreAndReattach()
    {
        var seller = _colonies[0];
        var buyer = _colonies[1];
        int buyerAccount = WorldEconomy.AccountOf(buyer);

        Assert.AreEqual(DealResult.Ok, _economy.Caravans.Order(buyerAccount, buyer, seller, CargoKind.Food, 40f, 80, out _));
        for (int step = 0; step < 400 && _economy.Caravans.Count > 0; step++)
        {
            _economy.Transit.Step(0.5f);
            _economy.Caravans.Step(0.5f, _colonies);
            if (_economy.Caravans.Count > 0 && _economy.Caravans.At(0).TransitPhase == TransitPhase.Riding) break;
        }
        Assert.AreEqual(1, _economy.Caravans.Count);
        Assert.AreEqual(TransitPhase.Riding, _economy.Caravans.At(0).TransitPhase);
        int ridingCarriageId = _economy.Caravans.At(0).TransitCarriageId;

        _economy.Caravans.Capture(out var savedCaravans);
        var savedTransit = _economy.Transit.Capture();
        var worldState = new WorldState
        {
            seed = 99,
            transit = savedTransit,
            economy = new EconomySave
            {
                version = WorldEconomy.SaveVersion,
                vault = _economy.Accounts.BalanceOf(MoneyAccounts.Vault),
                colonyIds = new[] { _colonies[0].ColonyId, _colonies[1].ColonyId, _colonies[2].ColonyId },
                treasuries = new long[3],
                stone = new float[3],
                caravans = savedCaravans,
            }
        };
        var reloaded = SaveCodec.Deserialize<WorldState>(SaveCodec.Serialize(worldState));

        var loadedEconomy = new WorldEconomy(_colonies, _rules);
        Assert.IsTrue(loadedEconomy.Load(null));
        loadedEconomy.Bind(false);
        Assert.IsTrue(loadedEconomy.Transit.Restore(reloaded.transit, _ => 10f, _ => 0f));
        Assert.IsTrue(loadedEconomy.Caravans.Restore(reloaded.economy.caravans));
        loadedEconomy.Caravans.ReattachTransit();

        Assert.AreEqual(1, loadedEconomy.Caravans.Count);
        var c = loadedEconomy.Caravans.At(0);
        Assert.AreEqual(TransitPhase.Riding, c.TransitPhase);
        Assert.AreEqual(ridingCarriageId, c.TransitCarriageId);
        int totalCargo = 0;
        for (int i = 0; i < loadedEconomy.Transit.CarriageCount; i++)
            totalCargo += loadedEconomy.Transit.GetCarriage(i).CargoCount;
        Assert.AreEqual(1, totalCargo);
        Assert.AreEqual(0L, loadedEconomy.Accounts.Ledger.Residual(loadedEconomy.Accounts.Stock));
    }

    [Test]
    public void ReplaceContract_KeepsCarriageIdsMonotonicAndBumpsRevision()
    {
        var transit = _economy.Transit;
        int prevRev = transit.ContractRevision;
        int prevMaxId = 0;
        for (int i = 0; i < transit.CarriageCount; i++)
            prevMaxId = math.max(prevMaxId, transit.GetCarriage(i).Id);

        transit.ReplaceContract(transit.Network);
        Assert.Greater(transit.ContractRevision, prevRev);
        for (int i = 0; i < transit.CarriageCount; i++)
            Assert.Greater(transit.GetCarriage(i).Id, prevMaxId);
    }

    [Test]
    public void NetworkCodec_RoundTripsContractAndRejectsMalformedPayloads()
    {
        var buf = new byte[TransitSnapshotCodec.MaxNetworkSize];
        int len = TransitSnapshotCodec.WriteNetwork(buf, _economy.Transit.Network, 5, true);
        Assert.IsTrue(TransitSnapshotCodec.TryReadNetwork(buf, len, out int rev, out var save));
        Assert.AreEqual(5, rev);
        Assert.IsTrue(save.seeded);
        Assert.AreEqual(_economy.Transit.Network.StopCount, save.stops.Length);

        // Wrong version / truncated length / duplicate colonyId
        buf[0] = 99;
        Assert.IsFalse(TransitSnapshotCodec.TryReadNetwork(buf, len, out _, out _));
        buf[0] = TransitSnapshotCodec.NetworkVersion;
        Assert.IsFalse(TransitSnapshotCodec.TryReadNetwork(buf, len - 1, out _, out _));

        // Duplicate colony id in stop 1 matching stop 0
        System.Buffer.BlockCopy(buf, TransitSnapshotCodec.NetworkHeaderSize, buf,
            TransitSnapshotCodec.NetworkHeaderSize + TransitSnapshotCodec.NetworkEntrySize, 4);
        Assert.IsFalse(TransitSnapshotCodec.TryReadNetwork(buf, len, out _, out _));
    }
}
