using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;

[Category("Core")]
public class LoanTests
{
    private const int Creature = 5;
    private static readonly int Player = CodexAuthor.ForPlayer(1);

    private SimulationRules _rules;
    private ColonyRegistry _registry;
    private WorldEconomy _economy;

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
        Set("loansEnabled", true);
        Set("colonyStartMoney", 0L);
        _registry = new ColonyRegistry();
        _registry.Add(float2.zero, null, 8).AddMember(new EntityModel());
        _registry.Add(new float2(40f, 0f), null, 8).AddMember(new EntityModel());
        _economy = NewEconomy(null, true);
        _economy.Accounts.Mint(Player, 1000);
    }

    [TearDown]
    public void TearDown()
    {
        _registry.Dispose();
        TestRules.Release(_rules);
    }

    private ColonyState Borrower => _registry[0];
    private ColonyState Other => _registry[1];
    private LoanBook Book => _economy.Loans;
    private static int Account(ColonyState colony) => WorldEconomy.AccountOf(colony);
    private long Balance(int id) => _economy.Accounts.BalanceOf(id);
    private void Conserved() => Assert.AreEqual(0, _economy.Accounts.Ledger.Residual(_economy.Accounts.Stock));
    private void Step(float dt) => Book.Step(dt, _registry);

    private WorldEconomy NewEconomy(TheRavine.Base.EconomySave save, bool founded)
    {
        var economy = new WorldEconomy(_registry, _rules);
        Assert.IsTrue(economy.Load(save));
        economy.Bind(founded);
        return economy;
    }

    private Loan Lend(int lender, long amount = 100)
    {
        Assert.AreEqual(DealResult.Ok, Book.Lend(lender, Borrower, amount, out _));
        return Book.At(Book.Count - 1);
    }

    private void Spend(long left)
        => _economy.Accounts.TryTransfer(Account(Borrower), MoneyAccounts.Vault, Balance(Account(Borrower)) - left, MoneyReason.Fee);

    [Test]
    public void HalfNow_TheRestOnlyIfTheColonyGrew()
    {
        var loan = Lend(Player);
        Assert.AreEqual(900, Balance(Player));
        Assert.AreEqual(50, Balance(Account(Borrower)));
        Assert.AreEqual(50, loan.Second);
        long first = loan.Owed;
        Assert.AreEqual(50 + MoneyAccounts.Share(50, loan.Rate), first);
        Assert.Greater(first, 50);

        Borrower.AddMember(new EntityModel());
        Step(181f);
        Assert.AreEqual(100, Balance(Account(Borrower)));
        Assert.AreEqual(first * 2, loan.Owed);
        Assert.AreEqual(1, Book.History(Borrower.ColonyId).Taken);
        Conserved();
    }

    [Test]
    public void WithoutGrowth_TheSecondPartReturns()
    {
        var loan = Lend(Player);
        Step(181f);
        Assert.AreEqual(950, Balance(Player));
        Assert.AreEqual(50, Balance(Account(Borrower)));
        Assert.AreEqual(0, loan.Second);
        Conserved();
    }

    [Test]
    public void GraceTakesOnlyWhatIsAboveTheReserve()
    {
        var genes = Borrower.TradeGenes;
        genes.MoneyReserve = 0.5f;
        Borrower.TradeGenes = genes;
        var loan = Lend(Player);
        _economy.Accounts.Mint(Account(Borrower), 20);
        Step(181f);
        Assert.AreEqual(70, Balance(Account(Borrower)));

        Step(120f);
        Assert.AreEqual(35, Balance(Account(Borrower)));
        long owed = loan.Owed;
        Step(1f);
        Assert.AreEqual(35, Balance(Account(Borrower)));
        Assert.AreEqual(owed, loan.Owed);
        Assert.AreEqual(985, Balance(Player));
        Conserved();
    }

    [Test]
    public void AfterTheDueTime_TheWholeTreasuryPays_AndTheRestIsOverdue()
    {
        var loan = Lend(Player);
        Spend(10);
        Step(181f);
        long owed = loan.Owed;
        Step(1100f);
        Assert.AreEqual(0, Balance(Account(Borrower)));
        Assert.AreEqual(owed - 10, loan.Owed);
        Assert.IsTrue(loan.Defaulted);
        Assert.AreEqual(1, Book.History(Borrower.ColonyId).Defaulted);

        _economy.Accounts.Mint(Account(Borrower), 500);
        Step(1f);
        Assert.AreEqual(0, Book.Count);
        Assert.AreEqual(0, Book.History(Borrower.ColonyId).Repaid);
        Conserved();
    }

    [Test]
    public void ADyingColonyPaysWhatItHas_AndTheLenderLosesTheRest()
    {
        Lend(Player);
        Spend(20);
        long vault = Balance(MoneyAccounts.Vault);
        _economy.ColonyExtinct(Borrower);
        Assert.AreEqual(970, Balance(Player));
        Assert.AreEqual(vault, Balance(MoneyAccounts.Vault));
        Assert.AreEqual(0, Book.Count);
        Assert.AreEqual(1, Book.History(Borrower.ColonyId).Defaulted);
        Conserved();
    }

    [Test]
    public void AnAwayLender_IsPaidWhenItReturns()
    {
        int lender = CodexAuthor.ForPlayer(3), again = CodexAuthor.ForPlayer(4);
        _economy.Join(lender, 500, -1, "returning");
        Lend(lender);
        long kept = _economy.Leave(lender);
        _economy.Accounts.Mint(Account(Borrower), 200);
        var genes = Borrower.TradeGenes;
        genes.MoneyReserve = 0f;
        Borrower.TradeGenes = genes;
        Step(181f);
        Step(200f);
        Assert.AreEqual(1, Book.Count);
        long held = Book.At(0).Held;
        Assert.Greater(held, 100);
        Assert.IsTrue(Book.At(0).Settled);

        _economy.Join(again, kept, _economy.DecayRound, "returning");
        Assert.AreEqual(kept + held, Balance(again));
        Assert.AreEqual(0, Book.Count);
        Conserved();
    }

    [Test]
    public void ADaughterColony_IsBornWithTheHistory()
    {
        Lend(Player);
        Spend(0);
        _economy.ColonyExtinct(Borrower);
        _economy.ColonyBudded(Borrower, Other, 0f);
        Assert.AreEqual(1, Book.History(Other.ColonyId).Defaulted);
        Assert.AreEqual(0f, Book.History(Other.ColonyId).Age);
    }

    [Test]
    public void LoansAndHistoriesSurviveASave()
    {
        var loan = Lend(Player);
        var save = _economy.Capture();
        var loaded = NewEconomy(save, false);
        Assert.AreEqual(1, loaded.Loans.Count);
        Assert.AreEqual(loan.Owed, loaded.Loans.At(0).Owed);
        Assert.AreEqual(50, loaded.Loans.At(0).Second);
        Assert.AreEqual(1, loaded.Loans.History(Borrower.ColonyId).Taken);
        Assert.AreEqual(50, loaded.Accounts.BalanceOf(MoneyAccounts.Escrow));
        Assert.AreEqual(0, loaded.Accounts.Ledger.Residual(loaded.Accounts.Stock));

        save.loans[0].owed = -1;
        var broken = new WorldEconomy(_registry, _rules);
        Assert.IsTrue(broken.Load(save));
        Assert.IsTrue(broken.PartsRejected);
        Assert.AreEqual(0, broken.Loans.Count);
    }

    [Test]
    public void OnlyAYoungPoorColonyWithoutADebtBorrows()
    {
        Assert.AreEqual(DealResult.OwnDeal, Book.Lend(Account(Borrower), Borrower, 100, out _));
        Assert.AreEqual(DealResult.BadRequest, Book.Lend(Player, Borrower, 5, out _));
        Assert.AreEqual(DealResult.NoMoney, Book.Lend(CodexAuthor.ForPlayer(9), Borrower, 100, out _));
        Lend(Player);
        Assert.AreEqual(DealResult.NotEligible, Book.Lend(Player, Borrower, 100, out _));

        _economy.Accounts.Mint(Account(Other), 500);
        Assert.AreEqual(DealResult.NotEligible, Book.Lend(Player, Other, 100, out _));
        _economy.Accounts.TryTransfer(Account(Other), MoneyAccounts.Vault, 500, MoneyReason.Fee);
        Step(700f);
        Assert.AreEqual(DealResult.NotEligible, Book.Lend(Player, Other, 100, out _));

        Set("loansEnabled", false);
        Assert.AreEqual(DealResult.Closed, Book.Lend(Player, Other, 100, out _));
    }

    [Test]
    public void AColonyAsksAWillingColony_ElseTheVault()
    {
        _economy.Accounts.Mint(Account(Other), 1000);
        var genes = Other.TradeGenes;
        genes.LendReadiness = 1f;
        genes.MoneyReserve = 0f;
        Other.TradeGenes = genes;
        Book.Seek(Borrower, _registry);
        Assert.AreEqual(Account(Other), Book.At(0).Lender);

        _economy.ColonyExtinct(Borrower);
        genes.LendReadiness = 0f;
        Other.TradeGenes = genes;
        Book.Found(Borrower.ColonyId);
        Book.Seek(Borrower, _registry);
        Assert.AreEqual(MoneyAccounts.Vault, Book.At(0).Lender);
        Conserved();
    }

    [Test]
    public void AClaimFollowsTheLendersHeir()
    {
        _economy.Accounts.Mint(Creature, 100);
        Lend(Creature);
        _economy.CreatureDied(Creature, Other);
        Assert.AreEqual(Account(Other), Book.At(0).Lender);
        Step(181f);
        Assert.AreEqual(50, Balance(Account(Other)));
        Conserved();
    }
}
