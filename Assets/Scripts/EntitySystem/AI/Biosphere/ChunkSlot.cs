using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace TheRavine.EntitySystem.Biosphere
{
    // Raw pointers into one chunk's memory: BiosphereStepJob reads and writes only its own slot.
    public unsafe struct ChunkSlot
    {
        [NativeDisableUnsafePtrRestriction] public float* Structure;
        [NativeDisableUnsafePtrRestriction] public float* Detritus;
        [NativeDisableUnsafePtrRestriction] public uint* Lineage;
        [NativeDisableUnsafePtrRestriction] public int* Generation;
        [NativeDisableUnsafePtrRestriction] public int*   Pos;
        [NativeDisableUnsafePtrRestriction] public float* Energy;
        [NativeDisableUnsafePtrRestriction] public float* Timer;
        [NativeDisableUnsafePtrRestriction] public float* FruitTimer;
        [NativeDisableUnsafePtrRestriction] public int*   Type;
        [NativeDisableUnsafePtrRestriction] public int*   Species;
        [NativeDisableUnsafePtrRestriction] public int*   Bond;
        [NativeDisableUnsafePtrRestriction] public int* ProgramOffsets;
        [NativeDisableUnsafePtrRestriction] public GeneParameters* Parameters;
        [NativeDisableUnsafePtrRestriction] public float* Content;
        [NativeDisableUnsafePtrRestriction] public short* Occupancy;
        [NativeDisableUnsafePtrRestriction] public byte*  Land;
        [NativeDisableUnsafePtrRestriction] public SeedRequest*  Seeds;
        [NativeDisableUnsafePtrRestriction] public FruitRequest* Fruit;
        [NativeDisableUnsafePtrRestriction] public CellGene* SeedGenes;
        [NativeDisableUnsafePtrRestriction] public CellGene* FruitGenes;
        [NativeDisableUnsafePtrRestriction] public EmigrantRequest* Emigrants;
        [NativeDisableUnsafePtrRestriction] public CellGene* EmigrantGenes;
        [NativeDisableUnsafePtrRestriction] public GrazeRequest* Grazes;
        [NativeDisableUnsafePtrRestriction] public GrazeResult*  GrazeResults;
        [NativeDisableUnsafePtrRestriction] public float* DeathSoil;
        [NativeDisableUnsafePtrRestriction] public float* Humus;
        [NativeDisableUnsafePtrRestriction] public float* Compaction;
        [NativeDisableUnsafePtrRestriction] public byte*  Burning;
        [NativeDisableUnsafePtrRestriction] public int*   Counters;
        [NativeDisableUnsafePtrRestriction] public float* Sums;
        [NativeDisableUnsafePtrRestriction] public float* FieldA;
        [NativeDisableUnsafePtrRestriction] public float* FieldB;

        public long Key;
        public int  Capacity;
        public int  FruitCapacity;
        public int  EmigrantCapacity;
        public int  FieldSide;
        public int  FieldShift;

        public float SoilBudget;
        public float Moisture;
        public float Season;
        public float MutationMul;
        public uint  Seed;
        public int   SeedCount;
        public int   GrazeCount;
        public uint  KillMask;
        // The ticks this step covers: 0 while a far chunk waits. Owed is the time of the waited ones, the tick of the job excluded.
        public int   Ticks;
        public float Owed;
        // 0 means FieldA is Current. The job toggles it after the step;
        // the system applies it to ChemistryField in CompletePending.
        public byte  Flip;
        public byte  ComputeMass;
        public byte  Uniform;
        public byte  HasSoil;
    }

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
            if (slot.Ticks == 0) return;
            float lived = Dt + slot.Owed;
            int species = Founder.Length / CellProgram.GenomeSize;

            CellTickJob.Bind(in slot, in Chem, in P, (CellGene*)Founder.GetUnsafeReadOnlyPtr(), species, lived,
                (int*)FounderPrograms.GetUnsafeReadOnlyPtr(), (GeneInstruction*)Programs.GetUnsafeReadOnlyPtr()).Execute();

            bool flip = slot.Flip != 0;
            bool emptied = slot.Counters[CellTally.Count] == 0 && (slot.Counters[CellTally.Deaths] != 0 || slot.SeedCount != 0);
            // The field takes the waited ticks one by one: a single long step would diffuse less and lose stability.
            float dt = lived / slot.Ticks;
            for (int t = 0; t < slot.Ticks; t++)
            {
                float* current = flip ? slot.FieldB : slot.FieldA;
                float* spare   = flip ? slot.FieldA : slot.FieldB;
                if (slot.Uniform != 0)
                    ChemistryKernels.StepUniform(in Chem, current, spare, dt, P.ReactionMinExtent);
                else if (ChemistryKernels.Step(in Chem, current, spare, slot.FieldSide, dt, P.ReactionMinExtent, true, emptied))
                    slot.Uniform = 1;
                flip = !flip;
            }
            slot.Flip = (byte)(flip ? 1 : 0);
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
