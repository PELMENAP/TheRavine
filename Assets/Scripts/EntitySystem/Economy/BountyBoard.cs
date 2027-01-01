using Unity.Mathematics;

public struct Bounty
{
    public int Id;
    public int Colony;
    public int Funder;
    public TaskKind Kind;
    // Money for one unit of energy delivered.
    public float Rate;
    // What is still in escrow for the funder.
    public long Remaining;
    public double Expires;
}

// Money promised for energy brought to a colony. Pay follows the delivered amount; what is not earned returns to the funder.
// A save is written as if every bounty were cancelled.
public sealed class BountyBoard : IDealBook
{
    private readonly MoneyAccounts _accounts;
    private readonly SimulationRules _rules;
    private readonly Bounty[] _items;
    private int _count;
    private int _nextId;

    public BountyBoard(MoneyAccounts accounts, SimulationRules rules)
    {
        _accounts = accounts;
        _rules = rules;
        _items = new Bounty[rules.BountyCapacity];
    }

    public int Count => _count;
    public ref readonly Bounty At(int i) => ref _items[i];

    public DealResult Fund(int funder, ColonyState colony, TaskKind kind, float rate, long total, float seconds, double now, out int id)
    {
        id = 0;
        if (!_rules.BountiesEnabled) return DealResult.Closed;
        if (colony == null || colony.IsWild || colony.MemberCount <= 0) return DealResult.NoColony;
        if (!ColonyTaskBoard.IsKind((byte)kind) || !(rate > 0f && rate <= _rules.BountyMaxRate) || total < 1 || total > _rules.BountyMaxTotal ||
            !(seconds > 0f && seconds <= _rules.BountyMaxSeconds)) return DealResult.BadRequest;

        int open = 0;
        for (int i = 0; i < _count; i++)
            if (_items[i].Funder == funder) open++;
        if (_count == _items.Length || open >= _rules.BountyMaxPerFunder) return DealResult.Full;
        if (_accounts.TryTransfer(funder, MoneyAccounts.Escrow, total, MoneyReason.Escrow) != MoneyResult.Ok) return DealResult.NoMoney;

        id = ++_nextId;
        _items[_count++] = new Bounty
        {
            Id = id, Colony = colony.ColonyId, Funder = funder, Kind = kind, Rate = rate, Remaining = total, Expires = now + seconds,
        };
        return DealResult.Ok;
    }

    public DealResult Cancel(int funder, int id, out long returned)
    {
        returned = 0;
        for (int i = 0; i < _count; i++)
        {
            if (_items[i].Id != id) continue;
            if (_items[i].Funder != funder) return DealResult.NotYours;
            returned = _items[i].Remaining;
            End(i);
            return DealResult.Ok;
        }
        return DealResult.NotFound;
    }

    // Pays the performer for energy it delivered from the best open bounty it did not fund itself; nothing without need.
    public long Pay(int colonyId, TaskKind kind, int performer, float energy, float need, double now)
    {
        if (_count == 0 || !(need > 0f) || !(energy > 0f) || performer == MoneyAccounts.Vault) return 0;
        int best = -1;
        for (int i = 0; i < _count; i++)
        {
            ref readonly var b = ref _items[i];
            if (b.Colony != colonyId || b.Kind != kind || b.Funder == performer || b.Expires <= now) continue;
            if (best < 0 || b.Rate > _items[best].Rate || (b.Rate == _items[best].Rate && b.Expires < _items[best].Expires)) best = i;
        }
        if (best < 0) return 0;

        ref var bounty = ref _items[best];
        double due = math.floor((double)energy * bounty.Rate);
        long pay = due >= bounty.Remaining ? bounty.Remaining : (long)due;
        if (pay <= 0 || _accounts.TryTransfer(MoneyAccounts.Escrow, performer, pay, MoneyReason.Bounty) != MoneyResult.Ok) return 0;
        bounty.Remaining -= pay;
        if (bounty.Remaining <= 0) RemoveAt(best);
        return pay;
    }

    // The brain reward of a paid deed, so that paid work can be learned.
    public float Reward(long pay) => math.min(pay * _rules.BountyRewardPerCoin, _rules.BountyRewardCap);

    public bool Funds(int colonyId, TaskKind kind, double now)
    {
        for (int i = 0; i < _count; i++)
            if (_items[i].Colony == colonyId && _items[i].Kind == kind && _items[i].Expires > now) return true;
        return false;
    }

    public bool HasOpen(int funder, int colonyId, TaskKind kind)
    {
        for (int i = 0; i < _count; i++)
            if (_items[i].Funder == funder && _items[i].Colony == colonyId && _items[i].Kind == kind) return true;
        return false;
    }

    public void Step(double now)
    {
        for (int i = _count - 1; i >= 0; i--)
            if (_items[i].Expires <= now) End(i);
    }

    public long Refundable(int account)
    {
        long sum = 0;
        for (int i = 0; i < _count; i++)
            if (_items[i].Funder == account) sum += _items[i].Remaining;
        return sum;
    }

    // Ends what the account funded and, for a colony, what was offered for work in its nest.
    public void Close(int account)
    {
        for (int i = _count - 1; i >= 0; i--)
            if (_items[i].Funder == account || CodexAuthor.ForColony(_items[i].Colony) == account) End(i);
    }

    private void End(int i)
    {
        _accounts.TryTransfer(MoneyAccounts.Escrow, _items[i].Funder, _items[i].Remaining, MoneyReason.Refund);
        RemoveAt(i);
    }

    private void RemoveAt(int i)
    {
        _items[i] = _items[--_count];
        _items[_count] = default;
    }
}
