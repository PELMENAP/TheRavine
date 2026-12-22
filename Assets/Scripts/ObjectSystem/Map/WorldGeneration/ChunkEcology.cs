using System.Collections.Generic;

namespace TheRavine.Generator
{
    public sealed class ChunkEcology
    {
        public float Fertility = -1f;
        public float Depletion;
        public float SoilEnergy;
        public float[] Humus;
        public byte[] Compaction;
        public TreeSeedCount[] TreeSeeds;
        public readonly List<ChunkCorpse> Corpses = new();
    }

    public struct TreeSeedCount
    {
        public int Sapling;
        public float Seeds;
    }

    public struct ChunkCorpse
    {
        public int Cell;
        public float Energy;
        public int TabooColony;
        public ulong StrainId;
        public ulong LineageId;
        public ushort[] Codons;
    }
}
