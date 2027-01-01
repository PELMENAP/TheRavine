using NUnit.Framework;
using Random = System.Random;

[Category("Core")]
public class MoneyAccountsTests
{
    private const int Player = -1;
    private const int Colony = CodexAuthor.ColonyBase + 1;

    [Test]
    public void ATransferRefusesNonPositiveAmountsOverdraftAndOverflow()
    {
        var accounts = new MoneyAccounts();
        accounts.Mint(Player, 100);
        accounts.Mint(Colony, long.MaxValue);

        Assert.AreEqual(MoneyResult.NotPositive, accounts.TryTransfer(Player, Colony, 0, MoneyReason.Trade));
        Assert.AreEqual(MoneyResult.NotPositive, accounts.TryTransfer(Player, Colony, -5, MoneyReason.Trade));
        Assert.AreEqual(MoneyResult.Overdraft, accounts.TryTransfer(Player, MoneyAccounts.Vault, 101, MoneyReason.Trade));
        Assert.AreEqual(MoneyResult.Overdraft, accounts.TryTransfer(-77, Player, 1, MoneyReason.Trade));
        Assert.AreEqual(MoneyResult.Overflow, accounts.TryTransfer(Player, Colony, 1, MoneyReason.Trade));
        Assert.AreEqual(MoneyResult.NotPositive, accounts.Mint(Player, 0));
        Assert.AreEqual(MoneyResult.Overflow, accounts.Mint(Colony, 1));

        Assert.AreEqual(100, accounts.BalanceOf(Player));
        Assert.AreEqual(long.MaxValue, accounts.BalanceOf(Colony));
        Assert.AreEqual(0, accounts.Ledger.Moved(MoneyReason.Trade));
    }

    [Test]
    public void DecayRoundsDownAndSparesTheVaultAndEscrow()
    {
        Assert.AreEqual(0, MoneyAccounts.Share(99, 0.01f));
        Assert.AreEqual(1, MoneyAccounts.Share(100, 0.01f));
        Assert.AreEqual(1, MoneyAccounts.Share(199, 0.01f));
        Assert.AreEqual(long.MaxValue / 2, MoneyAccounts.Share(long.MaxValue, 0.5));
        Assert.AreEqual(0, MoneyAccounts.Share(1000, 0d));
        Assert.AreEqual(1000, MoneyAccounts.Share(1000, 1d));

        var accounts = new MoneyAccounts();
        accounts.Mint(Player, 250);
        accounts.Mint(Colony, 99);
        accounts.Mint(MoneyAccounts.Vault, 500);
        accounts.Mint(MoneyAccounts.Escrow, 500);
        accounts.Decay(0.01f);

        Assert.AreEqual(248, accounts.BalanceOf(Player));
        Assert.AreEqual(99, accounts.BalanceOf(Colony));
        Assert.AreEqual(502, accounts.BalanceOf(MoneyAccounts.Vault));
        Assert.AreEqual(500, accounts.BalanceOf(MoneyAccounts.Escrow));
        Assert.AreEqual(2, accounts.Ledger.Moved(MoneyReason.Decay));
    }

    [Test]
    [Category("Fuzz")]
    public void TheStockEqualsMintPlusJoinMinusLeaveAfterRandomOperations()
    {
        var accounts = new MoneyAccounts();
        var random = new Random(1234);
        int[] ids = { -3, -2, -1, MoneyAccounts.Vault, MoneyAccounts.Escrow, 4, 5, Colony, Colony + 1 };

        for (int i = 0; i < 10000; i++)
        {
            int a = ids[random.Next(ids.Length)], b = ids[random.Next(ids.Length)];
            long amount = random.Next(-50, 500);
            switch (random.Next(5))
            {
                case 0: accounts.Mint(a, amount); break;
                case 1: accounts.Join(a, amount); break;
                case 2: accounts.Leave(a); break;
                case 3: accounts.TryTransfer(a, b, amount, MoneyReason.Trade); break;
                default: accounts.Decay(0.05); break;
            }
            Assert.AreEqual(0, accounts.Ledger.Residual(accounts.Stock), $"operation {i}");
        }

        long sum = 0;
        for (int i = 0; i < accounts.Count; i++)
        {
            Assert.GreaterOrEqual(accounts.BalanceAt(i), 0);
            sum += accounts.BalanceAt(i);
        }
        Assert.AreEqual(accounts.Ledger.Minted + accounts.Ledger.Joined - accounts.Ledger.Left, sum);
    }
}
