using System;
using System.Collections.Generic;
using Unity.Mathematics;

using TheRavine.Base;

public sealed class Loan
{
    public int Id;
    public int Borrower;
    // The lending account; a player that is away is named by its profile key instead.
    public int Lender;
    public string LenderKey;
    public long Owed;
    // The second part, in escrow until it is decided.
    public long Second;
    // Repayments of a lender that is away, in escrow.
    public long Held;
    // What the borrower keeps while it repays from above its reserve; below zero until the first repayment.
    public long Floor = -1;
    public float Age;
    public float Rate;
    public int BaseMembers;
    public int BaseCells;
    public bool SecondDecided;
    public bool Defaulted;
    // Nothing more is owed; it stays only for what waits for its lender.
    public bool Settled;

    public bool Away => LenderKey != null;
}

public struct CreditRecord
{
    public float Age;
    public int Taken;
    public int Repaid;
    public int Defaulted;
}

// Loans to young colonies: two parts, interest by risk, repayment out of the treasury. The lender carries the loss of a colony that dies.
// Loans and credit histories are saved.
public sealed class LoanBook : IDealBook
{
    private readonly MoneyAccounts _accounts;
    private readonly SimulationRules _rules;
    private readonly List<Loan> _loans = new();
    private readonly Dictionary<int, CreditRecord> _records = new();
    private readonly List<int> _ids = new();
    private int _nextId;
    private int _cursor;

    public LoanBook(MoneyAccounts accounts, SimulationRules rules)
    {
        _accounts = accounts;
        _rules = rules;
    }

    // The colony a creature belongs to; its genes say whether the creature lends.
    public Func<int, ColonyState> CreatureHome { get; set; }
    // All of an owner's money, escrow of open lots and deals included.
    public Func<int, long> Holdings { get; set; }

    public int Count => _loans.Count;
    public Loan At(int i) => _loans[i];
    public long Lent { get; private set; }
    public long Repaid { get; private set; }
    public long Defaults { get; private set; }

    public long Debt
    {
        get
        {
            long sum = 0;
            for (int i = 0; i < _loans.Count; i++) sum += _loans[i].Owed;
            return sum;
        }
    }

    public CreditRecord History(int colonyId) => _records.TryGetValue(colonyId, out var record) ? record : default;

    public void Clear() => _records.Clear();

    // A colony begins: it is young, and keeps whatever history its place already has.
    public void Found(int colonyId)
    {
        if (!_rules.LoansEnabled) return;
        var record = History(colonyId);
        record.Age = 0f;
        _records[colonyId] = record;
    }

    // A daughter colony is born with the history of its parent.
    public void PassHistory(int parent, int child)
    {
        if (!_rules.LoansEnabled) return;
        var record = History(parent);
        record.Age = 0f;
        _records[child] = record;
    }

    public float Risk(ColonyState colony)
    {
        var record = History(colony.ColonyId);
        float hunger = math.saturate(colony.HungerEma);
        float small = 1f - math.saturate(colony.MemberCount / math.max((float)_rules.LoanSafeMembers, 1f));
        float history = record.Defaulted / (float)(record.Defaulted + record.Repaid + 1);
        return math.saturate(0.25f * (hunger + colony.Pressure + small + history));
    }

    public float Rate(float risk) => math.saturate(_rules.LoanBaseRate + _rules.LoanRiskRate * risk);

    public bool Eligible(ColonyState colony)
    {
        if (colony == null || colony.IsWild || colony.MemberCount <= 0 || colony.Nest == null) return false;
        if (!_records.TryGetValue(colony.ColonyId, out var record) || record.Age > _rules.LoanYoungSeconds) return false;
        for (int i = 0; i < _loans.Count; i++)
            if (_loans[i].Borrower == colony.ColonyId && !_loans[i].Settled) return false;
        return true;
    }

    // A colony takes a loan only while its treasury is low, whoever offers it.
    public bool Wants(ColonyState colony) => _accounts.BalanceOf(WorldEconomy.AccountOf(colony)) < _rules.LoanWantBelow;

    public DealResult Lend(int lender, ColonyState borrower, long amount, out int id)
    {
        id = 0;
        if (!_rules.LoansEnabled) return DealResult.Closed;
        if (borrower == null || borrower.IsWild) return DealResult.NoColony;
        if (!Eligible(borrower) || !Wants(borrower)) return DealResult.NotEligible;
        int account = WorldEconomy.AccountOf(borrower);
        if (lender == account) return DealResult.OwnDeal;
        long first = MoneyAccounts.Share(amount, _rules.LoanFirstShare);
        if (amount < _rules.LoanMinAmount || amount > _rules.LoanMaxAmount || first < 1) return DealResult.BadRequest;
        if (_loans.Count >= _rules.LoanCapacity) return DealResult.Full;
        if (_accounts.BalanceOf(lender) < amount) return DealResult.NoMoney;

        float rate = Rate(Risk(borrower));
        if (_accounts.TryTransfer(lender, account, first, MoneyReason.Loan) != MoneyResult.Ok) return DealResult.NoMoney;
        long second = amount - first;
        if (second > 0 && _accounts.TryTransfer(lender, MoneyAccounts.Escrow, second, MoneyReason.Escrow) != MoneyResult.Ok) second = 0;

        var loan = new Loan
        {
            Id = ++_nextId,
            Borrower = borrower.ColonyId,
            Lender = lender,
            Owed = first + MoneyAccounts.Share(first, rate),
            Second = second,
            Rate = rate,
            BaseMembers = borrower.MemberCount,
            BaseCells = StandingCells(borrower.Sites),
        };
        _loans.Add(loan);
        id = loan.Id;
        var record = History(borrower.ColonyId);
        record.Taken++;
        _records[borrower.ColonyId] = record;
        Lent += first;
        return DealResult.Ok;
    }

    // A young colony short of money looks for a lender: another colony, then a creature, then the vault.
    public void Seek(ColonyState borrower, ColonyRegistry colonies)
    {
        if (!_rules.LoansEnabled || !Eligible(borrower) || !Wants(borrower)) return;
        int account = WorldEconomy.AccountOf(borrower);
        long wanted = math.clamp(_rules.LoanWantBelow - _accounts.BalanceOf(account), _rules.LoanMinAmount, _rules.LoanMaxAmount);
        float risk = Risk(borrower);

        int lender = 0;
        long budget = 0;
        for (int i = 0; i < colonies.Count; i++)
        {
            var other = colonies[i];
            if (other.IsWild || other.MemberCount <= 0 || ReferenceEquals(other, borrower) || other.TradeGenes.LendReadiness < risk) continue;
            int candidate = WorldEconomy.AccountOf(other);
            long spare = _accounts.BalanceOf(candidate)
                - MoneyAccounts.Share(Holdings?.Invoke(candidate) ?? _accounts.BalanceOf(candidate), other.TradeGenes.MoneyReserve);
            if (spare < _rules.LoanMinAmount || spare <= budget) continue;
            budget = spare;
            lender = candidate;
        }

        if (budget == 0 && CreatureHome != null)
        {
            int rows = _accounts.Count;
            for (int k = 0; k < math.min(_rules.LoanScan, rows) && budget == 0; k++)
            {
                _cursor = (_cursor + 1) % rows;
                int id = _accounts.IdAt(_cursor);
                long balance = _accounts.BalanceAt(_cursor);
                if (!CodexAuthor.IsEntity(id) || balance < _rules.LoanMinAmount) continue;
                var home = CreatureHome(id);
                if (home == null || home.IsWild || home.TradeGenes.LendReadiness < risk) continue;
                budget = balance;
                lender = id;
            }
        }

        if (budget == 0)
        {
            if (risk > _rules.LoanVaultRisk) return;
            budget = MoneyAccounts.Share(_accounts.BalanceOf(MoneyAccounts.Vault), _rules.LoanVaultShare);
            lender = MoneyAccounts.Vault;
        }

        long amount = math.min(wanted, budget);
        if (amount >= _rules.LoanMinAmount) Lend(lender, borrower, amount, out _);
    }

    public void Step(float dt, ColonyRegistry colonies)
    {
        _ids.Clear();
        foreach (var pair in _records) _ids.Add(pair.Key);
        for (int i = 0; i < _ids.Count; i++)
        {
            var record = _records[_ids[i]];
            record.Age += dt;
            _records[_ids[i]] = record;
        }

        for (int i = _loans.Count - 1; i >= 0; i--)
        {
            var loan = _loans[i];
            if (loan.Settled)
            {
                Finish(i);
                continue;
            }
            loan.Age += dt;
            if (!colonies.TryGetById(loan.Borrower, out var borrower) || borrower.IsWild || borrower.MemberCount <= 0) continue;

            if (!loan.SecondDecided && loan.Age >= _rules.LoanSecondSeconds) Decide(loan, borrower);
            if (loan.Age >= _rules.LoanGraceSeconds && loan.Owed > 0) Collect(loan, borrower);
            if (loan.Age >= _rules.LoanDueSeconds && loan.Owed > 0) Default(loan);
            if (loan.Owed == 0 && loan.SecondDecided) Settle(loan);
            Finish(i);
        }
    }

    // A colony that dies pays what it has; the rest is the lender's loss.
    public void Collapse(ColonyState colony)
    {
        int account = WorldEconomy.AccountOf(colony);
        for (int i = _loans.Count - 1; i >= 0; i--)
        {
            var loan = _loans[i];
            if (loan.Borrower != colony.ColonyId || loan.Settled) continue;
            Refund(loan);
            Repay(loan, account, math.min(_accounts.BalanceOf(account), loan.Owed));
            if (loan.Owed > 0) Default(loan);
            loan.Owed = 0;
            Settle(loan);
            Finish(i);
        }
    }

    // A claim follows its lender's account to the heir. A colony that inherits a claim on itself is owed nothing.
    public void Transfer(int from, int to)
    {
        for (int i = _loans.Count - 1; i >= 0; i--)
        {
            var loan = _loans[i];
            if (loan.Away || loan.Lender != from || from == to) continue;
            loan.Lender = to;
            if (to != CodexAuthor.ForColony(loan.Borrower)) continue;
            Refund(loan);
            loan.Owed = 0;
            Settle(loan);
            Finish(i);
        }
    }

    public void LenderAway(int account, string key)
    {
        for (int i = 0; i < _loans.Count; i++)
        {
            var loan = _loans[i];
            if (loan.Away || loan.Lender != account) continue;
            loan.LenderKey = key;
            loan.Lender = MoneyAccounts.Vault;
        }
    }

    // What waited for a lender is paid as it returns.
    public void LenderBack(string key, int account)
    {
        for (int i = _loans.Count - 1; i >= 0; i--)
        {
            var loan = _loans[i];
            if (loan.LenderKey != key) continue;
            loan.LenderKey = null;
            loan.Lender = account;
            if (loan.Held > 0 && _accounts.TryTransfer(MoneyAccounts.Escrow, account, loan.Held, MoneyReason.Repaid) == MoneyResult.Ok)
                loan.Held = 0;
            Finish(i);
        }
    }

    // Loans are saved, so a save gives nothing back; deaths end debts through Collapse and move claims through Transfer.
    public long Refundable(int account) => 0;
    public void Close(int account) { }

    // Creatures that are gone leave their claims to the vault; alive == null when no creature of the save does.
    public void SettleLenders(Func<int, bool> alive)
    {
        for (int i = _loans.Count - 1; i >= 0; i--)
        {
            if (i >= _loans.Count) continue;
            var loan = _loans[i];
            if (!loan.Away && CodexAuthor.IsEntity(loan.Lender) && (alive == null || !alive(loan.Lender)))
                Transfer(loan.Lender, MoneyAccounts.Vault);
        }
    }

    // After a load: a debt of a colony that is not here is written off, a claim of one passes to the vault.
    public void Reconcile(ColonyRegistry colonies, bool founded)
    {
        for (int i = _loans.Count - 1; i >= 0; i--)
        {
            var loan = _loans[i];
            if (!loan.Away && CodexAuthor.IsColony(loan.Lender) &&
                (founded || !colonies.TryGetById(CodexAuthor.ColonyOf(loan.Lender), out var lender) || lender.IsWild))
                loan.Lender = MoneyAccounts.Vault;
            if (loan.Settled || (!founded && colonies.TryGetById(loan.Borrower, out var borrower) && !borrower.IsWild)) continue;
            Refund(loan);
            loan.Owed = 0;
            Settle(loan);
            Finish(i);
        }
    }

    public void Capture(Func<int, string> keyOf, out EconomyLoan[] loans, out EconomyCredit[] credit)
    {
        loans = new EconomyLoan[_loans.Count];
        for (int i = 0; i < loans.Length; i++)
        {
            var loan = _loans[i];
            string key = loan.LenderKey ?? (CodexAuthor.IsPlayer(loan.Lender) ? keyOf(loan.Lender) : null);
            loans[i] = new EconomyLoan
            {
                borrower = loan.Borrower,
                lender = key != null || CodexAuthor.IsPlayer(loan.Lender) ? MoneyAccounts.Vault : loan.Lender, lenderKey = key,
                owed = loan.Owed, second = loan.Second, held = loan.Held, floor = loan.Floor, age = loan.Age, rate = loan.Rate,
                baseMembers = loan.BaseMembers, baseCells = loan.BaseCells, secondDecided = loan.SecondDecided,
                defaulted = loan.Defaulted, settled = loan.Settled,
            };
        }

        credit = new EconomyCredit[_records.Count];
        int n = 0;
        foreach (var pair in _records)
            credit[n++] = new EconomyCredit
            {
                colony = pair.Key, age = pair.Value.Age, taken = pair.Value.Taken, repaid = pair.Value.Repaid, defaulted = pair.Value.Defaulted,
            };
    }

    // The escrow of a saved loan is opened here; an entry that is not sound is dropped and makes nothing.
    public bool Restore(EconomyLoan[] loans, EconomyCredit[] credit)
    {
        _loans.Clear();
        _records.Clear();
        bool sound = true;
        if (credit != null)
            foreach (var c in credit)
            {
                if (c == null || c.colony < 0 || !(c.age >= 0f) || !math.isfinite(c.age) || c.taken < 0 || c.repaid < 0 || c.defaulted < 0)
                    sound = false;
                else _records[c.colony] = new CreditRecord { Age = c.age, Taken = c.taken, Repaid = c.repaid, Defaulted = c.defaulted };
            }

        if (loans == null) return sound;
        foreach (var s in loans)
        {
            if (_loans.Count >= _rules.LoanCapacity || !Sound(s) || _accounts.Open(MoneyAccounts.Escrow, s.second + s.held) != MoneyResult.Ok)
            {
                sound = false;
                continue;
            }
            _loans.Add(new Loan
            {
                Id = ++_nextId, Borrower = s.borrower, Lender = s.lender, LenderKey = s.lenderKey, Owed = s.owed, Second = s.second,
                Held = s.held, Floor = s.floor, Age = s.age, Rate = s.rate, BaseMembers = s.baseMembers, BaseCells = s.baseCells,
                SecondDecided = s.secondDecided, Defaulted = s.defaulted, Settled = s.settled,
            });
        }
        return sound;
    }

    private static bool Sound(EconomyLoan s)
        => s != null && s.borrower >= 0 && !CodexAuthor.IsPlayer(s.lender) && s.owed >= 0 && s.second >= 0 && s.held >= 0 && s.floor >= -1 &&
           s.second <= long.MaxValue - s.held && s.age >= 0f && math.isfinite(s.age) && s.rate >= 0f && s.rate <= 1f &&
           (s.lenderKey == null || s.lenderKey.Length > 0);

    private void Decide(Loan loan, ColonyState borrower)
    {
        bool grown = borrower.MemberCount > loan.BaseMembers || StandingCells(borrower.Sites) > loan.BaseCells;
        if (grown && loan.Second > 0 &&
            _accounts.TryTransfer(MoneyAccounts.Escrow, WorldEconomy.AccountOf(borrower), loan.Second, MoneyReason.Loan) == MoneyResult.Ok)
        {
            loan.Owed += loan.Second + MoneyAccounts.Share(loan.Second, loan.Rate);
            Lent += loan.Second;
            loan.Second = 0;
        }
        else Refund(loan);
        loan.SecondDecided = true;
    }

    // After grace from the money above the reserve, after the due time from the whole treasury.
    private void Collect(Loan loan, ColonyState borrower)
    {
        int account = WorldEconomy.AccountOf(borrower);
        long balance = _accounts.BalanceOf(account);
        if (loan.Floor < 0)
            loan.Floor = MoneyAccounts.Share(Holdings?.Invoke(account) ?? balance, borrower.TradeGenes.MoneyReserve);
        long available = loan.Age >= _rules.LoanDueSeconds ? balance : balance - loan.Floor;
        Repay(loan, account, math.min(available, loan.Owed));
    }

    private void Repay(Loan loan, int from, long amount)
    {
        if (amount <= 0) return;
        if (loan.Away)
        {
            if (_accounts.TryTransfer(from, MoneyAccounts.Escrow, amount, MoneyReason.Escrow) != MoneyResult.Ok) return;
            loan.Held += amount;
        }
        else if (from != loan.Lender && _accounts.TryTransfer(from, loan.Lender, amount, MoneyReason.Repaid) != MoneyResult.Ok) return;
        loan.Owed -= amount;
        Repaid += amount;
    }

    // The second part goes back to the lender, or waits for it.
    private void Refund(Loan loan)
    {
        if (loan.Second <= 0)
        {
            loan.SecondDecided = true;
            return;
        }
        if (loan.Away) loan.Held += loan.Second;
        else if (_accounts.TryTransfer(MoneyAccounts.Escrow, loan.Lender, loan.Second, MoneyReason.Refund) != MoneyResult.Ok) return;
        loan.Second = 0;
        loan.SecondDecided = true;
    }

    private void Default(Loan loan)
    {
        if (loan.Defaulted) return;
        loan.Defaulted = true;
        Defaults++;
        var record = History(loan.Borrower);
        record.Defaulted++;
        _records[loan.Borrower] = record;
    }

    private void Settle(Loan loan)
    {
        if (loan.Settled) return;
        loan.Settled = true;
        if (loan.Defaulted) return;
        var record = History(loan.Borrower);
        record.Repaid++;
        _records[loan.Borrower] = record;
    }

    private void Finish(int i)
    {
        var loan = _loans[i];
        if (loan.Settled && loan.Held == 0 && loan.Second == 0) _loans.RemoveAt(i);
    }

    private static int StandingCells(BuildSiteBoard sites)
    {
        int cells = 0;
        if (sites == null) return 0;
        for (int i = 0; i < sites.Slots.Length; i++)
            if (sites.Slots[i].Active) cells += sites.Slots[i].Standing;
        return cells;
    }
}
