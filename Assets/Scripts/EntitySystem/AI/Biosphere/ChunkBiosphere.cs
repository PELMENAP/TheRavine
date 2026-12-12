using System;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Biosphere
{
    public sealed class ChunkBiosphere : IDisposable
    {
        public const int SeedCapacity = 64;

        public readonly long Key;
        public readonly ChemistryField Field;
        public readonly int Capacity;
        public readonly int FieldShift;
        public NativeArray<int>   Pos;
        public NativeArray<float> Energy;
        public NativeArray<float> Timer;
        public NativeArray<float> FruitTimer;
        public NativeArray<int>   Type;
        public NativeArray<int>   Species;
        public NativeArray<CellGene> Genes;
        public NativeArray<float> Content;
        public NativeArray<short> Occupancy;
        public NativeArray<byte>  Land;
        public NativeArray<float> Height;
        public NativeArray<SeedRequest> Seeds;
        public NativeArray<FruitRequest> Fruit;
        public NativeArray<int>   Counters;
        public NativeArray<float> Sums;
        public int Stamp;
        public int SeedCount;
        public float ReseedBudget;
        public uint KillMask;

        public int CellCount   => Counters[CellTally.Count];
        public int Births      => Counters[CellTally.Births];
        public int Deaths      => Counters[CellTally.Deaths];
        public int FruitCount  => Counters[CellTally.Fruits];
        public float EnergyStock => Sums[CellTally.Energy];

        public int SpeciesCells(int species) => Counters[CellTally.SpeciesBase + species];

        public ChunkBiosphere(long key, in BiosphereParams p, in ChemistryView view)
        {
            Key        = key;
            Capacity   = p.MaxCellsPerChunk;
            FieldShift = math.tzcnt(CellTickJob.ChunkSide / p.FieldSide);
            Field      = new ChemistryField(p.FieldSide, in view);

            int substances = view.Substances;
            Pos        = new NativeArray<int>(Capacity, Allocator.Persistent);
            Energy     = new NativeArray<float>(Capacity, Allocator.Persistent);
            Timer      = new NativeArray<float>(Capacity, Allocator.Persistent);
            FruitTimer = new NativeArray<float>(Capacity, Allocator.Persistent);
            Type       = new NativeArray<int>(Capacity, Allocator.Persistent);
            Species    = new NativeArray<int>(Capacity, Allocator.Persistent);
            Genes      = new NativeArray<CellGene>(Capacity * CellProgram.GenomeSize, Allocator.Persistent);
            Content    = new NativeArray<float>(Capacity * substances, Allocator.Persistent);
            Occupancy  = new NativeArray<short>(CellTickJob.ChunkCells, Allocator.Persistent);
            Land       = new NativeArray<byte>(CellTickJob.ChunkCells, Allocator.Persistent);
            Height     = new NativeArray<float>(CellTickJob.ChunkCells, Allocator.Persistent);
            Seeds      = new NativeArray<SeedRequest>(math.max(p.FoundersPerChunk, SeedCapacity), Allocator.Persistent);
            Fruit      = new NativeArray<FruitRequest>(math.max(p.FruitPerChunkTick, 1), Allocator.Persistent);
            Counters   = new NativeArray<int>(CellTally.CounterLength, Allocator.Persistent);
            Sums       = new NativeArray<float>(CellTally.SumLength, Allocator.Persistent);
        }

        public bool QueueSeed(int pos, float energy, int species = 0)
        {
            if (SeedCount >= Seeds.Length) return false;
            Seeds[SeedCount++] = new SeedRequest { Pos = pos, Species = species, Energy = energy };
            return true;
        }

        public bool TryQueueWorld(float wx, float wz, int species, float energy)
        {
            const float chunkWorld = CellTickJob.ChunkSide * TheRavine.Generator.MapGenerator.TerrainScale;
            int lx = (int)math.floor((wx - TheRavine.Extensions.Position2Int.GetX(Key) * chunkWorld) / TheRavine.Generator.MapGenerator.TerrainScale);
            int lz = (int)math.floor((wz - TheRavine.Extensions.Position2Int.GetY(Key) * chunkWorld) / TheRavine.Generator.MapGenerator.TerrainScale);
            if ((uint)lx >= CellTickJob.ChunkSide || (uint)lz >= CellTickJob.ChunkSide) return false;

            int pos = lz * CellTickJob.ChunkSide + lx;
            return Land[pos] != 0 && QueueSeed(pos, energy, species);
        }

        public void FillLand(byte value)
        {
            for (int i = 0; i < Land.Length; i++) Land[i] = value;
        }

        public void ResetTick()
        {
            Counters[CellTally.Births] = 0;
            Counters[CellTally.Deaths] = 0;
            Counters[CellTally.Fruits] = 0;
            Counters[CellTally.Seeded] = 0;
            for (int i = 0; i < CellTally.Energy; i++) Sums[i] = 0f;
        }

        public JobHandle Schedule(in ChemistryView view, in BiosphereParams p, NativeArray<CellGene> founder,
            float dt, float soilBudget, uint seed, JobHandle dependency)
        {
            ResetTick();
            JobHandle h = new CellTickJob
            {
                Chem       = view,
                P          = p,
                Dt         = dt,
                SoilBudget = soilBudget,
                Seed       = seed,
                FieldSide  = Field.Side,
                FieldShift = FieldShift,
                SeedCount  = SeedCount,
                KillMask   = KillMask,
                SpeciesCount = founder.Length / CellProgram.GenomeSize,
                Field      = Field.Current,
                Pos        = Pos,
                Energy     = Energy,
                Timer      = Timer,
                FruitTimer = FruitTimer,
                Type       = Type,
                Species    = Species,
                Genes      = Genes,
                Content    = Content,
                Occupancy  = Occupancy,
                Land       = Land,
                Seeds      = Seeds,
                Founder    = founder,
                Fruit      = Fruit,
                Counters   = Counters,
                Sums       = Sums
            }.Schedule(dependency);
            SeedCount = 0;
            KillMask = 0u;
            return Field.ScheduleStep(in view, dt, p.ReactionMinExtent, true, h);
        }

        public void Dispose()
        {
            Field.Dispose();
            if (Pos.IsCreated)        Pos.Dispose();
            if (Energy.IsCreated)     Energy.Dispose();
            if (Timer.IsCreated)      Timer.Dispose();
            if (FruitTimer.IsCreated) FruitTimer.Dispose();
            if (Type.IsCreated)       Type.Dispose();
            if (Species.IsCreated)    Species.Dispose();
            if (Genes.IsCreated)      Genes.Dispose();
            if (Content.IsCreated)    Content.Dispose();
            if (Occupancy.IsCreated)  Occupancy.Dispose();
            if (Land.IsCreated)       Land.Dispose();
            if (Height.IsCreated)     Height.Dispose();
            if (Seeds.IsCreated)      Seeds.Dispose();
            if (Fruit.IsCreated)      Fruit.Dispose();
            if (Counters.IsCreated)   Counters.Dispose();
            if (Sums.IsCreated)       Sums.Dispose();
        }
    }
}
