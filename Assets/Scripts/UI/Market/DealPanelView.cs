using System.Globalization;

// What the market panel shows of the deals: texts, what a row allows and the request a confirmation sends. No elements here.
public static class DealPanelView
{
    public const int MaxActions = 2;
    private const long MaxSponsor = 100000;
    private const long StartSponsor = 10;

    public static string TabName(DealTab tab) => tab switch
    {
        DealTab.Bounties => "Bounties",
        DealTab.Lessons => "Lessons and news",
        DealTab.Caravans => "Caravans",
        DealTab.Loans => "Loans",
        _ => "Exchange",
    };

    // A tab exists only while its deals are on.
    public static bool Enabled(DealTab tab, SimulationRules rules) => tab switch
    {
        DealTab.Bounties => rules.BountiesEnabled,
        DealTab.Lessons => rules.KnowledgeTradeEnabled,
        DealTab.Caravans => rules.CaravansEnabled,
        DealTab.Loans => rules.LoansEnabled,
        _ => false,
    };

    // A lesson under way and bought news are the viewer's by their kind.
    public static bool IsOwn(in DealRow row)
        => (row.Flags & DealFlags.Own) != 0 || row.Kind == DealRowKind.Lesson || row.Kind == DealRowKind.NewsSale;

    // The same row across two packets.
    public static bool Same(in DealRow a, in DealRow b)
        => a.Kind == b.Kind && a.Id == b.Id && a.Party == b.Party && a.Subject == b.Subject && a.Aux == b.Aux;

    public static string Empty(bool own) => own ? "No deals of yours" : "No open deals";

    public static string Title(in DealRow row) => row.Kind switch
    {
        DealRowKind.Bounty => $"Colony {row.Party}: {Task(row.Subject)}, {Number(row.Value)} per energy",
        DealRowKind.LessonOffer => $"Skill {row.Subject} from {Who(row.Party)}, {row.Amount}",
        DealRowKind.Lesson => $"Lesson: skill {row.Subject} with {Who(row.Party)}",
        DealRowKind.NewsOffer => $"{Claim(row.Subject)} from {Who(row.Party)}, {row.Amount}",
        DealRowKind.NewsSale => $"{Claim(row.Subject)} at ({Number(row.X)}; {Number(row.Z)})",
        DealRowKind.Caravan => $"Colony {row.Party} to {row.Aux}: {Cargo(row.Subject)} {Number(row.Value)}",
        DealRowKind.CaravanQuote => $"Colony {row.Party} sells {Cargo(row.Subject)} {Number(row.Value)}",
        DealRowKind.Loan => $"{Who(row.Party)} to colony {row.Aux}: owes {row.Amount}",
        DealRowKind.Borrower => $"Colony {row.Party}: risk {Percent(row.Score)}",
        _ => string.Empty,
    };

    // Price, risk and what returns when it fails.
    public static string Terms(in DealRow row) => row.Kind switch
    {
        DealRowKind.Bounty => $"Pays {Number(row.Value)} per unit of energy delivered, {row.Amount} left.\n" +
            $"Ends in {Number(row.Seconds)} s; the rest returns to the funder.",
        DealRowKind.LessonOffer => $"Price {row.Amount}, up to level {Number(row.Value)}.\nLessons given: {Number(row.Score)}.\n" +
            "No level without your own actions. Unearned money returns if either side leaves.",
        DealRowKind.Lesson => $"Price {row.Amount}, up to level {Number(row.Value)}, {row.Back} still held.\n" +
            $"Ends in {Number(row.Seconds)} s; what is held then returns to the student.",
        DealRowKind.NewsOffer => $"Price {row.Amount}. Seller trust {Percent(row.Score)}.\nThe claim may be false or stale.\n" +
            $"{row.Back} returns unless someone of yours goes there and it holds.",
        DealRowKind.NewsSale => $"Seller trust {Percent(row.Score)}, {row.Back} still held.\n" +
            $"Go there within {Number(row.Seconds)} s to check the claim.",
        DealRowKind.Caravan => $"Guards {Number(row.Score)}, guard fund {row.Amount}, price held {row.Back}.\n" +
            "The seller is paid for what arrives; the rest returns to the payer." +
            ((row.Flags & DealFlags.Returning) != 0 ? "\nTurning back." : string.Empty),
        DealRowKind.CaravanQuote => $"Price {row.Amount} for {Number(row.Value)}.\nThe road may lose or be raided.\n" +
            "Money for what does not arrive returns to you.",
        DealRowKind.Loan => $"Owed {row.Amount}, second part {row.Back}, rate {Percent(row.Value)}.\n" +
            (row.Score > 0f ? "Overdue: the whole treasury repays." : $"Due in {Number(row.Seconds)} s.") +
            "\nA colony that dies pays what it has; the rest is lost.",
        DealRowKind.Borrower => $"Rate {Percent(row.Value)}, risk {Percent(row.Score)}.\n" +
            $"Loans repaid {row.Subject}, overdue {row.Aux}.\n" +
            ((row.Flags & DealFlags.CanAct) != 0
                ? "The second part is paid only if the colony grows, otherwise it returns.\nIf the colony dies, the unpaid debt is lost."
                : "Not borrowing now."),
        _ => string.Empty,
    };

    // What the viewer may confirm on a row, first the usual one.
    public static int Actions(in DealRow row, DealVerb[] actions)
    {
        bool own = (row.Flags & DealFlags.Own) != 0;
        bool can = (row.Flags & DealFlags.CanAct) != 0;
        int n = 0;
        switch (row.Kind)
        {
            case DealRowKind.Bounty when own: actions[n++] = DealVerb.CancelBounty; break;
            case DealRowKind.LessonOffer: actions[n++] = own ? DealVerb.WithdrawLesson : DealVerb.BuyLesson; break;
            case DealRowKind.NewsOffer when !own: actions[n++] = DealVerb.BuyNews; break;
            case DealRowKind.Caravan:
                actions[n++] = DealVerb.SponsorGuard;
                if (row.Subject == (int)CargoKind.Food) actions[n++] = DealVerb.RaidCaravan;
                break;
            case DealRowKind.CaravanQuote: actions[n++] = DealVerb.OrderCaravan; break;
            case DealRowKind.Borrower when can: actions[n++] = DealVerb.Lend; break;
        }
        return n;
    }

    public static string ActionName(DealVerb verb) => verb switch
    {
        DealVerb.CancelBounty => "Cancel bounty",
        DealVerb.WithdrawLesson => "Withdraw offer",
        DealVerb.BuyLesson => "Buy lesson",
        DealVerb.BuyNews => "Buy news",
        DealVerb.SponsorGuard => "Fund guards",
        DealVerb.RaidCaravan => "Raid",
        DealVerb.OrderCaravan => "Order caravan",
        DealVerb.Lend => "Lend",
        _ => "Confirm",
    };

    // The one number a row asks for before it can be confirmed.
    public static bool TryChoice(in DealRow row, out string name, out long min, out long max, out long start)
    {
        switch (row.Kind)
        {
            case DealRowKind.Caravan:
                (name, min, max, start) = ("Coins", 1, MaxSponsor, StartSponsor);
                return true;
            case DealRowKind.CaravanQuote:
                (name, min, max, start) = ("Buyer colony", 0, ColonyRegistry.MaxColonies - 1, row.Party == 0 ? 1 : 0);
                return true;
            case DealRowKind.Borrower when (row.Flags & DealFlags.CanAct) != 0:
                (name, min, max, start) = ("Coins", row.Back, row.Amount, row.Back);
                return true;
            default:
                (name, min, max, start) = (string.Empty, 0, 0, 0);
                return false;
        }
    }

    public static DealRequest Request(DealVerb verb, in DealRow row, long choice) => verb switch
    {
        DealVerb.CancelBounty => new DealRequest { Verb = verb, Target = row.Id },
        DealVerb.WithdrawLesson => new DealRequest { Verb = verb, Subject = row.Subject },
        DealVerb.BuyLesson => new DealRequest { Verb = verb, Target = row.Party, Subject = row.Subject },
        DealVerb.BuyNews => new DealRequest { Verb = verb, Target = row.Id },
        DealVerb.SponsorGuard => new DealRequest { Verb = verb, Target = row.Id, Amount = choice },
        DealVerb.RaidCaravan => new DealRequest { Verb = verb, Target = row.Id },
        DealVerb.OrderCaravan => new DealRequest
        {
            Verb = verb, Target = (int)choice, Amount = row.Party, Subject = row.Subject, Value = row.Value,
        },
        DealVerb.Lend => new DealRequest { Verb = verb, Target = row.Party, Amount = choice },
        _ => new DealRequest { Verb = DealVerb.Count },
    };

    public static string Answer(DealResult result) => result switch
    {
        DealResult.Ok => "Done",
        DealResult.Closed => "These deals are off in this world",
        DealResult.Busy => "Too many requests",
        DealResult.Dead => "The body is dead",
        DealResult.BadRequest => "Terms out of bounds",
        DealResult.NoColony => "No such colony",
        DealResult.NoMoney => "Not enough money",
        DealResult.Full => "Too many open deals",
        DealResult.NotFound => "No such deal",
        DealResult.NotYours => "Not your deal",
        DealResult.OwnDeal => "No deal with yourself",
        DealResult.TooFar => "Too far away",
        DealResult.NotEligible => "Conditions are not met",
        DealResult.NoGoods => "Nothing to hand over",
        DealResult.AlreadyKnown => "Already known",
        DealResult.Sated => "The stomach is full",
        _ => "Deals are not ready",
    };

    private static string Who(int account)
        => account == MoneyAccounts.Vault ? "the vault"
            : CodexAuthor.IsColony(account) ? "colony " + CodexAuthor.ColonyOf(account)
            : CodexAuthor.IsPlayer(account) ? "a player" : "creature " + account;

    private static string Task(int kind) => kind == (int)TaskKind.BringFuel ? "fuel" : "food";
    private static string Cargo(int kind) => kind == (int)CargoKind.Stone ? "stone" : "food";
    private static string Claim(int kind) => kind == (int)NewsKind.Danger ? "Dangerous place" : "Place with food";
    private static string Number(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    private static string Percent(float share) => Number(share * 100f) + "%";
}
