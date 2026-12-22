using System.Collections.Generic;
using Unity.Mathematics;
using TheRavine.Base;

// The money of a world: who is paid when a colony or a body begins or ends, the decay, and what is saved. Server only.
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

    public WorldEconomy(ColonyRegistry colonies, SimulationRules rules)
    {
        _colonies = colonies;
        _rules = rules;
    }

    public MoneyAccounts Accounts { get; } = new();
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
            if (_colonies.TryGetById(_saved.colonyIds[i], out var colony) && !colony.IsWild) colony.Nest.Stone = _saved.stone[i];
            else MoveAll(CodexAuthor.ForColony(_saved.colonyIds[i]), MoneyAccounts.Vault, MoneyReason.Extinction);
        }
        _saved = null;
    }

    public void Tick(double now)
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

    public bool TryHostBalance(out long balance)
    {
        balance = _hosting ? Accounts.BalanceOf(_host) : 0L;
        return _hosting;
    }

    // A dead owner without an heir leaves its money to the colony of its body, otherwise to the vault.
    public void Inherit(int deceased, ColonyState colony)
    {
        bool toColony = colony != null && !colony.IsWild && colony.MemberCount > 0;
        MoveAll(deceased, toColony ? AccountOf(colony) : MoneyAccounts.Vault, MoneyReason.Inheritance);
    }

    public void ColonyExtinct(ColonyState colony) => MoveAll(AccountOf(colony), MoneyAccounts.Vault, MoneyReason.Extinction);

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

        var save = new EconomySave
        {
            version = SaveVersion,
            vault = Accounts.BalanceOf(MoneyAccounts.Vault),
            colonyIds = new int[civil],
            treasuries = new long[civil],
            stone = new float[civil],
            decayRound = DecayRound,
            hostDecayRound = _hosting ? DecayRound : _hostRound,
            decayElapsed = (float)_elapsed,
        };
        for (int c = 0, i = 0; c < _colonies.Count; c++)
        {
            var colony = _colonies[c];
            if (colony.IsWild) continue;
            save.colonyIds[i] = colony.ColonyId;
            save.treasuries[i] = Accounts.BalanceOf(AccountOf(colony));
            save.stone[i] = math.max(colony.Nest.Stone, 0f);
            i++;
        }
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
        if (save.decayRound < 0 || save.hostDecayRound < -1 || save.hostDecayRound > save.decayRound ||
            !math.isfinite(save.decayElapsed) || save.decayElapsed < 0f) return false;

        var seen = new HashSet<int>();
        for (int i = 0; i < count; i++)
            if (save.colonyIds[i] < 0 || !seen.Add(save.colonyIds[i]) || save.treasuries[i] < 0 ||
                !math.isfinite(save.stone[i]) || save.stone[i] < 0f) return false;
        return true;
    }
}
