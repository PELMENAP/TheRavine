namespace TheRavine.EntitySystem.Critters
{
    public struct CritterParams
    {
        public bool  Enabled;
        public int   Capacity;
        public int   MaxPopulation;
        public float TickInterval;
        public float MaxStep;
        public int   FoundersPerChunk;
        public float ReseedRate;
        public float ReseedRareBias;
        public int   ReseedMaxPerChunk;
        public float FounderNoise;
        public float SenseRadius;
        public int   ReachCells;
        public float DensityNorm;
        public float MaxSpeed;
        public float SizeSpeedExponent;
        public float SpeedCostExponent;
        public float SpeedUpkeep;
        public int   MaxStepsPerTick;
        public int   LegMaxCells;
        public float LegMaxSeconds;
        public float TurnRate;
        public float Wander;
        public float EnergyPerSize;
        public float SatedFraction;
        public float BasalDrain;
        public float MoveCost;
        public float DigestEfficiency;
        public float MeatEfficiency;
        public float AttackBase;
        public float AttackSlope;
        public float AttackCost;
        public float StrikeBase;
        public float StrikeSlope;
        public float BirthCost;
        public float ChildShare;
        public float MutationChance;
        public float MutationSigma;
        public float CorpseMinEnergy;
        public int   CellCapacity;
        public float FleeSpeed;
        public float ViralGrowth;
        public float ViralDrainMul;
        public float ViralClearance;
        public float ImmuneClearance;
        public float ImmuneUpkeep;
        public float ViralContact;
        public float ViralStart;
    }
}
