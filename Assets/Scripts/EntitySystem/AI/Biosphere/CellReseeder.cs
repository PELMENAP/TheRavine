using Unity.Mathematics;

namespace TheRavine.EntitySystem.Biosphere
{
    public static class CellReseeder
    {
        private const int PlaceAttempts = 8;

        public static void EffectiveWeights(float[] weights, int[] counts, int count, float rareBias, float[] output)
        {
            for (int k = 0; k < count; k++) output[k] = weights[k] / (1f + rareBias * counts[k]);
        }

        public static int Reseed(ChunkBiosphere chunk, in BiosphereParams p, float dt, bool force, float[] weights, float[] energies, int count)
        {
            float budget = math.min(chunk.ReseedBudget + p.ReseedRate * dt, 1f);
            if (force) budget = 1f;

            int queued = 0;
            if (budget >= 1f && (force || NeedsFounders(chunk, in p)))
            {
                float total = 0f;
                for (int k = 0; k < count; k++) total += weights[k];

                if (total > 0f && TryPlace(chunk, force, weights, energies, count, out queued))
                {
                    budget -= 1f;
                }
            }

            chunk.ReseedBudget = budget;
            return queued;
        }

        // With the flag on only an empty chunk gets founders: a species that lost a chunk is not revived next to the winners.
        public static bool NeedsFounders(ChunkBiosphere chunk, in BiosphereParams p)
            => p.ReseedEmptyOnly ? chunk.CellCount == 0 && chunk.SeedCount == 0 : chunk.CellCount < p.ReseedMaxCells;

        // Thin soil takes few founders. The turn of the chunk is spent either way, so high ground is settled more seldom.
        public static bool SoilFeeds(ChunkBiosphere chunk, int pos) => RavineRandom.RangeFloat() < chunk.Soil.ShareAt(chunk.Height[pos]);

        private static bool TryPlace(ChunkBiosphere chunk, bool force, float[] weights, float[] energies, int count, out int queued)
        {
            queued = 0;
            for (int attempt = 0; attempt < PlaceAttempts; attempt++)
            {
                int pos = RavineRandom.RangeInt(0, CellTickJob.ChunkCells);
                if (chunk.Land[pos] == 0) continue;

                if (!force && !SoilFeeds(chunk, pos)) return true;

                int species = BiosphereSystem.PickSpecies(weights, count, RavineRandom.RangeFloat());
                if (!chunk.QueueSeed(pos, energies[species], species, true)) return false;
                queued = 1;
                return true;
            }
            return false;
        }
    }
}
