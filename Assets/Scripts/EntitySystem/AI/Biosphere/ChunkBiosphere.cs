using System;
using System.IO;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using TheRavine.Generator;

namespace TheRavine.EntitySystem.Biosphere
{
    public sealed class ChunkBiosphere : IDisposable
    {
        public const int SeedCapacity = 128;
        public const int GrazeCapacity = 128;

        public readonly long Key;
        public readonly ChemistryField Field;
        internal BiosphereSystem World;
        private NativeArray<ChunkSlot> _single;
        private JobHandle _singleHandle;
        private bool _singlePending;
        public readonly int Capacity;
        public readonly int FieldShift;
        public NativeArray<int>   Pos;
        public NativeArray<float> Structure;
        public NativeArray<float> Detritus;
        public NativeArray<uint> Lineage;
        public NativeArray<int> Generation;
        public NativeArray<float> Energy;
        public NativeArray<float> Timer;
        public NativeArray<float> FruitTimer;
        public NativeArray<int>   Type;
        public NativeArray<int>   Species;
        // CellBond.Pack of the adhesin and the strength the cell holds since its last step; 0: it bonds with nobody.
        public NativeArray<int>   Bond;
        private readonly CellPrograms _programs;
        private readonly bool _ownsPrograms;
        public NativeArray<int> ProgramOffsets;
        public NativeArray<GeneParameters> Parameters;
        public NativeArray<float> Content;
        public NativeArray<short> Occupancy;
        public NativeArray<byte>  Land;
        public NativeArray<float> Height;
        internal float2 HeightRange = new(float.NaN);
        public AltitudeSoil Soil;
        public NativeArray<SeedRequest> Seeds;
        public NativeArray<FruitRequest> Fruit;
        public NativeArray<CellGene> SeedGenes;
        public NativeArray<CellGene> FruitGenes;
        public NativeArray<EmigrantRequest> Emigrants;
        public NativeArray<CellGene> EmigrantGenes;
        public NativeArray<GrazeRequest> Grazes;
        public NativeArray<GrazeResult> GrazeResults;
        public NativeArray<float> DeathSoil;
        public NativeArray<float> Humus;
        public NativeArray<float> Compaction;
        public NativeArray<byte>  Burning;
        public NativeArray<int>   Counters;
        public NativeArray<float> Sums;
        public float Moisture = 1f;
        public float Season;
        public float MutationMul = 1f;
        public bool HasSoil;
        public bool HadFire;
        public int Stamp;
        public int SeedCount;
        public int GrazeCount;
        public int GrazeDone;
        // Main-thread bitmask snapshot of Occupancy updated in BiosphereSystem.Collect so agents scan cells race-free.
        public readonly ulong[] CellRows = new ulong[CellTickJob.ChunkSide];
        public bool HasCellRows;
        public float ReseedBudget;
        public uint KillMask;
        // Time this chunk has waited since its last step while it is far, and its turn among the far ones.
        public float Owed;
        public int OwedTicks;
        public uint Turn;
        // The last scheduled tick passed without a step: the tallies are those of an earlier one and are already booked.
        public bool Waited;

        public int CellCount   => Counters[CellTally.Count];
        public int Births      => Counters[CellTally.Births];
        public int Deaths      => Counters[CellTally.Deaths];
        public int FruitCount  => Counters[CellTally.Fruits];
        public int EmigrantCount => Counters[CellTally.Emigrants];
        public float EnergyStock => Sums[CellTally.Energy];

        public int SpeciesCells(int species) => Counters[CellTally.SpeciesBase + species];

        public ChunkBiosphere(long key, in BiosphereParams p, in ChemistryView view, CellPrograms programs = null)
        {
            if (p.FieldSide < 1 || p.FieldSide > CellTickJob.ChunkSide || (p.FieldSide & (p.FieldSide - 1)) != 0)
                throw new ArgumentOutOfRangeException(nameof(p), p.FieldSide,
                    $"biosphereFieldSide must be a power of two in [1, {CellTickJob.ChunkSide}]");

            Key        = key;
            Capacity   = p.MaxCellsPerChunk;
            FieldShift = math.tzcnt(CellTickJob.ChunkSide / p.FieldSide);
            Field      = new ChemistryField(p.FieldSide, in view) { Owner = this };

            int reach = math.max(p.FarTicks, 1);
            int substances = view.Substances;
            Pos        = new NativeArray<int>(Capacity, Allocator.Persistent);
            Structure = new NativeArray<float>(Capacity, Allocator.Persistent);
            Detritus = new NativeArray<float>(p.FieldSide * p.FieldSide, Allocator.Persistent);
            Lineage = new NativeArray<uint>(Capacity, Allocator.Persistent);
            Generation = new NativeArray<int>(Capacity, Allocator.Persistent);
            Energy     = new NativeArray<float>(Capacity, Allocator.Persistent);
            Timer      = new NativeArray<float>(Capacity, Allocator.Persistent);
            FruitTimer = new NativeArray<float>(Capacity, Allocator.Persistent);
            Type       = new NativeArray<int>(Capacity, Allocator.Persistent);
            Species    = new NativeArray<int>(Capacity, Allocator.Persistent);
            Bond       = new NativeArray<int>(Capacity, Allocator.Persistent);
            _ownsPrograms = programs == null;
            _programs = programs ?? new CellPrograms();
            ProgramOffsets = new NativeArray<int>(Capacity, Allocator.Persistent);
            Parameters = new NativeArray<GeneParameters>(Capacity * CellProgram.GenomeSize, Allocator.Persistent);
            Content    = new NativeArray<float>(Capacity * substances, Allocator.Persistent);
            Occupancy  = new NativeArray<short>(CellTickJob.ChunkCells, Allocator.Persistent);
            Land       = new NativeArray<byte>(CellTickJob.ChunkCells, Allocator.Persistent);
            Height     = new NativeArray<float>(CellTickJob.ChunkCells, Allocator.Persistent);
            Seeds      = new NativeArray<SeedRequest>(math.max(p.FoundersPerChunk, SeedCapacity), Allocator.Persistent);
            Fruit      = new NativeArray<FruitRequest>(math.max(p.FruitPerChunkTick, 1) * reach, Allocator.Persistent);
            SeedGenes  = new NativeArray<CellGene>(Seeds.Length * CellProgram.GenomeSize, Allocator.Persistent);
            FruitGenes = new NativeArray<CellGene>(Fruit.Length * CellProgram.GenomeSize, Allocator.Persistent);
            Emigrants  = new NativeArray<EmigrantRequest>(math.max(p.EmigrantsPerChunkTick + p.SporesPerChunkTick, 1) * reach, Allocator.Persistent);
            EmigrantGenes = new NativeArray<CellGene>(Emigrants.Length * CellProgram.GenomeSize, Allocator.Persistent);
            Grazes     = new NativeArray<GrazeRequest>(GrazeCapacity, Allocator.Persistent);
            GrazeResults = new NativeArray<GrazeResult>(GrazeCapacity, Allocator.Persistent);
            DeathSoil  = new NativeArray<float>(TheRavine.Generator.SoilGrid.Cells, Allocator.Persistent);
            Humus      = new NativeArray<float>(TheRavine.Generator.SoilGrid.Cells, Allocator.Persistent);
            Compaction = new NativeArray<float>(TheRavine.Generator.SoilGrid.Cells, Allocator.Persistent);
            Burning    = new NativeArray<byte>(TheRavine.Generator.SoilGrid.Cells, Allocator.Persistent);
            Counters   = new NativeArray<int>(CellTally.CounterLength, Allocator.Persistent);
            Sums       = new NativeArray<float>(CellTally.SumLength, Allocator.Persistent);
        }

        public CellGene GeneAt(int cell, int slot)
        {
            CompletePending();
            return _programs.Code[ProgramOffsets[cell] + slot].With(Parameters[cell * CellProgram.GenomeSize + slot]);
        }

        // Cold path. Program offsets belong to a session, so store the expressed genome.
        internal byte[] CaptureCells()
        {
            CompletePending();
            using var stream = new MemoryStream();
            using var w = new BinaryWriter(stream);
            w.Write(Field.Side);
            w.Write(Field.Channels);
            w.Write(Field.Substances);
            w.Write(ReseedBudget);
            w.Write(CellCount);
            var field = Field.Current;
            for (int j = 0; j < field.Length; j++) w.Write(field[j]);
            for (int j = 0; j < Detritus.Length; j++) w.Write(Detritus[j]);
            for (int i = 0; i < CellCount; i++)
            {
                w.Write(Pos[i]); w.Write(Species[i]); w.Write(Type[i]); w.Write(Bond[i]);
                w.Write(Lineage[i]); w.Write(Generation[i]);
                w.Write(Energy[i]); w.Write(Structure[i]); w.Write(Timer[i]); w.Write(FruitTimer[i]);
                for (int j = 0; j < Field.Substances; j++) w.Write(Content[i * Field.Substances + j]);
                for (int g = 0; g < CellProgram.GenomeSize; g++)
                {
                    var gene = GeneAt(i, g);
                    w.Write((byte)gene.sensor); w.Write((byte)gene.compare); w.Write((byte)gene.action);
                    w.Write(gene.arg); w.Write(gene.threshold); w.Write(gene.rate);
                }
            }
            return stream.ToArray();
        }

        private static float ReadAmount(BinaryReader reader, bool signed = false)
        {
            float value = reader.ReadSingle();
            if (!math.isfinite(value) || (!signed && value < 0f)) throw new InvalidDataException("Invalid cell value");
            return value;
        }

        internal void RestoreCells(byte[] data, int species, int types)
        {
            using var stream = new MemoryStream(data, false);
            using var r = new BinaryReader(stream);
            if (r.ReadInt32() != Field.Side || r.ReadInt32() != Field.Channels || r.ReadInt32() != Field.Substances)
                throw new InvalidDataException("Incompatible cell field");
            ReseedBudget = ReadAmount(r);
            int n = r.ReadInt32();
            if ((uint)n > (uint)Capacity) throw new InvalidDataException("Invalid cell count");
            var field = Field.Current;
            for (int j = 0; j < field.Length; j++) field[j] = ReadAmount(r);
            float stock = 0f;
            for (int j = 0; j < Detritus.Length; j++)
            {
                Detritus[j] = ReadAmount(r);
                stock += Detritus[j];
            }
            Sums[CellTally.Detritus] = stock;
            for (int i = 0; i < n; i++)
            {
                int pos = r.ReadInt32(), kind = r.ReadInt32(), type = r.ReadInt32();
                if ((uint)pos >= CellTickJob.ChunkCells || Occupancy[pos] != 0 ||
                    (uint)kind >= (uint)species || (uint)type >= (uint)types)
                    throw new InvalidDataException("Invalid cell");
                Pos[i] = pos; Species[i] = kind; Type[i] = type; Bond[i] = r.ReadInt32();
                Occupancy[pos] = (short)(i + 1);
                Lineage[i] = r.ReadUInt32(); Generation[i] = r.ReadInt32();
                if (Generation[i] < 0) throw new InvalidDataException("Invalid cell generation");
                Energy[i] = ReadAmount(r); Structure[i] = ReadAmount(r);
                Timer[i] = ReadAmount(r); FruitTimer[i] = ReadAmount(r);
                stock += Energy[i] + Structure[i];
                Counters[CellTally.SpeciesBase + kind]++;
                for (int j = 0; j < Field.Substances; j++) Content[i * Field.Substances + j] = ReadAmount(r);
                for (int g = 0; g < CellProgram.GenomeSize; g++)
                {
                    var gene = new CellGene
                    {
                        sensor = (GeneSensor)r.ReadByte(), compare = (GeneCompare)r.ReadByte(), action = (GeneAction)r.ReadByte(),
                        arg = r.ReadInt32(), threshold = ReadAmount(r, true), rate = ReadAmount(r, true)
                    };
                    if ((uint)gene.sensor > (uint)GeneSensor.Detritus || (uint)gene.compare > (uint)GeneCompare.Below ||
                        (uint)gene.action > (uint)GeneAction.Orient) throw new InvalidDataException("Invalid cell instruction");
                    SeedGenes[g] = gene;
                    Parameters[i * CellProgram.GenomeSize + g] = new GeneParameters(gene);
                }
                ProgramOffsets[i] = _programs.Intern(SeedGenes, 0);
            }
            if (!math.isfinite(stock) || stream.Position != stream.Length) throw new InvalidDataException("Invalid cell stock");
            Counters[CellTally.Count] = n;
            Sums[CellTally.Energy] = stock;
            RebuildCellRows();
        }

        public void RebuildCellRows()
        {
            if (CellCount <= 0)
            {
                if (!HasCellRows) return;
                Array.Clear(CellRows, 0, CellRows.Length);
                HasCellRows = false;
                return;
            }
            for (int z = 0; z < CellTickJob.ChunkSide; z++)
            {
                ulong row = 0UL;
                int baseIdx = z << CellTickJob.ChunkShift;
                for (int x = 0; x < CellTickJob.ChunkSide; x++)
                    if (Occupancy[baseIdx + x] > 0) row |= 1UL << x;
                CellRows[z] = row;
            }
            HasCellRows = true;
        }

        public bool QueueSeed(int pos, float energy, int species = 0, bool reseed = false)
        {
            if (SeedCount >= Seeds.Length) return false;
            Seeds[SeedCount++] = new SeedRequest { Pos = pos, Species = species, Energy = energy, Reseed = reseed ? (byte)1 : (byte)0 };
            return true;
        }

        public bool QueueCarriedSeed(int pos, float energy, int species, CellGene[] genes, int offset, bool emigrant = false, uint lineage = 0, int generation = 0)
        {
            if (SeedCount >= Seeds.Length) return false;
            CompletePending();
            int k = SeedCount++;
            int start = k * CellProgram.GenomeSize;
            for (int g = 0; g < CellProgram.GenomeSize; g++) SeedGenes[start + g] = genes[offset + g];
            int program = _programs.Intern(SeedGenes, start);
            Seeds[k] = new SeedRequest { Pos = pos, Species = species, Energy = energy, Lineage = lineage, Generation = generation, Custom = program + 1, Emigrant = emigrant ? 1 : 0 };
            return true;
        }

        public bool QueueGraze(int pos, long critter)
        {
            if (GrazeCount >= GrazeCapacity) return false;
            Grazes[GrazeCount++] = new GrazeRequest { Pos = pos, Critter = critter };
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

        public unsafe int3 MeasureBodies()
        {
            CompletePending();
            return CellBodyJob.Measure((int*)Pos.GetUnsafeReadOnlyPtr(), (int*)Bond.GetUnsafeReadOnlyPtr(),
                (short*)Occupancy.GetUnsafeReadOnlyPtr(), CellCount);
        }

        public void FillLand(byte value)
        {
            for (int i = 0; i < Land.Length; i++) Land[i] = value;
        }

        public void FillHumus(float value)
        {
            for (int i = 0; i < Humus.Length; i++) Humus[i] = value;
            HasSoil = true;
        }

        public void FillCompaction(float value)
        {
            for (int i = 0; i < Compaction.Length; i++) Compaction[i] = value;
        }

        public void ClearBurning()
        {
            for (int i = 0; i < Burning.Length; i++) Burning[i] = 0;
            HadFire = false;
        }

        public unsafe void Bind(ref ChunkSlot slot)
        {
            slot.Structure = (float*)Structure.GetUnsafePtr();
            slot.Detritus = (float*)Detritus.GetUnsafePtr();
            slot.Lineage = (uint*)Lineage.GetUnsafePtr();
            slot.Generation = (int*)Generation.GetUnsafePtr();
            slot.Pos        = (int*)Pos.GetUnsafePtr();
            slot.Energy     = (float*)Energy.GetUnsafePtr();
            slot.Timer      = (float*)Timer.GetUnsafePtr();
            slot.FruitTimer = (float*)FruitTimer.GetUnsafePtr();
            slot.Type       = (int*)Type.GetUnsafePtr();
            slot.Species    = (int*)Species.GetUnsafePtr();
            slot.Bond       = (int*)Bond.GetUnsafePtr();
            slot.ProgramOffsets = (int*)ProgramOffsets.GetUnsafePtr();
            slot.Parameters = (GeneParameters*)Parameters.GetUnsafePtr();
            slot.Content    = (float*)Content.GetUnsafePtr();
            slot.Occupancy  = (short*)Occupancy.GetUnsafePtr();
            slot.Land       = (byte*)Land.GetUnsafePtr();
            slot.Seeds      = (SeedRequest*)Seeds.GetUnsafePtr();
            slot.Fruit      = (FruitRequest*)Fruit.GetUnsafePtr();
            slot.SeedGenes  = (CellGene*)SeedGenes.GetUnsafePtr();
            slot.FruitGenes = (CellGene*)FruitGenes.GetUnsafePtr();
            slot.Emigrants  = (EmigrantRequest*)Emigrants.GetUnsafePtr();
            slot.EmigrantGenes = (CellGene*)EmigrantGenes.GetUnsafePtr();
            slot.Grazes     = (GrazeRequest*)Grazes.GetUnsafePtr();
            slot.GrazeResults = (GrazeResult*)GrazeResults.GetUnsafePtr();
            slot.DeathSoil  = (float*)DeathSoil.GetUnsafePtr();
            slot.Humus      = (float*)Humus.GetUnsafePtr();
            slot.Compaction = (float*)Compaction.GetUnsafePtr();
            slot.Burning    = (byte*)Burning.GetUnsafePtr();
            slot.Counters   = (int*)Counters.GetUnsafePtr();
            slot.Sums       = (float*)Sums.GetUnsafePtr();
            slot.FieldA     = null;
            slot.FieldB     = null;
            slot.Key           = Key;
            slot.Capacity      = Capacity;
            slot.FruitCapacity = Fruit.Length;
            slot.EmigrantCapacity = Emigrants.Length;
            slot.FieldSide     = Field.Side;
            slot.FieldShift    = FieldShift;
        }

        // Hands the queued seeds and kills to the slot and clears them here.
        // Call right before the slot is scheduled.
        public void WriteTick(ref ChunkSlot slot, float soilBudget, uint seed, bool computeMass = false)
        {
            slot.Ticks       = OwedTicks + 1;
            slot.Owed        = Owed;
            OwedTicks        = 0;
            Owed             = 0f;
            Waited           = false;
            slot.SoilBudget  = soilBudget;
            slot.Moisture    = Moisture;
            slot.Season      = Season;
            slot.MutationMul = MutationMul > 0f ? MutationMul : 1f;
            slot.HasSoil     = (byte)(HasSoil ? 1 : 0);
            slot.Seed        = seed;
            slot.SeedCount   = SeedCount;
            slot.GrazeCount  = GrazeCount;
            GrazeDone        = GrazeCount;
            GrazeCount       = 0;
            slot.KillMask    = KillMask;
            Field.Prepare(ref slot, SeedCount != 0);
            slot.ComputeMass = (byte)(computeMass ? 1 : 0);
            SeedCount = 0;
            KillMask  = 0u;
        }

        // The queued seeds, grazes and kills stay here for the step that comes later.
        public void Wait(ref ChunkSlot slot, float dt)
        {
            slot.Ticks = 0;
            Owed += dt;
            OwedTicks++;
            Waited = true;
        }

        public JobHandle Schedule(in ChemistryView view, in BiosphereParams p, NativeArray<CellGene> founder,
            float dt, float soilBudget, uint seed, JobHandle dependency, bool computeMass = true)
        {
            CompletePending();
            if (SeedCount != 0)
            {
                if (!Field.HasSpatialBuffers) dependency.Complete();
                if (_ownsPrograms) _programs.BindFounders(founder);
            }
            if (!_single.IsCreated) _single = new NativeArray<ChunkSlot>(1, Allocator.Persistent);
            var slot = default(ChunkSlot);
            Bind(ref slot);
            WriteTick(ref slot, soilBudget, seed, computeMass);
            _single[0] = slot;
            _singleHandle = BiosphereStepJob.ScheduleAll(_single, 1, in view, in p, founder, _programs, dt, dependency);
            _singlePending = true;
            return _singleHandle;
        }

        internal void CompletePending()
        {
            if (World != null && World.IsPending) World.CompletePending();
            if (!_singlePending) return;
            _singleHandle.Complete();
            _singlePending = false;
            Field.Apply(_single[0]);
        }

        public void Dispose()
        {
            CompletePending();
            if (_single.IsCreated) _single.Dispose();
            Field.Dispose();
            if (Structure.IsCreated) Structure.Dispose();
            if (Detritus.IsCreated) Detritus.Dispose();
            if (Lineage.IsCreated) Lineage.Dispose();
            if (Generation.IsCreated) Generation.Dispose();
            if (Pos.IsCreated)        Pos.Dispose();
            if (Energy.IsCreated)     Energy.Dispose();
            if (Timer.IsCreated)      Timer.Dispose();
            if (FruitTimer.IsCreated) FruitTimer.Dispose();
            if (Type.IsCreated)       Type.Dispose();
            if (Species.IsCreated)    Species.Dispose();
            if (Bond.IsCreated)       Bond.Dispose();
            if (ProgramOffsets.IsCreated) ProgramOffsets.Dispose();
            if (Parameters.IsCreated) Parameters.Dispose();
            if (_ownsPrograms) _programs.Dispose();
            if (Content.IsCreated)    Content.Dispose();
            if (Occupancy.IsCreated)  Occupancy.Dispose();
            if (Land.IsCreated)       Land.Dispose();
            if (Height.IsCreated)     Height.Dispose();
            if (Seeds.IsCreated)      Seeds.Dispose();
            if (Fruit.IsCreated)      Fruit.Dispose();
            if (SeedGenes.IsCreated)  SeedGenes.Dispose();
            if (FruitGenes.IsCreated) FruitGenes.Dispose();
            if (Emigrants.IsCreated)  Emigrants.Dispose();
            if (EmigrantGenes.IsCreated) EmigrantGenes.Dispose();
            if (Grazes.IsCreated)     Grazes.Dispose();
            if (GrazeResults.IsCreated) GrazeResults.Dispose();
            if (DeathSoil.IsCreated)  DeathSoil.Dispose();
            if (Humus.IsCreated)      Humus.Dispose();
            if (Compaction.IsCreated) Compaction.Dispose();
            if (Burning.IsCreated)    Burning.Dispose();
            if (Counters.IsCreated)   Counters.Dispose();
            if (Sums.IsCreated)       Sums.Dispose();
        }
    }
}
