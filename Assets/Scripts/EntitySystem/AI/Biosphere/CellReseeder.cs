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
            if (budget >= 1f && (chunk.CellCount < p.ReseedMaxCells || force))
            {
                float total = 0f;
                for (int k = 0; k < count; k++) total += weights[k];

                if (total > 0f && TryPlace(chunk, weights, energies, count))
                {
                    budget -= 1f;
                    queued = 1;
                }
            }

            chunk.ReseedBudget = budget;
            return queued;
        }

        private static bool TryPlace(ChunkBiosphere chunk, float[] weights, float[] energies, int count)
        {
            for (int attempt = 0; attempt < PlaceAttempts; attempt++)
            {
                int pos = RavineRandom.RangeInt(0, CellTickJob.ChunkCells);
                if (chunk.Land[pos] == 0) continue;

                int species = BiosphereSystem.PickSpecies(weights, count, RavineRandom.RangeFloat());
                return chunk.QueueSeed(pos, energies[species], species);
            }
            return false;
        }
    }
}
