using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace TheRavine.EntitySystem.Biosphere
{
    // One chunk's memory as raw pointers plus the scalars of the current tick. BiosphereStepJob reads and writes only its own slot.
    // The pointers are the chunk's persistent NativeArrays: they do not move while the chunk lives, so a slot is rewritten only
    // when the chunk set changes. The per-tick scalars are rewritten by BiosphereSystem before each schedule.
    public unsafe struct ChunkSlot
    {
        [NativeDisableUnsafePtrRestriction] public int*   Pos;
        [NativeDisableUnsafePtrRestriction] public float* Energy;
        [NativeDisableUnsafePtrRestriction] public float* Timer;
        [NativeDisableUnsafePtrRestriction] public float* FruitTimer;
        [NativeDisableUnsafePtrRestriction] public int*   Type;
        [NativeDisableUnsafePtrRestriction] public int*   Species;
        [NativeDisableUnsafePtrRestriction] public CellGene* Genes;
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
    }

    // One job for every chunk: cell tick, then reactions, diffusion and exchange through the slot's own double buffer.
    [BurstCompile(FloatMode = FloatMode.Fast)]
    public unsafe struct BiosphereStepJob : IJobParallelFor
    {
        public ChemistryView Chem;
        public BiosphereParams P;
        public float Dt;
        [ReadOnly] public NativeArray<CellGene> Founder;
        [NativeDisableParallelForRestriction] public NativeArray<ChunkSlot> Slots;

        public void Execute(int index)
        {
            ref ChunkSlot slot = ref UnsafeUtility.ArrayElementAsRef<ChunkSlot>(Slots.GetUnsafePtr(), index);
            int species = Founder.Length / CellProgram.GenomeSize;

            CellTickJob.Bind(in slot, in Chem, in P, (CellGene*)Founder.GetUnsafeReadOnlyPtr(), species, Dt).Execute();

            bool flip = slot.Flip != 0;
            float* current = flip ? slot.FieldB : slot.FieldA;
            float* spare   = flip ? slot.FieldA : slot.FieldB;
            ChemistryKernels.Step(in Chem, current, spare, slot.FieldSide, Dt, P.ReactionMinExtent, true);
            slot.Flip = (byte)(flip ? 0 : 1);
        }

        public static JobHandle ScheduleAll(NativeArray<ChunkSlot> slots, int count, in ChemistryView chem, in BiosphereParams p,
            NativeArray<CellGene> founder, float dt, JobHandle dependency)
            => new BiosphereStepJob { Chem = chem, P = p, Dt = dt, Founder = founder, Slots = slots }.Schedule(count, 1, dependency);
    }
}
