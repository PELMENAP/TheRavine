using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace TheRavine.EntitySystem.Biosphere
{
    // One chunk's memory as raw pointers plus the scalars of the current tick. BiosphereStepJob reads and writes only its own slot.
    // The chunk set binds the fixed arrays. WriteTick refreshes the field pointers on expansion and sets per-tick scalars.
    public unsafe struct ChunkSlot
    {
        [NativeDisableUnsafePtrRestriction] public int*   Pos;
        [NativeDisableUnsafePtrRestriction] public float* Energy;
        [NativeDisableUnsafePtrRestriction] public float* Timer;
        [NativeDisableUnsafePtrRestriction] public float* FruitTimer;
        [NativeDisableUnsafePtrRestriction] public int*   Type;
        [NativeDisableUnsafePtrRestriction] public int*   Species;
        [NativeDisableUnsafePtrRestriction] public int* ProgramOffsets;
        [NativeDisableUnsafePtrRestriction] public GeneParameters* Parameters;
        [NativeDisableUnsafePtrRestriction] public float* Content;
        [NativeDisableUnsafePtrRestriction] public short* Occupancy;
        [NativeDisableUnsafePtrRestriction] public byte*  Land;
        [NativeDisableUnsafePtrRestriction] public SeedRequest*  Seeds;
        [NativeDisableUnsafePtrRestriction] public FruitRequest* Fruit;
        [NativeDisableUnsafePtrRestriction] public CellGene* SeedGenes;
        [NativeDisableUnsafePtrRestriction] public CellGene* FruitGenes;
        [NativeDisableUnsafePtrRestriction] public GrazeRequest* Grazes;
        [NativeDisableUnsafePtrRestriction] public GrazeResult*  GrazeResults;
        [NativeDisableUnsafePtrRestriction] public float* DeathSoil;
        [NativeDisableUnsafePtrRestriction] public int*   Counters;
        [NativeDisableUnsafePtrRestriction] public float* Sums;
        [NativeDisableUnsafePtrRestriction] public float* FieldA;
        [NativeDisableUnsafePtrRestriction] public float* FieldB;

        public long Key;
        public int  Capacity;
        public int  FruitCapacity;
        public int  FieldSide;
        public int  FieldShift;

        // Per tick.
        public float SoilBudget;
        public uint  Seed;
        public int   SeedCount;
        public int   GrazeCount;
        public uint  KillMask;
        // 0: FieldA is Current. The job toggles it after the step; the system applies it to ChemistryField in CompletePending.
        public byte  Flip;
        public byte  ComputeMass;
        public byte  Uniform;
    }

    // One job for every chunk: cell tick, then reactions, diffusion and exchange through the slot's own double buffer.
    [BurstCompile(FloatMode = FloatMode.Fast)]
    public unsafe struct BiosphereStepJob : IJobParallelFor
    {
        public ChemistryView Chem;
        public BiosphereParams P;
        public float Dt;
        [ReadOnly] public NativeArray<CellGene> Founder;
        [ReadOnly] public NativeArray<int> FounderPrograms;
        [ReadOnly] public NativeArray<GeneInstruction> Programs;
        [NativeDisableParallelForRestriction] public NativeArray<ChunkSlot> Slots;

        public void Execute(int index)
        {
            ref ChunkSlot slot = ref UnsafeUtility.ArrayElementAsRef<ChunkSlot>(Slots.GetUnsafePtr(), index);
            int species = Founder.Length / CellProgram.GenomeSize;

            CellTickJob.Bind(in slot, in Chem, in P, (CellGene*)Founder.GetUnsafeReadOnlyPtr(), species, Dt,
                (int*)FounderPrograms.GetUnsafeReadOnlyPtr(), (GeneInstruction*)Programs.GetUnsafeReadOnlyPtr()).Execute();

            bool flip = slot.Flip != 0;
            float* current = flip ? slot.FieldB : slot.FieldA;
            float* spare   = flip ? slot.FieldA : slot.FieldB;
            if (slot.Uniform != 0)
                ChemistryKernels.StepUniform(in Chem, current, spare, Dt, P.ReactionMinExtent);
            else
            {
                bool emptied = slot.Counters[CellTally.Count] == 0 && (slot.Counters[CellTally.Deaths] != 0 || slot.SeedCount != 0);
                if (ChemistryKernels.Step(in Chem, current, spare, slot.FieldSide, Dt, P.ReactionMinExtent, true, emptied))
                    slot.Uniform = 1;
            }
            slot.Flip = (byte)(flip ? 0 : 1);
        }

        public static JobHandle ScheduleAll(NativeArray<ChunkSlot> slots, int count, in ChemistryView chem, in BiosphereParams p,
            NativeArray<CellGene> founder, CellPrograms programs, float dt, JobHandle dependency)
            => new BiosphereStepJob
            {
                Chem = chem, P = p, Dt = dt, Founder = founder, Slots = slots,
                FounderPrograms = programs.Founders, Programs = programs.Code
            }.Schedule(count, 1, dependency);
    }
}
