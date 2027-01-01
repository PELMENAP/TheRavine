namespace TheRavine.EntitySystem.Biosphere
{
    public struct BiosphereParams
    {
        public bool Selection;
        public int StreamCache;
        public float StructureShare;
        public bool  Enabled;
        public int   FieldSide;
        public int   MaxCellsPerChunk;
        public int   FoundersPerChunk;
        public float ReseedRate;
        public float ReseedRareBias;
        public int   ReseedMaxCells;
        public int   FruitPerChunkTick;
        public int   FruitSearchCells;
        public int   Morphogens;
        public float ReactionMinExtent;
        public float UptakeRate;
        public float ExcretionRate;
        public float ContentCapacity;
        public float SoilUptake;
        public float BasalDrain;
        public float EnergyMax;
        public float DivideEnergy;
        public float DivideCost;
        public float DivideChildShare;
        public float MutationChance;
        public float MutationSigma;
        public float MorphogenCost;
        public float GrazeFraction;
        public float AdhesionCost;
        public float BondShareRate;
        public float BondGuard;
        public float BondDrainSave;
        public int   EmigrantsPerChunkTick;
        public int   SporesPerChunkTick;
        public float SporeEnergy;
        public float SporeCost;
        public float SporeMaxCells;
        public float TimeScale;
        public bool  ReseedEmptyOnly;
        public int   FarTicks;
        public float FarDistance;
        public float MyceliumWebAlpha;
        public float MyceliumWebDensityRef;
    }
}
