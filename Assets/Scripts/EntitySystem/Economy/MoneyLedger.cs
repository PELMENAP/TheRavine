public enum MoneyReason : byte
{
    Trade,
    Fee,
    Escrow,
    Refund,
    Decay,
    Inheritance,
    Extinction,
    Reseed,
    Budding,
    PlayerStart,
    Lobby,
    Casino,
    Bounty,
    Lesson,
    News,
    Prediction,
    Caravan,
    Guard,
    Loan,
    Repaid,
    Merge,
    Shadow,
    Transit,
    Count,
}

// Books the money that enters and leaves the live accounts. Identity: stock change = mint + join - leave.
// Transfers between accounts move no stock; their volume is kept by reason.
public sealed class MoneyLedger
{
    private readonly long[] _moved = new long[(int)MoneyReason.Count];

    // Balances restored from a save: the stock the identity starts from.
    public long Opening { get; private set; }
    public long Minted { get; private set; }
    public long Joined { get; private set; }
    public long Left { get; private set; }

    public long Moved(MoneyReason reason) => _moved[(int)reason];

    // Sums wrap on overflow, so the difference stays exact.
    public long Residual(long stock) => unchecked(stock - Opening - Minted - Joined + Left);

    internal void NoteOpening(long amount) => Opening = unchecked(Opening + amount);
    internal void NoteMint(long amount) => Minted = unchecked(Minted + amount);
    internal void NoteJoin(long amount) => Joined = unchecked(Joined + amount);
    internal void NoteLeave(long amount) => Left = unchecked(Left + amount);
    internal void NoteMove(MoneyReason reason, long amount) => _moved[(int)reason] = unchecked(_moved[(int)reason] + amount);
}
