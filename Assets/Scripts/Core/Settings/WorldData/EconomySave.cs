using MemoryPack;

namespace TheRavine.Base
{
    // The money and stone of a world that live nowhere else. Player balances are in the profiles and in WorldState.currency.
    [MemoryPackable]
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
        };
    }
}
