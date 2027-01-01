using Unity.Mathematics;

// What a peddler reads of the world and takes from it.
public interface IPeddlerWorld
{
    // A loaded place at least this far from every nest where goods lie, and how many; false when this look found none.
    bool TryFindGoods(float away, out long place, out float2 centre, out int goods);
    // The nearest thing of the place that is a good, while more than keep of them lie there.
    bool TryNearestGood(long place, float2 at, int keep, out long cell, out float2 position);
    // Picks it up by the law of every pick-up; returns what it is as a good and how many units.
    float Take(float2 at, long cell, out int good);
}

public sealed class Peddler : Traveller
{
    public int Id;
    public long Place;
    public int Keep;
    public long Cell;
    public bool Seeking;
    public float2 Target;
    // The colony whose nest it carries the load to; -1 while it gathers.
    public int Host = -1;
    public float Loaded;
    public float Stone;
    public readonly GoodsBag Load = new();

    public void Clear()
    {
        ClearWay();
        Id = Keep = 0;
        Place = Cell = 0L;
        Seeking = false;
        Target = default;
        Host = -1;
        Loaded = Stone = 0f;
        Load.Clear();
    }
}

// Peddlers gather what lies far from the nests and carry it on foot to the exchange. They make no goods: every unit was picked up in the
// world. The load goes to the stock of the market maker, which pays the colony of the nest a share of its value.
public sealed class PeddlerTrade
{
    private readonly WorldEconomy _economy;
    private readonly SimulationRules _rules;
    private readonly Peddler[] _items;
    private readonly GoodsBag _stock = new();
    private double _next;
    private int _count;
    private int _nextId;

    public PeddlerTrade(WorldEconomy economy, SimulationRules rules)
    {
        _economy = economy;
        _rules = rules;
        _items = new Peddler[rules.PeddlerCapacity];
        for (int i = 0; i < _items.Length; i++) _items[i] = new Peddler();
    }

    public IPeddlerWorld World { get; set; }
    public int Count => _count;
    public Peddler At(int i) => _items[i];
    public long Arrived { get; private set; }
    public long Lost { get; private set; }
    public double Delivered { get; private set; }

    public void Step(float dt, double now, ColonyRegistry colonies)
    {
        if (World == null) return;
        if (_rules.PeddlersEnabled && now >= _next)
        {
            _next = now + _rules.PeddlerInterval;
            if (_count < _items.Length && Shelf() < _rules.PeddlerShelf) Set(colonies);
        }
        for (int i = _count - 1; i >= 0; i--)
        {
            var p = _items[i];
            if (p.Host < 0 ? Gather(p, dt, colonies) : Carry(p, dt, colonies)) continue;
            _items[i] = _items[--_count];
            _items[_count] = p;
            p.Clear();
        }
    }

    // Everything the maker holds, its open lots included: a full market sends nobody out.
    private int Shelf()
    {
        _stock.Clear();
        _economy.Maker.Stock.CopyTo(_stock);
        _economy.Exchange.EscrowedGoods(MoneyAccounts.Vault, _stock);
        int sum = 0;
        for (int i = 0; i < _stock.Count; i++) sum += _stock.CountAt(i);
        return sum;
    }

    private void Set(ColonyRegistry colonies)
    {
        if (!World.TryFindGoods(_rules.PeddlerAway, out long place, out float2 centre, out int goods)) return;
        if (Market(centre, colonies) < 0) return;
        var p = _items[_count++];
        p.Clear();
        p.Id = ++_nextId;
        p.Place = place;
        p.Position = centre;
        p.Keep = (int)math.ceil(goods * _rules.PeddlerLeaveShare);
    }

    // The nearest civil nest there is a way to.
    private int Market(float2 at, ColonyRegistry colonies)
    {
        float tried = -1f;
        while (true)
        {
            ColonyState best = null;
            float near = float.MaxValue;
            for (int c = 0; c < colonies.Count; c++)
            {
                var colony = colonies[c];
                if (colony.IsWild || colony.MemberCount <= 0 || colony.Nest == null) continue;
                float d = math.distance(at, colony.Nest.Position);
                if (d <= tried || d >= near) continue;
                near = d;
                best = colony;
            }
            if (best == null) return -1;
            if (_economy.Caravans.CanReach(at, best.Nest.Position)) return best.ColonyId;
            tried = near;
        }
    }

    private bool Gather(Peddler p, float dt, ColonyRegistry colonies)
    {
        if (!p.Seeking)
        {
            p.Seeking = p.Loaded < _rules.PeddlerLoad && World.TryNearestGood(p.Place, p.Position, p.Keep, out p.Cell, out p.Target);
            if (!p.Seeking) return Leave(p, colonies);
            p.Head(p.Target);
        }

        _economy.Caravans.Walk(p, p.Target, dt);
        if (math.distance(p.Position, p.Target) <= _rules.PeddlerReach)
        {
            p.Seeking = false;
            float units = World.Take(p.Position, p.Cell, out int good);
            // Somebody was first.
            if (!(units > 0f)) return Leave(p, colonies);
            p.Loaded += units;
            // A rock may be less than a whole block.
            if (good == _rules.StoneBlockId)
            {
                p.Stone += units;
                int blocks = (int)math.floor(p.Stone);
                p.Stone -= blocks;
                p.Load.Add(good, blocks);
            }
            else p.Load.Add(good, (int)units);
            return true;
        }
        return p.Stuck < _rules.CaravanStuckSeconds || Leave(p, colonies);
    }

    private bool Leave(Peddler p, ColonyRegistry colonies)
    {
        if (p.Load.Count == 0) return false;
        p.Host = Market(p.Position, colonies);
        if (p.Host < 0)
        {
            Lost++;
            return false;
        }
        p.Forget();
        p.Stuck = 0f;
        p.Best = float.MaxValue;
        return true;
    }

    private bool Carry(Peddler p, float dt, ColonyRegistry colonies)
    {
        if (!colonies.TryGetById(p.Host, out var host) || host.IsWild || host.MemberCount <= 0 || host.Nest == null) return Leave(p, colonies);
        _economy.Caravans.Walk(p, host.Nest.Position, dt);
        if (math.distance(p.Position, host.Nest.Position) <= _rules.CaravanArriveRadius)
        {
            Deliver(p, host);
            return false;
        }
        if (p.Stuck < _rules.CaravanStuckSeconds) return true;
        Lost++;
        return false;
    }

    private void Deliver(Peddler p, ColonyState host)
    {
        long value = 0;
        for (int i = 0; i < p.Load.Count; i++)
        {
            int good = p.Load.GoodAt(i), units = p.Load.CountAt(i);
            value += units * _economy.ReferenceOf(good);
            _economy.Maker.Stock.Add(good, units);
            Delivered += units;
        }
        long toll = math.min(MoneyAccounts.Share(value, _rules.PeddlerToll), _economy.Accounts.BalanceOf(MoneyAccounts.Vault));
        if (toll > 0) _economy.Accounts.TryTransfer(MoneyAccounts.Vault, WorldEconomy.AccountOf(host), toll, MoneyReason.Fee);
        Arrived++;
    }

    // A save holds no peddlers: what they carry is saved as already on the shelf of the maker.
    public void CopyLoads(GoodsBag into)
    {
        for (int i = 0; i < _count; i++) _items[i].Load.CopyTo(into);
    }
}
