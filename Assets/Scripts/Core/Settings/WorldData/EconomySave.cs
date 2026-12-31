using System;

namespace TheRavine.Base
{
    // The trust in one seller: a player by its profile key, anyone else by its account.
    public partial class EconomyTrust
    {
        public int account;
        public string key;
        public float value;

        public EconomyTrust Clone() => new() { account = account, key = key, value = value };
    }

    // A debt of a colony, with what it holds in escrow.
    public partial class EconomyLoan
    {
        public int borrower;
        public int lender;
        public string lenderKey;
        public long owed;
        public long second;
        public long held;
        public long floor;
        public float age;
        public float rate;
        public int baseMembers;
        public int baseCells;
        public bool secondDecided;
        public bool defaulted;
        public bool settled;

        public EconomyLoan Clone() => (EconomyLoan)MemberwiseClone();
    }

    public partial class EconomyCredit
    {
        public int colony;
        public float age;
        public int taken;
        public int repaid;
        public int defaulted;

        public EconomyCredit Clone() => (EconomyCredit)MemberwiseClone();
    }

    // A caravan on its way, with what it holds in escrow.
    public partial class EconomyCaravan
    {
        public int buyer;
        public int seller;
        public int payer;
        public byte kind;
        public float sent;
        public float cargo;
        public long price;
        public float x;
        public float z;
        public bool returning;
        public bool buyerGone;
        public bool sellerGone;
        public float progress;
        public long fund;
        public long raised;
        public int[] backers;
        public long[] shares;
        public byte transitPhase;
        public int transitCarriageId;
        public int originStop;
        public int targetStop;

        public EconomyCaravan Clone()
        {
            var copy = (EconomyCaravan)MemberwiseClone();
            copy.backers = backers != null ? (int[])backers.Clone() : null;
            copy.shares = shares != null ? (long[])shares.Clone() : null;
            return copy;
        }
    }

    // The money and stone of a world that live nowhere else. Player balances are in the profiles and in WorldState.currency.
    public partial class EconomySave
    {
        public int version;
        public long vault;
        public int[] colonyIds;
        public long[] treasuries;
        public float[] stone;
        public long decayRound;
        public long hostDecayRound;
        public float decayElapsed;
        // What the market maker owns and what is still owed to the host, lots counted as cancelled.
        public int[] vaultGoods;
        public int[] vaultCounts;
        public int[] hostGoods;
        public int[] hostCounts;
        public int[] censusGoods;
        public float[] censusAverages;
        // Trading genes of the colonies, and the energy their unsold blocks give back to nest storage.
        public float[] tradeReserve;
        public float[] tradeTolerance;
        public float[] storageOwed;
        // Wallets of living creatures by entity id.
        public int[] creatureIds;
        public long[] creatureMoney;
        // Finished lessons of creature teachers, and the trust in sellers of news.
        public int[] lessonTeachers;
        public int[] lessonCounts;
        public EconomyTrust[] trust;
        public EconomyCaravan[] caravans;
        public float[] tradeLend;
        public EconomyLoan[] loans;
        public EconomyCredit[] credit;
        // Goods of the shadow colonies; null while they never traded.
        public int[] shadowGoods;
        public int[] shadowCounts;
        public long[] prices, activity;

        public EconomySave Clone() => new()
        {
            version = version,
            vault = vault,
            colonyIds = colonyIds != null ? (int[])colonyIds.Clone() : null,
            treasuries = treasuries != null ? (long[])treasuries.Clone() : null,
            stone = stone != null ? (float[])stone.Clone() : null,
            decayRound = decayRound,
            hostDecayRound = hostDecayRound,
            decayElapsed = decayElapsed,
            vaultGoods = vaultGoods != null ? (int[])vaultGoods.Clone() : null,
            vaultCounts = vaultCounts != null ? (int[])vaultCounts.Clone() : null,
            hostGoods = hostGoods != null ? (int[])hostGoods.Clone() : null,
            hostCounts = hostCounts != null ? (int[])hostCounts.Clone() : null,
            censusGoods = censusGoods != null ? (int[])censusGoods.Clone() : null,
            censusAverages = censusAverages != null ? (float[])censusAverages.Clone() : null,
            tradeReserve = tradeReserve != null ? (float[])tradeReserve.Clone() : null,
            tradeTolerance = tradeTolerance != null ? (float[])tradeTolerance.Clone() : null,
            storageOwed = storageOwed != null ? (float[])storageOwed.Clone() : null,
            creatureIds = creatureIds != null ? (int[])creatureIds.Clone() : null,
            creatureMoney = creatureMoney != null ? (long[])creatureMoney.Clone() : null,
            lessonTeachers = lessonTeachers != null ? (int[])lessonTeachers.Clone() : null,
            lessonCounts = lessonCounts != null ? (int[])lessonCounts.Clone() : null,
            trust = trust != null ? Array.ConvertAll(trust, t => t?.Clone()) : null,
            caravans = caravans != null ? Array.ConvertAll(caravans, c => c?.Clone()) : null,
            tradeLend = tradeLend != null ? (float[])tradeLend.Clone() : null,
            loans = loans != null ? Array.ConvertAll(loans, l => l?.Clone()) : null,
            credit = credit != null ? Array.ConvertAll(credit, c => c?.Clone()) : null,
            shadowGoods = shadowGoods != null ? (int[])shadowGoods.Clone() : null,
            prices = (long[])prices?.Clone(), activity = (long[])activity?.Clone(),
            shadowCounts = shadowCounts != null ? (int[])shadowCounts.Clone() : null,
        };
    }
}
