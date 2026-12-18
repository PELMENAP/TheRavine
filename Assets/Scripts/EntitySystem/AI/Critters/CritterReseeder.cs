using Unity.Collections;
using Unity.Mathematics;
using TheRavine.EntitySystem.Biosphere;
using TheRavine.Extensions;
using TheRavine.Generator;

namespace TheRavine.EntitySystem.Critters
{
    public static class CritterReseeder
    {
        public static void EffectiveWeights(SimulationRules.CritterSpeciesRule[] species, int count, CritterWorld world, int slot,
            float rareBias, float[] weights)
        {
            for (int s = 0; s < count; s++)
                weights[s] = species[s].weight / (1f + rareBias * world.SpeciesCount[slot * CritterGenome.MaxSpecies + s]);
        }

        public static int Reseed(float dt, in CritterParams p, CritterWorld world, CritterStore store, NativeArray<float> templates,
            SimulationRules.CritterSpeciesRule[] species, int speciesCount, float[] weights, ref float seedEnergy)
        {
            int added = 0;
            float budgetCap = math.max(1f, p.FoundersPerChunk);
            for (int slot = 0; slot < world.SlotCount; slot++)
            {
                if (!world.SlotUsed(slot) || world.LandCellCount[slot] == 0) continue;

                float budget = math.min(world.Budget[slot] + p.ReseedRate * dt, budgetCap);
                while (budget >= 1f && world.ChunkCount[slot] < p.ReseedMaxPerChunk && store.Count < p.MaxPopulation)
                {
                    EffectiveWeights(species, speciesCount, world, slot, p.ReseedRareBias, weights);
                    int kind = BiosphereSystem.PickSpecies(weights, speciesCount, RavineRandom.RangeFloat());
                    if (!(weights[kind] > 0f)) { budget = 0f; break; }
                    if (!PlaceFounder(slot, kind, in p, world, store, templates, species, ref seedEnergy)) break;

                    budget -= 1f;
                    added++;
                    world.ChunkCount[slot]++;
                    world.SpeciesCount[slot * CritterGenome.MaxSpecies + kind]++;
                }
                world.Budget[slot] = budget;
            }
            return added;
        }

        public static bool PlaceFounder(int slot, int kind, in CritterParams p, CritterWorld world, CritterStore store,
            NativeArray<float> templates, SimulationRules.CritterSpeciesRule[] species, ref float seedEnergy)
        {
            var land = world.LandOf(slot);
            int cell = -1;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                int c = RavineRandom.RangeInt(0, CritterWorldView.LandCells);
                if (land[c] != 0) { cell = c; break; }
            }
            if (cell < 0) return false;

            long key = world.KeyOfSlot(slot);
            int cx = (Position2Int.GetX(key) << CritterWorldView.ChunkShift) + (cell & (CritterWorldView.ChunkSize - 1));
            int cz = (Position2Int.GetY(key) << CritterWorldView.ChunkShift) + (cell >> CritterWorldView.ChunkShift);
            var position = new float2((cx + RavineRandom.RangeFloat()) * MapGenerator.TerrainScale,
                                      (cz + RavineRandom.RangeFloat()) * MapGenerator.TerrainScale);

            float energy = species[kind].founderEnergy;
            int index = store.Add(position, RavineRandom.RangeFloat(0f, math.PI * 2f), (byte)kind, energy);
            var rng = new Unity.Mathematics.Random((uint)RavineRandom.RangeInt(1, int.MaxValue));
            CritterGenome.Mutate(templates, kind * CritterGenome.Count, store.Genome, CritterStore.GenomeOffset(index),
                p.FounderNoise, p.MutationSigma, ref rng);

            float capacity = p.EnergyPerSize * store.Genome[CritterStore.GenomeOffset(index) + CritterGenome.IdxSize];
            if (energy > capacity)
            {
                energy = capacity;
                var energies = store.Energy;
                energies[index] = energy;
            }
            seedEnergy += energy;
            return true;
        }
    }
}
