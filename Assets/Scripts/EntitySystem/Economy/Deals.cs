using Unity.Mathematics;

// What a player asks the deals of a world to do. The numbers are intent only: the server checks every one of them.
public enum DealVerb : byte
{
    FundBounty, CancelBounty, OfferLesson, WithdrawLesson, BuyLesson, SellNews, BuyNews, OrderCaravan, SponsorGuard, RaidCaravan, Lend, Count,
}

public enum DealResult : byte
{
    Ok,
    Closed,
    NotReady,
    Busy,
    Dead,
    BadRequest,
    NoColony,
    NoMoney,
    Full,
    NotFound,
    NotYours,
    OwnDeal,
    TooFar,
    NotEligible,
    NoGoods,
    AlreadyKnown,
    Sated,
    Count,
}

public enum DealTab : byte { Bounties, Lessons, Caravans, Loans, Count }

public struct DealRequest
{
    public DealVerb Verb;
    // A colony, a deal or an account, as the verb reads it.
    public int Target;
    // A task kind, a skill, a cargo kind, as the verb reads it.
    public int Subject;
    // A rate or a price per unit.
    public float Value;
    public float X;
    public float Z;
    public float Seconds;
    public long Amount;
}

// Who asks, and from where.
public readonly struct DealActor
{
    public readonly int Account;
    public readonly float2 Position;
    // The colony the body belongs to, 0 for none.
    public readonly int ColonyId;

    public DealActor(int account, float2 position, int colonyId = 0)
    {
        Account = account;
        Position = position;
        ColonyId = colonyId;
    }
}

// A kind of deal that holds money in escrow. Every held sum has one owner it returns to.
public interface IDealBook
{
    // What a save written now gives back to the account.
    long Refundable(int account);
    // The account dies, leaves or ends: its open deals close and their escrow returns.
    void Close(int account);
}
