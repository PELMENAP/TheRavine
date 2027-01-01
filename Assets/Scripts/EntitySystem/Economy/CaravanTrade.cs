using System;
using Unity.Mathematics;

using TheRavine.Base;
using TheRavine.EntityControl;

// Goods are what a peddler carries; colonies order only the kinds before Count.
public enum CargoKind : byte { Food, Stone, Count, Goods }

// Phases of a caravan using the overhead trolleybus transit network.
public enum TransitPhase : byte { Walk, ToStop, Waiting, Riding, FromStop }

// What a caravan reads of the world and the few things it asks of the living.
public interface ICaravanWorld
{
    // The share of its base speed on the way there: 0 into water or a ravine wall, 1 over terrain that is not loaded.
    float Speed(float2 from, float2 to);
    // Accounts of the bodies around a place; returns how many were written.
    int Bodies(float2 position, float radius, int[] accounts);
    // Tells idle, fed creatures around to walk to the place; returns how many heard.
    int Recruit(float2 position, float radius, int count, int[] excluded, int excludedCount);
    // Keeps a creature that guards walking with its caravan.
    void Follow(int account, float2 position);
}

public struct GuardSlot
{
    public int Account;
    // The share of the way there it was present for.
    public float Covered;
    public long Paid;
    public float Away;
}

public sealed class Caravan : Traveller
{
    public const int MaxGuards = 8;
    public const int MaxBackers = 8;
    public const int MaxRaiders = 16;

    public int Id;
    public int Buyer;
    public int Seller;
    public int Payer;
    public CargoKind Kind;
    public float Sent;
    public float Cargo;
    // The price in escrow until the cargo is settled.
    public long Price;
    public bool Returning;
    public bool BuyerGone;
    public bool SellerGone;
    public float Length;
    public float Progress;
    // The guard fund in escrow, and who gave how much of all it ever held.
    public long Fund;
    public long Raised;
    public readonly int[] Backers = new int[MaxBackers];
    public readonly long[] Shares = new long[MaxBackers];
    public int BackerCount;
    public readonly GuardSlot[] Guards = new GuardSlot[MaxGuards];
    public readonly int[] Raiders = new int[MaxRaiders];
    public int RaiderCount;
    public TransitPhase TransitPhase;
    public int TransitCarriageId;
    public int OriginStopIndex = -1;
    public int TargetStopIndex = -1;

    public int GuardCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < Guards.Length; i++)
                if (Guards[i].Account != 0 && Guards[i].Away <= 0f) n++;
            return n;
        }
    }

    public bool Raided(int account)
    {
        for (int i = 0; i < math.min(RaiderCount, MaxRaiders); i++)
            if (Raiders[i] == account) return true;
        return false;
    }

    // What of the fund goes back to one backer.
    public long ShareOfFund(int i) => Raised > 0 ? (long)((decimal)Fund * Shares[i] / Raised) : 0L;

    public void Clear()
    {
        Id = Buyer = Seller = Payer = BackerCount = RaiderCount = TransitCarriageId = 0;
        TransitPhase = TransitPhase.Walk;
        OriginStopIndex = TargetStopIndex = -1;
        ClearWay();
        Sent = Cargo = Length = Progress = 0f;
        Price = Fund = Raised = 0;
        Returning = BuyerGone = SellerGone = false;
        Array.Clear(Backers, 0, Backers.Length);
        Array.Clear(Shares, 0, Shares.Length);
        Array.Clear(Guards, 0, Guards.Length);
        Array.Clear(Raiders, 0, Raiders.Length);
    }
}

// Cargo bought from one colony and carried to another. It leaves the seller's nest at once; the seller is paid for the share that
// arrives. Food on the way can be bitten by anybody outside the two colonies, guards near it blunt the bite and are paid from a fund.
// Caravans are saved; one paid by a player is saved turned back with the price returned.
public sealed class CaravanTrade : IDealBook
{
    private readonly MoneyAccounts _accounts;
    private readonly SimulationRules _rules;
    private readonly Caravan[] _items;
    private readonly int[] _near = new int[32];
    private readonly Wayfinder _way;
    private int _count;
    private int _nextId;

    public CaravanTrade(MoneyAccounts accounts, SimulationRules rules)
    {
        _accounts = accounts;
        _rules = rules;
        _way = new Wayfinder(rules);
        _items = new Caravan[rules.CaravanCapacity];
        for (int i = 0; i < _items.Length; i++) _items[i] = new Caravan();
    }

    public ICaravanWorld World { get; set; }
    // The energy flows that take what leaves the stock for good.
    public EnergyLedger Energy { get; set; }
    // Optional overhead trolleybus transit service linking colony stops.
    public TransitService Transit { get; set; }
    public int Count => _count;
    public Caravan At(int i) => _items[i];
    public long Sent { get; private set; }
    public long Arrived { get; private set; }
    public long Returned { get; private set; }
    public long Lost { get; private set; }
    public double Stolen { get; private set; }

    // Food in transit is part of the energy stock.
    public float FoodInTransit
    {
        get
        {
            float sum = 0f;
            for (int i = 0; i < _count; i++)
                if (_items[i].Kind == CargoKind.Food) sum += _items[i].Cargo;
            return sum;
        }
    }

    // How much of its cargo a colony can spare: food above the share it keeps, stone its own sites do not lack.
    public float Surplus(ColonyState colony, CargoKind kind)
    {
        if (colony == null || colony.IsWild || colony.MemberCount <= 0 || colony.Nest == null) return 0f;
        if (kind == CargoKind.Food)
            return math.max(colony.Nest.Storage - _rules.CaravanFoodKeep * math.max(SimulationRules.Frame.NestStorageNorm, 1e-3f), 0f);
        return math.max(math.floor(colony.Nest.Stone) - MissingCells(colony.Sites), 0f);
    }

    public bool CanReach(float2 from, float2 to) => _way.CanReach(World, from, to);
    public float Walk(Traveller traveller, float2 target, float dt) => _way.Step(World, traveller, target, dt);

    public float MaxCargo(CargoKind kind) => kind == CargoKind.Food ? _rules.CaravanMaxFood : _rules.CaravanMaxStone;

    public bool InFlight(int buyer, CargoKind kind)
    {
        for (int i = 0; i < _count; i++)
            if (_items[i].Buyer == buyer && _items[i].Kind == kind) return true;
        return false;
    }

    public DealResult Order(int payer, ColonyState buyer, ColonyState seller, CargoKind kind, float amount, long price, out int id)
    {
        id = 0;
        if (!_rules.CaravansEnabled) return DealResult.Closed;
        if (buyer == null || seller == null || buyer.IsWild || seller.IsWild || ReferenceEquals(buyer, seller) ||
            buyer.MemberCount <= 0 || seller.MemberCount <= 0 || buyer.Nest == null || seller.Nest == null) return DealResult.NoColony;
        if (kind >= CargoKind.Count || !(amount > 0f) || !math.isfinite(amount) || price < 1) return DealResult.BadRequest;
        if (kind == CargoKind.Stone) amount = math.floor(amount);
        if (!(amount >= 1f) || amount > MaxCargo(kind)) return DealResult.BadRequest;
        if (amount > Surplus(seller, kind)) return DealResult.NoGoods;
        if (_count == _items.Length || InFlight(buyer.ColonyId, kind)) return DealResult.Full;
        if (_accounts.TryTransfer(payer, MoneyAccounts.Escrow, price, MoneyReason.Escrow) != MoneyResult.Ok) return DealResult.NoMoney;

        if (kind == CargoKind.Food) seller.Nest.Storage -= amount;
        else seller.Nest.Stone -= amount;

        var caravan = _items[_count++];
        caravan.Clear();
        id = caravan.Id = ++_nextId;
        caravan.Buyer = buyer.ColonyId;
        caravan.Seller = seller.ColonyId;
        caravan.Payer = payer;
        caravan.Kind = kind;
        caravan.Sent = caravan.Cargo = amount;
        caravan.Price = price;
        caravan.Position = seller.Nest.Position;
        caravan.Length = caravan.Best = math.distance(seller.Nest.Position, buyer.Nest.Position);
        if (_rules.TransitEnabled && Transit != null &&
            Transit.TryGetStopForColony(seller.ColonyId, out int fromStop, out _) &&
            Transit.TryGetStopForColony(buyer.ColonyId, out int toStop, out _))
        {
            caravan.TransitPhase = TransitPhase.ToStop;
            caravan.OriginStopIndex = fromStop;
            caravan.TargetStopIndex = toStop;
        }
        Sent++;

        // The seller pays for the guard when it can.
        long guard = MoneyAccounts.Share(price, _rules.CaravanGuardShare);
        if (guard > 0) Back(caravan, CodexAuthor.ForColony(seller.ColonyId), guard);
        return DealResult.Ok;
    }

    // Anyone may add to the guard fund.
    public DealResult Sponsor(int account, int id, long amount)
    {
        var caravan = Find(id);
        if (caravan == null) return DealResult.NotFound;
        if (amount < 1) return DealResult.BadRequest;
        return Back(caravan, account, amount);
    }

    // Food taken from the nearest caravan in reach by a body of neither of its colonies; a payer does not raid what it pays for.
    // id narrows the bite to one caravan.
    public float Bite(float2 at, int raiderColony, int raider, float portion, int id = 0)
    {
        if (_count == 0 || !(portion > 0f)) return 0f;
        Caravan target = null;
        float best = _rules.CaravanBiteRadius * _rules.CaravanBiteRadius;
        for (int i = 0; i < _count; i++)
        {
            var c = _items[i];
            if (c.TransitPhase == TransitPhase.Riding) continue;
            if (c.Kind != CargoKind.Food || !(c.Cargo > 0f) || c.Buyer == raiderColony || c.Seller == raiderColony) continue;
            if ((id != 0 && c.Id != id) || (raider != 0 && c.Payer == raider)) continue;
            float d2 = math.distancesq(c.Position, at);
            if (d2 > best) continue;
            best = d2;
            target = c;
        }
        if (target == null) return 0f;

        int guards = target.GuardCount;
        for (int i = 0; i < target.Guards.Length; i++)
            if (target.Guards[i].Account == raider && raider != 0)
            {
                if (target.Guards[i].Away <= 0f) guards--;
                target.Guards[i] = default;
            }
        float shield = math.min(guards * _rules.CaravanGuardShield, _rules.CaravanGuardShieldMax);
        float take = math.min(target.Cargo, portion * (1f - shield));
        if (!(take > 0f)) return 0f;

        target.Cargo -= take;
        if (raider != 0 && !target.Raided(raider)) target.Raiders[target.RaiderCount++ % Caravan.MaxRaiders] = raider;
        Stolen += take;
        return take;
    }

    public void Step(float dt, ColonyRegistry colonies)
    {
        for (int i = _count - 1; i >= 0; i--)
        {
            var c = _items[i];
            ColonyState buyer = Living(colonies, c.Buyer, c.BuyerGone);
            ColonyState seller = Living(colonies, c.Seller, c.SellerGone);
            if (buyer == null && seller == null)
            {
                Lose(i);
                continue;
            }
            if (buyer == null && !c.Returning) TurnBack(c, seller.Nest.Position);
            // With the seller gone the cargo has nowhere to return: it goes on to the buyer.
            else if (seller == null && c.Returning && buyer != null) GoOn(c, buyer.Nest.Position);

            float2 target = (c.Returning ? seller : buyer).Nest.Position;
            if (c.TransitPhase != TransitPhase.Walk && _rules.TransitEnabled && Transit != null && Transit.HasLoop)
            {
                StepTransit(i, c, buyer, seller, target, dt);
                continue;
            }
            float gained = Move(c, target, dt);
            if (World != null) Guard(c, dt, gained);

            if (math.distance(c.Position, target) <= _rules.CaravanArriveRadius)
                Settle(i, c.Returning ? null : buyer, c.Returning ? seller : null);
            else if (c.Stuck >= _rules.CaravanStuckSeconds)
            {
                if (!c.Returning && seller != null) TurnBack(c, seller.Nest.Position);
                else Lose(i);
            }
        }
    }

    public long Refundable(int account)
    {
        if (!CodexAuthor.IsPlayer(account)) return 0;
        long sum = 0;
        for (int i = 0; i < _count; i++)
        {
            var c = _items[i];
            if (c.Payer == account) sum += c.Price;
            for (int b = 0; b < c.BackerCount; b++)
                if (c.Backers[b] == account) sum += c.ShareOfFund(b);
        }
        return sum;
    }

    // A payer that ends gets the price back and the caravan turns home; a colony that ends is neither buyer nor seller any more.
    public void Close(int account)
    {
        for (int i = 0; i < _count; i++)
        {
            var c = _items[i];
            if (CodexAuthor.IsColony(account))
            {
                c.BuyerGone |= CodexAuthor.ForColony(c.Buyer) == account;
                c.SellerGone |= CodexAuthor.ForColony(c.Seller) == account;
            }
            if (c.Payer == account && c.Price > 0)
            {
                Refund(c.Payer, c.Price);
                c.Price = 0;
                c.Returning = true;
                c.Forget();
                c.Best = float.MaxValue;
                c.Stuck = 0f;
            }
            for (int b = c.BackerCount - 1; b >= 0; b--)
            {
                if (c.Backers[b] != account) continue;
                long back = c.ShareOfFund(b);
                Refund(account, back);
                c.Fund -= back;
                c.Raised -= c.Shares[b];
                c.Backers[b] = c.Backers[--c.BackerCount];
                c.Shares[b] = c.Shares[c.BackerCount];
            }
        }
    }

    public void Capture(out EconomyCaravan[] saved)
    {
        saved = new EconomyCaravan[_count];
        for (int i = 0; i < _count; i++)
        {
            var c = _items[i];
            bool playerPays = CodexAuthor.IsPlayer(c.Payer);
            long fund = c.Fund, raised = c.Raised;
            int kept = 0;
            for (int b = 0; b < c.BackerCount; b++)
            {
                if (!CodexAuthor.IsPlayer(c.Backers[b])) { kept++; continue; }
                fund -= c.ShareOfFund(b);
                raised -= c.Shares[b];
            }
            var s = new EconomyCaravan
            {
                buyer = c.Buyer, seller = c.Seller, payer = playerPays ? 0 : c.Payer, kind = (byte)c.Kind, sent = c.Sent, cargo = c.Cargo,
                price = playerPays ? 0 : c.Price, x = c.Position.x, z = c.Position.y, returning = c.Returning || playerPays,
                buyerGone = c.BuyerGone, sellerGone = c.SellerGone, progress = c.Progress, fund = fund, raised = math.max(raised, 0L),
                backers = new int[kept], shares = new long[kept],
                transitPhase = (byte)c.TransitPhase, transitCarriageId = c.TransitCarriageId,
                originStop = c.OriginStopIndex, targetStop = c.TargetStopIndex,
            };
            for (int b = 0, k = 0; b < c.BackerCount; b++)
            {
                if (CodexAuthor.IsPlayer(c.Backers[b])) continue;
                s.backers[k] = c.Backers[b];
                s.shares[k++] = c.Shares[b];
            }
            saved[i] = s;
        }
    }

    // The escrow of a saved caravan is opened here; an entry that is not sound is dropped and makes nothing.
    public bool Restore(EconomyCaravan[] saved)
    {
        _count = 0;
        if (saved == null) return true;
        bool sound = true;
        foreach (EconomyCaravan s in saved)
        {
            if (_count == _items.Length || !Sound(s) || _accounts.Open(MoneyAccounts.Escrow, s.price + s.fund) != MoneyResult.Ok)
            {
                sound = false;
                continue;
            }
            var c = _items[_count++];
            c.Clear();
            c.Id = ++_nextId;
            c.Buyer = s.buyer;
            c.Seller = s.seller;
            c.Payer = s.payer;
            c.Kind = (CargoKind)s.kind;
            c.Sent = s.sent;
            c.Cargo = s.cargo;
            c.Price = s.price;
            c.Position = new float2(s.x, s.z);
            c.Returning = s.returning;
            c.BuyerGone = s.buyerGone;
            c.SellerGone = s.sellerGone;
            c.Progress = s.progress;
            c.Fund = s.fund;
            c.Raised = s.raised;
            c.Length = 0f;
            c.Best = float.MaxValue;
            c.BackerCount = s.backers.Length;
            Array.Copy(s.backers, c.Backers, s.backers.Length);
            Array.Copy(s.shares, c.Shares, s.shares.Length);
            if (s.transitPhase > (byte)TransitPhase.Walk && s.transitPhase <= (byte)TransitPhase.FromStop && s.originStop >= 0 && s.targetStop >= 0)
            {
                c.TransitPhase = (TransitPhase)s.transitPhase;
                c.TransitCarriageId = s.transitCarriageId > 0 ? s.transitCarriageId : 0;
                c.OriginStopIndex = s.originStop;
                c.TargetStopIndex = s.targetStop;
            }
        }
        return sound;
    }

    /// <summary>
    /// Re-attaches restored riding caravans to their restored TransitService carriages once both systems have loaded.
    /// Falls back cleanly to overland walking if the contract or carriage no longer matches.
    /// </summary>
    public void ReattachTransit()
    {
        bool usable = _rules.TransitEnabled && Transit != null && Transit.HasLoop;
        int stopCount = usable ? Transit.Network.StopCount : 0;
        for (int i = 0; i < _count; i++)
        {
            var c = _items[i];
            if (c.TransitPhase == TransitPhase.Walk) continue;
            if (!usable || c.OriginStopIndex < 0 || c.TargetStopIndex < 0 ||
                c.OriginStopIndex >= stopCount || c.TargetStopIndex >= stopCount)
            {
                c.TransitPhase = TransitPhase.Walk;
                c.TransitCarriageId = 0;
                c.OriginStopIndex = c.TargetStopIndex = -1;
                continue;
            }
            if (c.TransitPhase == TransitPhase.Riding)
            {
                int destStop = c.Returning ? c.OriginStopIndex : c.TargetStopIndex;
                if (c.TransitCarriageId <= 0 || !Transit.ReattachCargo(c.Id, c.TransitCarriageId, destStop))
                {
                    c.TransitCarriageId = 0;
                    c.TransitPhase = TransitPhase.Walk;
                }
            }
        }
    }

    private static bool Sound(EconomyCaravan s)
    {
        if (s == null || s.buyer < 0 || s.seller < 0 || s.buyer == s.seller || s.kind >= (byte)CargoKind.Count) return false;
        if (!(s.sent > 0f) || !math.isfinite(s.sent) || !(s.cargo >= 0f) || s.cargo > s.sent || !math.isfinite(s.x) || !math.isfinite(s.z) ||
            !(s.progress >= 0f && s.progress <= 1f)) return false;
        if (s.price < 0 || s.fund < 0 || s.raised < s.fund || s.price > long.MaxValue - s.fund) return false;
        if (s.backers == null || s.shares == null || s.backers.Length != s.shares.Length || s.backers.Length > Caravan.MaxBackers) return false;
        long total = 0;
        foreach (long share in s.shares)
        {
            if (share < 0 || share > s.raised - total) return false;
            total += share;
        }
        return true;
    }

    private Caravan Find(int id)
    {
        for (int i = 0; i < _count; i++)
            if (_items[i].Id == id) return _items[i];
        return null;
    }

    private DealResult Back(Caravan c, int account, long amount)
    {
        int at = Array.IndexOf(c.Backers, account, 0, c.BackerCount);
        if (at < 0 && c.BackerCount == Caravan.MaxBackers) return DealResult.Full;
        if (_accounts.TryTransfer(account, MoneyAccounts.Escrow, amount, MoneyReason.Escrow) != MoneyResult.Ok) return DealResult.NoMoney;
        if (at < 0)
        {
            at = c.BackerCount++;
            c.Backers[at] = account;
            c.Shares[at] = 0;
        }
        c.Shares[at] += amount;
        c.Fund += amount;
        c.Raised += amount;
        return DealResult.Ok;
    }

    private static ColonyState Living(ColonyRegistry colonies, int id, bool gone)
        => !gone && colonies.TryGetById(id, out var colony) && !colony.IsWild && colony.MemberCount > 0 && colony.Nest != null ? colony : null;

    private static void TurnBack(Caravan c, float2 home)
    {
        c.Returning = true;
        c.Head(home);
    }

    private static void GoOn(Caravan c, float2 target)
    {
        c.Returning = false;
        c.Head(target);
    }

    private void StepTransit(int i, Caravan c, ColonyState buyer, ColonyState seller, float2 targetNest, float dt)
    {
        int originStop = c.Returning ? c.TargetStopIndex : c.OriginStopIndex;
        int destStop = c.Returning ? c.OriginStopIndex : c.TargetStopIndex;
        if (originStop < 0 || destStop < 0 || originStop >= Transit.Network.StopCount || destStop >= Transit.Network.StopCount)
        {
            c.TransitPhase = TransitPhase.Walk;
            return;
        }

        float2 originStopXZ = Transit.Network.GetStop(originStop).XZ;
        float2 destStopXZ = Transit.Network.GetStop(destStop).XZ;
        float stopArrive = math.max(_rules.TransitStopRadius, _rules.CaravanArriveRadius);

        switch (c.TransitPhase)
        {
            case TransitPhase.ToStop:
            {
                // If the buyer died before we even boarded at the origin stop, walk straight home to the seller nest.
                if (c.Returning)
                {
                    c.TransitPhase = TransitPhase.FromStop;
                    c.Head(targetNest);
                    break;
                }
                float gained = Move(c, originStopXZ, dt);
                if (World != null) Guard(c, dt, gained);
                if (math.distance(c.Position, originStopXZ) <= stopArrive)
                {
                    c.Position = originStopXZ;
                    c.TransitPhase = TransitPhase.Waiting;
                    c.Stuck = 0f;
                }
                else if (c.Stuck >= _rules.CaravanStuckSeconds)
                {
                    if (!c.Returning && seller != null)
                    {
                        c.TransitPhase = TransitPhase.FromStop;
                        TurnBack(c, seller.Nest.Position);
                    }
                    else Lose(i);
                }
                break;
            }
            case TransitPhase.Waiting:
            {
                c.Stuck = 0f;
                if (math.distance(c.Position, destStopXZ) <= stopArrive)
                {
                    c.TransitPhase = TransitPhase.FromStop;
                    c.Head(targetNest);
                    break;
                }
                if (World != null) Guard(c, dt, 0f);
                TransitResult board = Transit.TryBoardCargo(c.Id, c.Payer, originStop, destStop, out int carriageId);
                if (board == TransitResult.Ok)
                {
                    c.TransitCarriageId = carriageId;
                    c.TransitPhase = TransitPhase.Riding;
                }
                else if (board == TransitResult.NoMoney || board == TransitResult.Closed || board == TransitResult.InvalidStop)
                {
                    // Unable to pay or use the line: walk overland instead of waiting indefinitely.
                    c.TransitPhase = TransitPhase.Walk;
                    c.Head(targetNest);
                }
                break;
            }
            case TransitPhase.Riding:
            {
                c.Stuck = 0f;
                if (!Transit.TryGetCarriagePosition(c.TransitCarriageId, out UnityEngine.Vector3 wirePos, out bool dwelling, out int dwellStop))
                {
                    // Carriage disappeared (e.g., contract swap): step off at current location and walk.
                    c.TransitCarriageId = 0;
                    c.TransitPhase = TransitPhase.FromStop;
                    c.Head(targetNest);
                    break;
                }
                c.Position = new float2(wirePos.x, wirePos.z);
                if (dwelling && dwellStop == destStop)
                {
                    Transit.TryAlightCargo(c.Id, c.TransitCarriageId, out _, true);
                    c.TransitCarriageId = 0;
                    c.Position = destStopXZ;
                    c.TransitPhase = TransitPhase.FromStop;
                    c.Head(targetNest);
                }
                break;
            }
            case TransitPhase.FromStop:
            {
                float gained = Move(c, targetNest, dt);
                if (World != null) Guard(c, dt, gained);
                if (math.distance(c.Position, targetNest) <= _rules.CaravanArriveRadius)
                    Settle(i, c.Returning ? null : buyer, c.Returning ? seller : null);
                else if (c.Stuck >= _rules.CaravanStuckSeconds)
                {
                    if (!c.Returning && seller != null) TurnBack(c, seller.Nest.Position);
                    else Lose(i);
                }
                break;
            }
        }
    }

    // Returns the share of the way there newly covered.
    private float Move(Caravan c, float2 target, float dt)
    {
        bool planned = c.Planned;
        float left = Walk(c, target, dt);
        // The way there may be longer than the straight line.
        if (!planned && !c.Returning && c.Length > 0f) c.Length = math.max(c.Length, left);

        if (c.Returning || !(c.Length > 0f)) return 0f;
        float progress = math.saturate(1f - math.min(left, c.Best) / c.Length);
        float gained = math.max(progress - c.Progress, 0f);
        c.Progress += gained;
        return gained;
    }

    // Guards hold a slot by staying near; half of a slot's pay follows the way they covered with the caravan.
    private void Guard(Caravan c, float dt, float gained)
    {
        int found = World.Bodies(c.Position, _rules.CaravanGuardRadius, _near);
        int slots = math.min(_rules.CaravanGuardSlots, Caravan.MaxGuards);
        for (int i = 0; i < slots; i++)
        {
            ref GuardSlot slot = ref c.Guards[i];
            if (slot.Account == 0) continue;
            if (Contains(found, slot.Account) && !c.Raided(slot.Account))
            {
                slot.Away = 0f;
                slot.Covered += gained;
                Pay(c, ref slot, (long)(c.Raised / (double)slots * 0.5 * slot.Covered) - slot.Paid);
                if (c.Fund > 0) World.Follow(slot.Account, c.Position);
            }
            else if ((slot.Away += dt) > _rules.CaravanGuardGrace) slot = default;
        }

        int free = 0;
        for (int i = 0; i < slots; i++)
        {
            if (c.Guards[i].Account != 0) continue;
            int account = FreeBody(c, found);
            if (account != 0) c.Guards[i] = new GuardSlot { Account = account };
            else free++;
        }
        if (free > 0 && c.Fund > 0)
            World.Recruit(c.Position, _rules.CaravanRecruitRadius, free, c.Raiders, math.min(c.RaiderCount, Caravan.MaxRaiders));
    }

    private bool Contains(int found, int account) => Array.IndexOf(_near, account, 0, found) >= 0;

    private int FreeBody(Caravan c, int found)
    {
        for (int i = 0; i < found; i++)
        {
            int account = _near[i];
            if (account == 0 || c.Raided(account)) continue;
            bool taken = false;
            for (int g = 0; g < c.Guards.Length; g++) taken |= c.Guards[g].Account == account;
            if (!taken) return account;
        }
        return 0;
    }

    private void Pay(Caravan c, ref GuardSlot slot, long due)
    {
        long pay = math.min(due, c.Fund);
        if (pay <= 0 || _accounts.TryTransfer(MoneyAccounts.Escrow, slot.Account, pay, MoneyReason.Guard) != MoneyResult.Ok) return;
        slot.Paid += pay;
        c.Fund -= pay;
    }

    // The cargo reached a nest: the buyer's, or back to the seller's.
    private void Settle(int i, ColonyState buyer, ColonyState seller)
    {
        var c = _items[i];
        var nest = (buyer ?? seller).Nest;
        if (c.Kind == CargoKind.Food) nest.Storage += c.Cargo;
        else nest.Stone += c.Cargo;

        float kept = math.saturate(c.Cargo / c.Sent);
        if (buyer != null)
        {
            // The seller is paid for what arrived; a seller that is gone leaves its due to the vault.
            long due = MoneyAccounts.Share(c.Price, kept);
            Pay(c.SellerGone ? MoneyAccounts.Vault : CodexAuthor.ForColony(c.Seller), due, MoneyReason.Caravan);
            Refund(c.Payer, c.Price - due);
            Arrived++;
        }
        else
        {
            Refund(c.Payer, c.Price);
            Returned++;
        }

        if (World != null)
        {
            int found = World.Bodies(c.Position, _rules.CaravanGuardRadius, _near);
            int slots = math.min(_rules.CaravanGuardSlots, Caravan.MaxGuards);
            for (int g = 0; g < slots; g++)
            {
                ref GuardSlot slot = ref c.Guards[g];
                if (slot.Account == 0 || c.Raided(slot.Account) || !Contains(found, slot.Account)) continue;
                Pay(c, ref slot, (long)(c.Raised / (double)slots * 0.5 * slot.Covered * kept));
            }
        }
        End(i);
    }

    // Food that is lost leaves the energy stock, once.
    private void Lose(int i)
    {
        var c = _items[i];
        if (c.Kind == CargoKind.Food && Energy != null) Energy.Flows.CaravanOut += c.Cargo;
        Refund(c.Payer, c.Price);
        Lost++;
        End(i);
    }

    // Returns what is left of the fund to its backers and frees the slot.
    private void End(int i)
    {
        var c = _items[i];
        if (c.TransitCarriageId != 0)
        {
            Transit?.TryAlightCargo(c.Id, c.TransitCarriageId, out _, false);
            c.TransitCarriageId = 0;
        }
        long left = c.Fund;
        for (int b = 0; b < c.BackerCount; b++)
        {
            long back = c.ShareOfFund(b);
            Refund(c.Backers[b], back);
            left -= back;
        }
        if (left > 0) Refund(c.BackerCount > 0 ? c.Backers[0] : MoneyAccounts.Vault, left);

        _items[i] = _items[--_count];
        _items[_count] = c;
        c.Clear();
    }

    private void Refund(int account, long amount) => Pay(account, amount, MoneyReason.Refund);

    private void Pay(int account, long amount, MoneyReason reason)
    {
        if (amount > 0) _accounts.TryTransfer(MoneyAccounts.Escrow, account, amount, reason);
    }

    private static int MissingCells(BuildSiteBoard sites)
    {
        int missing = 0;
        if (sites == null) return 0;
        for (int i = 0; i < sites.Slots.Length; i++)
            if (sites.Slots[i].Active) missing += sites.Slots[i].Missing;
        return missing;
    }
}

// A player's bite of a caravan: the food goes into the stomach by the law of eating, the portion is that of a nest raid.
public static class CaravanRaid
{
    public static DealResult Try(PlayerBody body, DigestionComponent digestion, CaravanTrade trade, float2 at, int account, int id,
        in SimulationRules.RulesFrame r, out float taken)
    {
        taken = 0f;
        if (body == null || !body.IsAvailable) return DealResult.Dead;
        if (digestion == null || trade == null) return DealResult.NotReady;
        float yield = body.EatYield(FoodKind.Plant, in r);
        if (!(yield > 0f) || !(r.NestRaidPortion > 0f)) return DealResult.NotReady;
        if (digestion.Fill >= body.Genes.SatedFill || !CreatureCore.FitsStomach(digestion, r.NestRaidPortion * yield, in r))
            return DealResult.Sated;

        taken = trade.Bite(at, -1, account, r.NestRaidPortion, id);
        if (!(taken > 0f)) return DealResult.TooFar;
        CreatureCore.Ingest(digestion, taken, yield, out _, out _);
        body.NoteEaten();
        // Player bodies are outside the tracked stocks: what one eats leaves them here.
        if (trade.Energy != null) trade.Energy.Flows.CaravanOut += taken;
        return DealResult.Ok;
    }
}
