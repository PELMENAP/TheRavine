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
    private double _nextDeals;

    public WorldEconomy(ColonyRegistry colonies, SimulationRules rules)
    {
        _colonies = colonies;
        _rules = rules;
        Exchange = new ExchangeService(Accounts, rules);
        Maker = new MarketMaker(Exchange, Accounts, rules);
        Shadows = new ShadowMarket(Exchange, Accounts, Maker, rules);
        var goods = new int[rules.EconomyGoodCount];
        for (int i = 0; i < goods.Length; i++) goods[i] = rules.GoodAt(i).objectId;
        Census = new GoodsCensus(goods);
        History = new PriceHistory(goods.Length, rules.PriceBucketCount, rules.PriceBucketSeconds);
        Exchange.History = History;
        Activity = new MarketActivity(rules);
        Exchange.Filled = RecordFill;
        Exchange.FeePaid = NoteFee;
        Bounties = new BountyBoard(Accounts, rules);
        Lessons = new LessonBook(Accounts, rules);
        News = new NewsMarket(Accounts, rules);
        Caravans = new CaravanTrade(Accounts, rules);
        Transit = new TransitService(Accounts, rules);
        Caravans.Transit = Transit;
        Loans = new LoanBook(Accounts, rules) { Holdings = Holdings };
        Peddlers = new PeddlerTrade(this, rules);
        _books = new IDealBook[] { Bounties, Lessons, News, Caravans, Loans };
    }

    public LoanBook Loans { get; }

    private double _lastDeals = double.NaN;
    public CaravanTrade Caravans { get; }
    public TransitService Transit { get; }
    public PeddlerTrade Peddlers { get; }
    // Which goods are plant food; the food price of caravans and colonies.
    public System.Func<int, bool> IsPlantFood { get; set; }

    // Who each joined player is between sessions, and the trust of those away.
    private readonly Dictionary<int, string> _keys = new();
    private readonly Dictionary<string, float> _awayTrust = new();
    private readonly List<int> _sellers = new();
    public LessonBook Lessons { get; }
    // Raised before the open deals are stepped.
    public System.Action DealsStepped { get; set; }
    public NewsMarket News { get; }

    private readonly IDealBook[] _books;
    private int[] _creatures = new int[16];
    public BountyBoard Bounties { get; }
    // A part of the loaded save beyond the accounts was invalid and was dropped.
    public bool PartsRejected { get; private set; }

    public MoneyAccounts Accounts { get; } = new();
    public ExchangeService Exchange { get; }
    public MarketMaker Maker { get; }
    public ShadowMarket Shadows { get; }
    public GoodsCensus Census { get; }
    public PriceHistory History { get; }
    public MarketActivity Activity { get; }
    public ColonyRegistry Colonies => _colonies;
    private bool _warming, _loaded;
    private void RecordFill(int buyer, int seller, int good, int quantity, long price)
    {
        if (_warming || buyer == seller) return;
        Activity.Fill(_rules.EconomyGoodIndex(good), quantity, price, Shadows.IsShadow(buyer) || Shadows.IsShadow(seller),
            buyer == MoneyAccounts.Vault || seller == MoneyAccounts.Vault);
    }

    private void Observe(double dt, bool saving = false)
    {
        if (!saving && !Activity.Due(dt))
        {
            Activity.Step(dt, 0, 0, 0, 0, 0);
            return;
        }
        double food = 0, fuel = 0, produced = 0, stone = 0, eaten = 0, burned = 0;
        int workers = 0;
        for (int i = 0; i < _colonies.Count; i++)
        {
            var c = _colonies[i];
            if (c.IsWild) continue;
            produced += c.ProducedFood;
            stone += c.ProducedStone;
            eaten += c.ConsumedFood;
            burned += c.ConsumedFuel;
            c.ProducedFood = c.ProducedStone = c.ConsumedFood = c.ConsumedFuel = 0;
            if (c.MemberCount == 0) continue;
            workers += c.AdultCount;
            food += c.Nest.Storage;
            fuel += c.Fuel;
        }
        double unit = 0, block = 0;
        for (int i = 0; i < _rules.EconomyGoodCount; i++)
        {
            var good = _rules.GoodAt(i);
            if (good.objectId == _rules.StoneBlockId) block = good.basePrice;
            if (IsPlantFood != null && IsPlantFood(good.objectId) && (unit == 0 || good.basePrice < unit))
                unit = good.basePrice;
        }
        if (unit > 0) unit /= math.max(1f, TheRavine.EntityControl.PlayerEating.Nutrition(FoodKind.Plant, in SimulationRules.Frame));
        Activity.Record(produced * unit + stone * block, eaten, burned);
        double money = Accounts.Stock - Accounts.BalanceOf(MoneyAccounts.Vault) - Shadows.Money;
        Activity.Step(dt, workers, money, Loans.Debt, food, fuel);
    }
    // Goods of the host that its inventory has not taken yet.
    public GoodsBag HostReturns { get; } = new();
    public long DecayRound { get; private set; }
    // Set once the colonies of the world exist; nothing is captured before that.
    public bool Bound { get; private set; }

    public static int AccountOf(ColonyState colony) => CodexAuthor.ForColony(colony.ColonyId);

    // A world without a saved economy gets its vault; an invalid block loads as an empty economy.
    public bool Load(EconomySave save)
    {
        if (_loaded) return false;
        _loaded = true;
        if (save == null)
        {
            _fresh = true;
            Accounts.Mint(MoneyAccounts.Vault, _rules.VaultStartMoney);
            return true;
        }
        if (!Valid(save)) return false;

        if (!Activity.Restore(save.activity) || !History.Restore(save.prices)) PartsRejected = true;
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
        if (!Shadows.Restore(save.shadowGoods, save.shadowCounts)) PartsRejected = true;
        LoadWallets(save);
        LoadKnowledge(save);
        if (!Caravans.Restore(save.caravans)) PartsRejected = true;
        if (!Loans.Restore(save.loans, save.credit)) PartsRejected = true;
        return true;
    }

    // founded: the colonies were created for this world rather than restored from a checkpoint.
    public void Bind(bool founded)
    {
        if (Bound) return;
        Bound = true;

        // Colonies founded now are young, and owe nothing of what their places owed before.
        Loans.Reconcile(_colonies, founded);
        if (founded)
        {
            Loans.Clear();
            for (int c = 0; c < _colonies.Count; c++)
                if (!_colonies[c].IsWild) Loans.Found(_colonies[c].ColonyId);
        }

        if (_fresh && founded)
        {
            for (int c = 0; c < _colonies.Count; c++)
                if (!_colonies[c].IsWild) Accounts.Mint(AccountOf(_colonies[c]), _rules.ColonyStartMoney);
        }

        if (_saved == null) return;
        // Founders are new creatures: no saved wallet has an owner among them.
        if (founded) SettleCreatures(null);
        for (int i = 0; i < _saved.colonyIds.Length; i++)
        {
            if (_colonies.TryGetById(_saved.colonyIds[i], out var colony) && !colony.IsWild)
            {
                colony.Nest.Stone = _saved.stone[i];
                if (_saved.storageOwed != null) colony.Nest.Storage += _saved.storageOwed[i];
                var genes = colony.TradeGenes;
                if (_saved.tradeReserve != null)
                {
                    genes.MoneyReserve = _saved.tradeReserve[i];
                    genes.PriceTolerance = _saved.tradeTolerance[i];
                }
                if (_saved.tradeLend != null) genes.LendReadiness = _saved.tradeLend[i];
                colony.TradeGenes = genes;
            }
            else MoveAll(CodexAuthor.ForColony(_saved.colonyIds[i]), MoneyAccounts.Vault, MoneyReason.Extinction);
        }
        _saved = null;
    }

    // Only the exchange has a prehistory. Never advance survival, loans or money decay.
    private void WarmMarket(double now)
    {
        if (!_fresh || !Shadows.Allowed || !_rules.ShadowMarketEnabled || Shadows.Count == 0) return;
        _warming = true;
        long trades = Exchange.Trades, volume = Exchange.Volume;
        double step = math.max(1f, math.min(_rules.ShadowInterval, _rules.MakerInterval));
        double nextQuote = double.NegativeInfinity;
        for (int i = _rules.MarketWarmupSteps; i > 0; i--)
        {
            double at = now - i * step;
            Exchange.Step(at);
            History.Step(at, Census);
            if (at >= nextQuote)
            {
                Maker.QuoteBasePrices(at);
                nextQuote = at + _rules.MakerInterval;
            }
            Shadows.Step(at);
        }
        _warming = false;
        Activity.WarmFills = Exchange.Trades - trades;
        Activity.WarmVolume = Exchange.Volume - volume;
    }

    public void Tick(double now, MapGenerator map = null)
    {
        if (double.IsNaN(_lastTime)) WarmMarket(now);
        double delta = double.IsNaN(_lastTime) ? 0 : math.max(0, now - _lastTime);
        _elapsed += delta;
        Observe(delta);
        _lastTime = now;

        double interval = math.max(_rules.MoneyDecayInterval, 1f);
        for (int i = 0; i < MaxRoundsPerTick && _elapsed >= interval; i++)
        {
            _elapsed -= interval;
            DecayRound++;
            Accounts.Decay(_rules.MoneyDecayShare);
        }

        float deltaF = (float)delta;
        Transit.Step(deltaF);
        Exchange.Step(now);
        if (now >= _nextDeals)
        {
            _nextDeals = now + _rules.DealStepInterval;
            DealsStepped?.Invoke();
            Bounties.Step(now);
            Lessons.Step(now);
            Lessons.Seek(now);
            News.Step(now);
            float dt = double.IsNaN(_lastDeals) ? 0f : (float)math.max(now - _lastDeals, 0d);
            Caravans.Step(dt, _colonies);
            Peddlers.Step(dt, now, _colonies);
            Loans.Step(dt, _colonies);
            _lastDeals = now;
        }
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
        Shadows.Step(now);
    }

    // An owner enters with the balance it kept outside; round is the decay round that balance is up to date with, -1 for a new owner.
    // key names a player between sessions; what is kept for it returns with it.
    public void Join(int id, long balance, long round, string key = null)
    {
        if (key != null)
        {
            _keys[id] = key;
            if (_awayTrust.Remove(key, out float trust)) News.SetTrust(id, trust);
        }
        if (Accounts.Join(id, math.max(balance, 0L)) != MoneyResult.Ok) return;
        if (round < 0)
            Accounts.TryTransfer(MoneyAccounts.Vault, id, math.min(_rules.PlayerStartMoney, Accounts.BalanceOf(MoneyAccounts.Vault)), MoneyReason.PlayerStart);
        else Accounts.Decay(id, _rules.MoneyDecayShare, DecayRound - round);
        // What waited for the owner arrives after the rounds it missed.
        if (key != null) Loans.LenderBack(key, id);
    }

    // The host's balance is saved with the world, so its round is saved with the economy.
    public void JoinHost(int id, long balance, string key = null)
    {
        Join(id, balance, _hostRound, key);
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
        // Claims of an owner with no name to return by pass to the vault.
        if (!_keys.ContainsKey(id)) Loans.Transfer(id, MoneyAccounts.Vault);
        if (_keys.Remove(id, out string key))
        {
            Loans.LenderAway(id, key);
            float trust = News.Trust(id);
            if (trust != NewsMarket.Neutral) _awayTrust[key] = trust;
            News.Forget(id);
        }
        return Accounts.Leave(id);
    }

    // As if the open lots and deals of the owner were cancelled.
    public long Holdings(int id)
    {
        long sum = Accounts.BalanceOf(id) + Exchange.EscrowedMoney(id);
        for (int i = 0; i < _books.Length; i++) sum += _books[i].Refundable(id);
        return sum;
    }

    // Death, disconnect and extinction end every open deal of the owner.
    public void CloseDeals(int id)
    {
        for (int i = 0; i < _books.Length; i++) _books[i].Close(id);
    }

    public bool TryHostBalance(out long balance)
    {
        balance = _hosting ? Holdings(_host) : 0L;
        return _hosting;
    }

    // A dead owner without an heir leaves its money to the colony of its body, otherwise to the vault.
    public void Inherit(int deceased, ColonyState colony)
    {
        CloseDeals(deceased);
        bool toColony = colony != null && !colony.IsWild && colony.MemberCount > 0;
        int heir = toColony ? AccountOf(colony) : MoneyAccounts.Vault;
        MoveAll(deceased, heir, MoneyReason.Inheritance);
        Loans.Transfer(deceased, heir);
    }

    // A dead creature's money goes to its colony, otherwise to the vault, and its account ends.
    public void CreatureDied(int entityId, ColonyState colony)
    {
        if (!CodexAuthor.IsEntity(entityId)) return;
        Inherit(entityId, colony);
        Forget(entityId);
    }

    // A creature that is gone leaves no account, record or trust behind.
    private void Forget(int entityId)
    {
        Lessons.Forget(entityId);
        News.Forget(entityId);
        if (Accounts.BalanceOf(entityId) == 0) Accounts.Leave(entityId);
    }

    // A creature that becomes a player's body leaves its money to that player.
    public void CreatureBecomes(int entityId, int player)
    {
        if (!CodexAuthor.IsEntity(entityId)) return;
        CloseDeals(entityId);
        MoveAll(entityId, player, MoneyReason.Inheritance);
        Loans.Transfer(entityId, player);
        Forget(entityId);
    }

    // Wallets whose owner does not live go to the vault; alive == null when no creature of the save does.
    public void SettleCreatures(System.Func<int, bool> alive)
    {
        int count = 0;
        for (int row = 0; row < Accounts.Count; row++)
        {
            int id = Accounts.IdAt(row);
            if (!CodexAuthor.IsEntity(id) || (alive != null && alive(id))) continue;
            if (count == _creatures.Length) System.Array.Resize(ref _creatures, count * 2);
            _creatures[count++] = id;
        }
        for (int i = 0; i < count; i++) CreatureDied(_creatures[i], null);
        // A lender with an empty wallet is not saved among the wallets.
        Loans.SettleLenders(alive);
    }

    public long CreatureMoney
    {
        get
        {
            long sum = 0;
            for (int row = 0; row < Accounts.Count; row++)
                if (CodexAuthor.IsEntity(Accounts.IdAt(row))) sum += Accounts.BalanceAt(row);
            return sum;
        }
    }

    // The reference price of one unit of cargo: a unit of food energy at the cheapest plant food, or one block.
    public double CargoPrice(CargoKind kind)
    {
        if (kind == CargoKind.Stone)
        {
            int block = _rules.EconomyGoodIndex(_rules.StoneBlockId);
            return block < 0 ? 0d : Reference(block);
        }

        float energy = TheRavine.EntityControl.PlayerEating.Nutrition(FoodKind.Plant, in SimulationRules.Frame);
        long best = 0;
        for (int i = 0; i < _rules.EconomyGoodCount; i++)
            if (IsPlantFood != null && IsPlantFood(_rules.GoodAt(i).objectId) && (best == 0 || Reference(i) < best)) best = Reference(i);
        return best > 0 && energy > 0f ? best / (double)energy : _rules.BountyColonyRate;
    }

    // What a caravan of this cargo costs, the same for a colony and a player; 0 when the cargo has no price.
    public long CargoQuote(CargoKind kind, float amount)
    {
        double unit = CargoPrice(kind);
        return unit > 0d && amount > 0f ? (long)math.max(math.ceil(unit * amount), 1d) : 0L;
    }

    // The price of one unit of a good; 0 for what is not traded.
    public long ReferenceOf(int good)
    {
        int index = _rules.EconomyGoodIndex(good);
        return index >= 0 ? Reference(index) : 0L;
    }

    private long Reference(int index)
    {
        long quoted = Maker.Reference(index);
        return quoted > 0 ? quoted : _rules.GoodAt(index).basePrice;
    }

    public void ColonyExtinct(ColonyState colony)
    {
        CloseDeals(AccountOf(colony));
        News.Forget(AccountOf(colony));
        Exchange.CancelAll(AccountOf(colony));
        Exchange.RedirectFees(AccountOf(colony));
        // It repays what it can before the rest goes to the vault, and its own claims go there too.
        Loans.Collapse(colony);
        Loans.Transfer(AccountOf(colony), MoneyAccounts.Vault);
        MoveAll(AccountOf(colony), MoneyAccounts.Vault, MoneyReason.Extinction);
    }

    // The members of a colony that gives up take its money along; it pays its debts as a dying one does, and its claims go with the money.
    public void ColonyMerged(ColonyState from, ColonyState to)
    {
        int account = AccountOf(from), heir = AccountOf(to);
        CloseDeals(account);
        Exchange.CancelAll(account);
        Exchange.RedirectFees(account);
        Loans.Collapse(from);
        Loans.Transfer(account, heir);
        MoveAll(account, heir, MoneyReason.Merge);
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
        Loans.Found(colony.ColonyId);
        Accounts.TryTransfer(MoneyAccounts.Vault, AccountOf(colony),
            math.min(_rules.ColonyStartMoney, Accounts.BalanceOf(MoneyAccounts.Vault)), MoneyReason.Reseed);
    }

    public void ColonyBudded(ColonyState parent, ColonyState child, float share)
    {
        Loans.PassHistory(parent.ColonyId, child.ColonyId);
        Accounts.TryTransfer(AccountOf(parent), AccountOf(child),
            MoneyAccounts.Share(Accounts.BalanceOf(AccountOf(parent)), share), MoneyReason.Budding);
    }

    public EconomySave Capture()
    {
        int civil = 0;
        for (int c = 0; c < _colonies.Count; c++)
            if (!_colonies[c].IsWild) civil++;

        var vaultStock = new GoodsBag();
        Maker.Stock.CopyTo(vaultStock);
        Exchange.EscrowedGoods(MoneyAccounts.Vault, vaultStock);
        Peddlers.CopyLoads(vaultStock);
        var hostReturns = new GoodsBag();
        HostReturns.CopyTo(hostReturns);
        if (_hosting) Exchange.EscrowedGoods(_host, hostReturns);
        var held = new GoodsBag();

        Observe(0, true);
        var save = new EconomySave
        {
            version = SaveVersion,
            activity = Activity.Capture(), prices = History.Capture(_lastTime),
            // What the shadows hold is the vault's.
            vault = Holdings(MoneyAccounts.Vault) + Shadows.Money,
            colonyIds = new int[civil],
            treasuries = new long[civil],
            stone = new float[civil],
            tradeReserve = new float[civil],
            tradeTolerance = new float[civil],
            tradeLend = new float[civil],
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
            save.tradeLend[i] = colony.TradeGenes.LendReadiness;
            i++;
        }
        vaultStock.Capture(out save.vaultGoods, out save.vaultCounts);
        hostReturns.Capture(out save.hostGoods, out save.hostCounts);
        Census.Capture(out save.censusGoods, out save.censusAverages);
        Shadows.Capture(out save.shadowGoods, out save.shadowCounts);
        CaptureWallets(save);
        CaptureKnowledge(save);
        Caravans.Capture(out save.caravans);
        Loans.Capture(id => _keys.TryGetValue(id, out string key) ? key : null, out save.loans, out save.credit);
        return save;
    }

    private void CaptureKnowledge(EconomySave save)
    {
        Lessons.CaptureRecords(out save.lessonTeachers, out save.lessonCounts);
        var trust = new List<EconomyTrust>();
        News.CaptureTrust(_sellers);
        foreach (int seller in _sellers)
        {
            bool player = CodexAuthor.IsPlayer(seller);
            if (player && !_keys.ContainsKey(seller)) continue;
            trust.Add(new EconomyTrust { account = player ? 0 : seller, key = player ? _keys[seller] : null, value = News.Trust(seller) });
        }
        foreach (var away in _awayTrust) trust.Add(new EconomyTrust { key = away.Key, value = away.Value });
        save.trust = trust.ToArray();
    }

    private void LoadKnowledge(EconomySave save)
    {
        if (!Lessons.RestoreRecords(save.lessonTeachers, save.lessonCounts)) PartsRejected = true;
        if (save.trust == null) return;
        foreach (EconomyTrust entry in save.trust)
        {
            if (entry == null || !(entry.value >= 0f && entry.value <= 1f) || (entry.key == null && entry.account <= 0))
            {
                PartsRejected = true;
                continue;
            }
            if (entry.key != null) _awayTrust[entry.key] = entry.value;
            else News.SetTrust(entry.account, entry.value);
        }
    }

    private void CaptureWallets(EconomySave save)
    {
        var ids = new List<int>();
        var money = new List<long>();
        for (int row = 0; row < Accounts.Count; row++)
        {
            int id = Accounts.IdAt(row);
            if (!CodexAuthor.IsEntity(id)) continue;
            long held = Holdings(id);
            if (held <= 0) continue;
            ids.Add(id);
            money.Add(held);
        }
        save.creatureIds = ids.ToArray();
        save.creatureMoney = money.ToArray();
    }

    // An invalid part loads empty: what it held is lost rather than made.
    private void LoadWallets(EconomySave save)
    {
        if (save.creatureIds == null && save.creatureMoney == null) return;
        if (!ValidWallets(save))
        {
            PartsRejected = true;
            return;
        }
        for (int i = 0; i < save.creatureIds.Length; i++) Accounts.Open(save.creatureIds[i], save.creatureMoney[i]);
    }

    public static bool ValidWallets(EconomySave save)
    {
        if (save.creatureIds == null || save.creatureMoney == null || save.creatureIds.Length != save.creatureMoney.Length) return false;
        var seen = new HashSet<int>();
        for (int i = 0; i < save.creatureIds.Length; i++)
            if (!CodexAuthor.IsEntity(save.creatureIds[i]) || !seen.Add(save.creatureIds[i]) || save.creatureMoney[i] < 0) return false;
        return true;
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
        if (save.tradeLend != null)
        {
            if (save.tradeLend.Length != count) return false;
            foreach (float readiness in save.tradeLend)
                if (!(readiness >= 0f && readiness <= 1f)) return false;
        }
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
