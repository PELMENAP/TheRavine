using System;
using Unity.Mathematics;

using TheRavine.EntityControl;

// Once per trade window every civil colony drops its old lots and states its needs on the exchange: it sells blocks dressed from
// surplus stone, buys plant food when its storage is low and buys the blocks its sites lack. Server only.
public sealed class ColonyTrader
{
    // The goods side of one colony: stone for the blocks it sells, storage energy and stone for what it buys.
    private sealed class Party : ITradeParty
    {
        public ColonyState Colony;
        public int Account;
        public double NextAt;
        // The colony trades from its nest and pays what that place asks.
        public TradeFee Fee;
        private readonly ColonyTrader _trader;

        public Party(ColonyTrader trader) => _trader = trader;

        // A block is dressed as it is put up for sale, at the cost StoneWorks pays.
        public bool TryEscrow(int good, int quantity)
        {
            var nest = Colony.Nest;
            float cost = quantity * _trader._rules.StoneBlockEnergy;
            if (good != _trader._rules.StoneBlockId || nest.Stone < quantity || nest.Storage < cost) return false;
            nest.Stone -= quantity;
            nest.Storage -= cost;
            _trader._ledger.Flows.Build += cost;
            return true;
        }

        public void Receive(int good, int quantity)
        {
            if (good == _trader._rules.StoneBlockId) Colony.Nest.Stone += quantity;
            else if (_trader._isPlantFood(good))
            {
                float energy = quantity * PlayerEating.Nutrition(FoodKind.Plant, in SimulationRules.Frame);
                Colony.Nest.Storage += energy;
                _trader._ledger.Flows.TradeIntake += energy;
            }
        }

        // An unsold block goes back to stone, so the energy of dressing it comes back.
        public void LotEnded(in BookLot lot, LotEnd end)
        {
            if (lot.Side != OrderSide.Sell || lot.Good != _trader._rules.StoneBlockId || lot.Quantity <= 0) return;
            float cost = lot.Quantity * _trader._rules.StoneBlockEnergy;
            Colony.Nest.Storage += cost;
            _trader._ledger.Flows.Build -= cost;
        }
    }

    private readonly WorldEconomy _economy;
    private readonly EnergyLedger _ledger;
    private readonly SimulationRules _rules;
    private readonly Func<int, bool> _isPlantFood;
    private Party[] _parties = new Party[8];

    public ColonyTrader(WorldEconomy economy, EnergyLedger ledger, SimulationRules rules, Func<int, bool> isPlantFood)
    {
        _economy = economy;
        _ledger = ledger;
        _rules = rules;
        _isPlantFood = isPlantFood;
    }

    public void Tick(ColonyRegistry colonies, double now)
    {
        for (int c = 0; c < colonies.Count; c++)
        {
            var colony = colonies[c];
            if (colony.IsWild || colony.MemberCount <= 0) continue;

            var party = PartyOf(colony);
            if (now < party.NextAt) continue;
            party.NextAt = now + _rules.TradeWindow;
            party.Fee = colony.Nest != null
                ? SiteServices.FeeAt(colonies, colony.Nest.Position, _rules)
                : new TradeFee(MoneyAccounts.Vault, _rules.NestFee);
            Step(party, now);
        }
    }

    private Party PartyOf(ColonyState colony)
    {
        if (colony.Index >= _parties.Length) Array.Resize(ref _parties, math.max(colony.Index + 1, _parties.Length * 2));
        var party = _parties[colony.Index];
        if (party != null && ReferenceEquals(party.Colony, colony)) return party;

        party = _parties[colony.Index] = new Party(this) { Colony = colony, Account = WorldEconomy.AccountOf(colony) };
        _economy.Exchange.Attach(party.Account, party);
        return party;
    }

    private void Step(Party party, double now)
    {
        _economy.Exchange.CancelAll(party.Account);

        var colony = party.Colony;
        int missing = MissingCells(colony.Sites, out int planned);
        int stone = (int)math.floor(math.max(colony.Nest.Stone, 0f));
        if (stone > missing) SellBlocks(party, stone - missing, now);
        BuyFood(party, now);
        if (missing > stone) BuyBlocks(party, missing - stone, planned, now);
    }

    private void SellBlocks(Party party, int surplus, double now)
    {
        int block = _rules.StoneBlockId;
        int index = _rules.EconomyGoodIndex(block);
        if (index < 0) return;

        int quantity = math.min(surplus, math.min(_rules.TradeMaxQuantity, _rules.MaxOrderQuantity));
        float cost = _rules.StoneBlockEnergy;
        if (cost > 0f) quantity = (int)math.min(quantity, math.floor(party.Colony.Nest.Storage / cost));
        if (quantity <= 0) return;

        // The larger the surplus, the lower the price it accepts.
        float urgency = math.saturate((float)surplus / math.max(_rules.TradeMaxQuantity, 1));
        long price = Bounded(Reference(index) / (1d + party.Colony.TradeGenes.PriceTolerance * urgency));
        _economy.Exchange.Place(party.Account, block, OrderSide.Sell, quantity, price, now, out _, out _, party.Fee);
    }

    private void BuyFood(Party party, double now)
    {
        ref readonly var frame = ref SimulationRules.Frame;
        var nest = party.Colony.Nest;
        float norm = math.max(frame.NestStorageNorm, 1e-3f);
        float need = ColonyTaskBoard.Need(TaskKind.BringFood, 0f, nest.Storage / norm, in frame);
        float energy = PlayerEating.Nutrition(FoodKind.Plant, in frame);
        if (!(need > 0f) || !(energy > 0f)) return;

        int index = CheapestFood(party.Account);
        if (index < 0) return;
        int quantity = (int)math.ceil((frame.TaskStorageLow * norm - nest.Storage) / energy);
        Buy(party, index, quantity, need, now);
    }

    private void BuyBlocks(Party party, int demand, int planned, double now)
    {
        int index = _rules.EconomyGoodIndex(_rules.StoneBlockId);
        if (index < 0) return;
        Buy(party, index, demand, math.saturate((float)demand / math.max(planned, 1)), now);
    }

    // The limit grows with the need; the reserve share of everything the colony owns stays unspent.
    private void Buy(Party party, int index, int quantity, float need, double now)
    {
        var genes = party.Colony.TradeGenes;
        long price = Bounded(Reference(index) * (1d + genes.PriceTolerance * need));
        long budget = _economy.Accounts.BalanceOf(party.Account)
                    - MoneyAccounts.Share(_economy.Holdings(party.Account), genes.MoneyReserve);
        quantity = math.min(quantity, math.min(_rules.TradeMaxQuantity, _rules.MaxOrderQuantity));
        float rate = party.Fee.Recipient == party.Account ? 0f : party.Fee.Rate;
        quantity = (int)math.min(quantity, math.max(budget, 0L) / price);
        while (quantity > 0 && ExchangeService.Reserve(price, quantity, rate) > budget) quantity--;
        if (quantity <= 0) return;
        _economy.Exchange.Place(party.Account, _rules.GoodAt(index).objectId, OrderSide.Buy, quantity, price, now, out _, out _, party.Fee);
    }

    // The plant food with the lowest offer of another owner; with no offers, the lowest reference price.
    private int CheapestFood(int account)
    {
        var book = _economy.Exchange.Book;
        int offered = -1, known = -1;
        long ask = long.MaxValue, reference = long.MaxValue;
        for (int i = 0; i < _rules.EconomyGoodCount; i++)
        {
            int good = _rules.GoodAt(i).objectId;
            if (!_isPlantFood(good)) continue;

            var offers = book.Side(good, OrderSide.Sell);
            for (int k = 0; k < offers.Count; k++)
            {
                ref BookLot lot = ref book.At(offers[k]);
                if (lot.Owner == account) continue;
                if (lot.Price < ask) { ask = lot.Price; offered = i; }
                break;
            }

            long price = Reference(i);
            if (price < reference) { reference = price; known = i; }
        }
        return offered >= 0 ? offered : known;
    }

    // What the market maker quotes around; the base price before its first quote.
    private long Reference(int index)
    {
        long quoted = _economy.Maker.Reference(index);
        return quoted > 0 ? quoted : _rules.GoodAt(index).basePrice;
    }

    private long Bounded(double price) => (long)math.clamp(math.round(price), 1d, (double)_rules.MaxOrderPrice);

    private static int MissingCells(BuildSiteBoard sites, out int planned)
    {
        int missing = 0;
        planned = 0;
        if (sites == null) return 0;
        for (int i = 0; i < sites.Slots.Length; i++)
        {
            var site = sites.Slots[i];
            if (!site.Active) continue;
            missing += site.Missing;
            planned += site.Plan.CellCount;
        }
        return missing;
    }
}
