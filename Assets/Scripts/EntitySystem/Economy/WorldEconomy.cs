using System.Collections.Generic;
using Unity.Mathematics;
using TheRavine.Base;
using TheRavine.Generator;

// The economy of a world: its accounts, exchange, stock census and market maker, who is paid when a colony or a body begins or ends,
// the decay, and what is saved. Server only.
public sealed class WorldEconomy
{
    public const int SaveVersion = 1;
    private const int MaxRoundsPerTick = 16;

    private readonly ColonyRegistry _colonies;
    private readonly SimulationRules _rules;
    private EconomySave _saved;
    private double _lastTime = double.NaN;
    private double _elapsed;
    private long _hostRound = -1;
    private int _host;
    private bool _hosting;
    private bool _fresh;
    private double _nextCensus;
    private double _nextMaker;

    public WorldEconomy(ColonyRegistry colonies, SimulationRules rules)
    {
        _colonies = colonies;
        _rules = rules;
        Exchange = new ExchangeService(Accounts, rules);
        Maker = new MarketMaker(Exchange, Accounts, rules);
        var goods = new int[rules.EconomyGoodCount];
        for (int i = 0; i < goods.Length; i++) goods[i] = rules.GoodAt(i).objectId;
        Census = new GoodsCensus(goods);
        History = new PriceHistory(goods.Length, rules.PriceBucketCount, rules.PriceBucketSeconds);
        Exchange.History = History;
        Exchange.FeePaid = NoteFee;
    }

    public MoneyAccounts Accounts { get; } = new();
    public ExchangeService Exchange { get; }
    public MarketMaker Maker { get; }
    public GoodsCensus Census { get; }
    public PriceHistory History { get; }
    // Goods of the host that its inventory has not taken yet.
    public GoodsBag HostReturns { get; } = new();
    public long DecayRound { get; private set; }
    // Set once the colonies of the world exist; nothing is captured before that.
    public bool Bound { get; private set; }

    public static int AccountOf(ColonyState colony) => CodexAuthor.ForColony(colony.ColonyId);

    // A world without a saved economy gets its vault; an invalid block loads as an empty economy.
    public bool Load(EconomySave save)
    {
        if (save == null)
        {
            _fresh = true;
            Accounts.Mint(MoneyAccounts.Vault, _rules.VaultStartMoney);
            return true;
        }
        if (!Valid(save)) return false;

        _saved = save;
        DecayRound = save.decayRound;
        _hostRound = save.hostDecayRound;
        _elapsed = save.decayElapsed;
        Maker.Stock.Restore(save.vaultGoods, save.vaultCounts);
        HostReturns.Restore(save.hostGoods, save.hostCounts);
        Census.Restore(save.censusGoods, save.censusAverages);
        Accounts.Open(MoneyAccounts.Vault, save.vault);
        for (int i = 0; i < save.colonyIds.Length; i++)
            Accounts.Open(CodexAuthor.ForColony(save.colonyIds[i]), save.treasuries[i]);
        return true;
    }

    // founded: the colonies were created for this world rather than restored from a checkpoint.
    public void Bind(bool founded)
    {
        if (Bound) return;
        Bound = true;

        if (_fresh && founded)
        {
            for (int c = 0; c < _colonies.Count; c++)
                if (!_colonies[c].IsWild) Accounts.Mint(AccountOf(_colonies[c]), _rules.ColonyStartMoney);
        }

        if (_saved == null) return;
        for (int i = 0; i < _saved.colonyIds.Length; i++)
        {
            if (_colonies.TryGetById(_saved.colonyIds[i], out var colony) && !colony.IsWild)
            {
                colony.Nest.Stone = _saved.stone[i];
                if (_saved.storageOwed != null) colony.Nest.Storage += _saved.storageOwed[i];
                if (_saved.tradeReserve != null)
                    colony.TradeGenes = new ColonyTradeGenes { MoneyReserve = _saved.tradeReserve[i], PriceTolerance = _saved.tradeTolerance[i] };
            }
            else MoveAll(CodexAuthor.ForColony(_saved.colonyIds[i]), MoneyAccounts.Vault, MoneyReason.Extinction);
        }
        _saved = null;
    }

    public void Tick(double now, MapGenerator map = null)
    {
        if (!double.IsNaN(_lastTime)) _elapsed += math.max(now - _lastTime, 0d);
        _lastTime = now;

        double interval = math.max(_rules.MoneyDecayInterval, 1f);
        for (int i = 0; i < MaxRoundsPerTick && _elapsed >= interval; i++)
        {
            _elapsed -= interval;
            DecayRound++;
            Accounts.Decay(_rules.MoneyDecayShare);
        }

        Exchange.Step(now);
        History.Step(now, Census);
        if (map != null && now >= _nextCensus)
        {
            _nextCensus = now + _rules.CensusStepInterval;
            Census.Step(map, _rules.CensusChunksPerStep, now, _rules.CensusAverageSeconds);
        }
        if (now >= _nextMaker && Census.Passes > 0)
        {
            _nextMaker = now + _rules.MakerInterval;
            Maker.Refresh(Census, now);
        }
    }

    // An owner enters with the balance it kept outside; round is the decay round that balance is up to date with, -1 for a new owner.
    public void Join(int id, long balance, long round)
    {
        if (Accounts.Join(id, math.max(balance, 0L)) != MoneyResult.Ok) return;
        if (round < 0)
            Accounts.TryTransfer(MoneyAccounts.Vault, id, math.min(_rules.PlayerStartMoney, Accounts.BalanceOf(MoneyAccounts.Vault)), MoneyReason.PlayerStart);
        else Accounts.Decay(id, _rules.MoneyDecayShare, DecayRound - round);
    }

    // The host's balance is saved with the world, so its round is saved with the economy.
    public void JoinHost(int id, long balance)
    {
        Join(id, balance, _hostRound);
        _host = id;
        _hosting = true;
    }

    public long Leave(int id)
    {
        if (_hosting && id == _host)
        {
            _hosting = false;
            _hostRound = DecayRound;
        }
        return Accounts.Leave(id);
    }

    // As if the open lots of the owner were cancelled.
    public long Holdings(int id) => Accounts.BalanceOf(id) + Exchange.EscrowedMoney(id);

    public bool TryHostBalance(out long balance)
    {
        balance = _hosting ? Holdings(_host) : 0L;
        return _hosting;
    }

    // A dead owner without an heir leaves its money to the colony of its body, otherwise to the vault.
    public void Inherit(int deceased, ColonyState colony)
    {
        bool toColony = colony != null && !colony.IsWild && colony.MemberCount > 0;
        MoveAll(deceased, toColony ? AccountOf(colony) : MoneyAccounts.Vault, MoneyReason.Inheritance);
    }

    public void ColonyExtinct(ColonyState colony)
    {
        Exchange.CancelAll(AccountOf(colony));
        Exchange.RedirectFees(AccountOf(colony));
        MoveAll(AccountOf(colony), MoneyAccounts.Vault, MoneyReason.Extinction);
    }

    // A guest pays the colony of the nest it rests in.
    public bool TryPayRest(int payer, ColonyState host)
    {
        long fee = _rules.GuestRestFee;
        if (fee <= 0) return true;
        if (payer == AccountOf(host) || Accounts.TryTransfer(payer, AccountOf(host), fee, MoneyReason.Fee) != MoneyResult.Ok) return false;
        host.Stats.RestIncome += fee;
        return true;
    }

    private void NoteFee(int account, long fee)
    {
        if (CodexAuthor.IsColony(account) && _colonies.TryGetById(CodexAuthor.ColonyOf(account), out ColonyState colony))
            colony.Stats.PostIncome += fee;
    }

    public void ColonyReseeded(ColonyState colony)
    {
        if (colony.IsWild) return;
        Accounts.TryTransfer(MoneyAccounts.Vault, AccountOf(colony),
            math.min(_rules.ColonyStartMoney, Accounts.BalanceOf(MoneyAccounts.Vault)), MoneyReason.Reseed);
    }

    public void ColonyBudded(ColonyState parent, ColonyState child, float share)
        => Accounts.TryTransfer(AccountOf(parent), AccountOf(child),
            MoneyAccounts.Share(Accounts.BalanceOf(AccountOf(parent)), share), MoneyReason.Budding);

    public EconomySave Capture()
    {
        int civil = 0;
        for (int c = 0; c < _colonies.Count; c++)
            if (!_colonies[c].IsWild) civil++;

        var vaultStock = new GoodsBag();
        Maker.Stock.CopyTo(vaultStock);
        Exchange.EscrowedGoods(MoneyAccounts.Vault, vaultStock);
        var hostReturns = new GoodsBag();
        HostReturns.CopyTo(hostReturns);
        if (_hosting) Exchange.EscrowedGoods(_host, hostReturns);
        var held = new GoodsBag();

        var save = new EconomySave
        {
            version = SaveVersion,
            vault = Holdings(MoneyAccounts.Vault),
            colonyIds = new int[civil],
            treasuries = new long[civil],
            stone = new float[civil],
            tradeReserve = new float[civil],
            tradeTolerance = new float[civil],
            storageOwed = new float[civil],
            decayRound = DecayRound,
            hostDecayRound = _hosting ? DecayRound : _hostRound,
            decayElapsed = (float)_elapsed,
        };
        for (int c = 0, i = 0; c < _colonies.Count; c++)
        {
            var colony = _colonies[c];
            if (colony.IsWild) continue;
            save.colonyIds[i] = colony.ColonyId;
            save.treasuries[i] = Holdings(AccountOf(colony));
            held.Clear();
            Exchange.EscrowedGoods(AccountOf(colony), held);
            int blocks = held.Of(_rules.StoneBlockId);
            save.stone[i] = math.max(colony.Nest.Stone, 0f) + blocks;
            save.storageOwed[i] = blocks * _rules.StoneBlockEnergy;
            save.tradeReserve[i] = colony.TradeGenes.MoneyReserve;
            save.tradeTolerance[i] = colony.TradeGenes.PriceTolerance;
            i++;
        }
        vaultStock.Capture(out save.vaultGoods, out save.vaultCounts);
        hostReturns.Capture(out save.hostGoods, out save.hostCounts);
        Census.Capture(out save.censusGoods, out save.censusAverages);
        return save;
    }

    private void MoveAll(int from, int to, MoneyReason reason)
    {
        long balance = Accounts.BalanceOf(from);
        if (balance > 0) Accounts.TryTransfer(from, to, balance, reason);
    }

    public static bool Valid(EconomySave save)
    {
        if (save == null || save.version != SaveVersion || save.vault < 0 || save.colonyIds == null || save.treasuries == null || save.stone == null)
            return false;
        int count = save.colonyIds.Length;
        if (count > ColonyRegistry.MaxColonies || save.treasuries.Length != count || save.stone.Length != count) return false;
        if ((save.tradeReserve == null) != (save.tradeTolerance == null)) return false;
        if (save.tradeReserve != null && (save.tradeReserve.Length != count || save.tradeTolerance.Length != count)) return false;
        if (save.storageOwed != null && save.storageOwed.Length != count) return false;
        if (save.decayRound < 0 || save.hostDecayRound < -1 || save.hostDecayRound > save.decayRound ||
            !math.isfinite(save.decayElapsed) || save.decayElapsed < 0f) return false;

        if (!GoodsBag.Valid(save.vaultGoods, save.vaultCounts) || !GoodsBag.Valid(save.hostGoods, save.hostCounts)) return false;
        if ((save.censusGoods == null) != (save.censusAverages == null) || (save.censusGoods != null &&
            (save.censusGoods.Length != save.censusAverages.Length || save.censusGoods.Length > GoodsBag.MaxEntries))) return false;
        if (save.censusAverages != null)
            foreach (float average in save.censusAverages)
                if (!math.isfinite(average) || average < 0f) return false;

        var seen = new HashSet<int>();
        for (int i = 0; i < count; i++)
            if (save.colonyIds[i] < 0 || !seen.Add(save.colonyIds[i]) || save.treasuries[i] < 0 ||
                !math.isfinite(save.stone[i]) || save.stone[i] < 0f ||
                (save.tradeReserve != null && !(save.tradeReserve[i] >= 0f && save.tradeReserve[i] <= 1f)) ||
                (save.tradeTolerance != null && !(save.tradeTolerance[i] >= 0f && math.isfinite(save.tradeTolerance[i]))) ||
                (save.storageOwed != null && !(save.storageOwed[i] >= 0f && math.isfinite(save.storageOwed[i])))) return false;
        return true;
    }
}
