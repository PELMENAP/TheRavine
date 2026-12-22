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
        };
    }
}
