using Unity.Mathematics;

namespace TheRavine.EntitySystem.Biosphere
{
    public struct SeedRequest
    {
        public uint Lineage;
        public int Generation;
        public int   Pos;
        public int   Species;
        public float Energy;
        public int   Custom;
        public byte Reseed;
        // 1: a cell that crossed a chunk border or a spore; a refusal is booked as an emigrant return.
        public int   Emigrant;
    }

    // A child that leaves the chunk: Pos is the parent's cell, Dx and Dz the offset in cells. Dist above 0 marks a spore,
    // whose direction BiosphereSystem draws when it hands the child on.
    public struct EmigrantRequest
    {
        public uint Lineage;
        public int Generation;
        public int   Pos;
        public int   Dx;
        public int   Dz;
        public int   Species;
        public float Energy;
        public float Dist;
    }

    public struct FruitRequest
    {
        public int   Pos;
        public float Energy;
        public int   Species;
        public float Toxin;
    }

    // The low byte is the strength, the rest the adhesin.
    public static class CellBond
    {
        private const int Strength = 255;

        public static int Pack(float strength, int adhesin)
        {
            int s = (int)math.round(math.saturate(strength) * Strength);
            return s == 0 ? 0 : (adhesin & 0xFFFF) << 8 | s;
        }

        // A bond takes both sides and holds as well as the weaker one.
        public static float Between(int a, int b)
            => a != 0 && b != 0 && a >> 8 == b >> 8 ? math.min(a & Strength, b & Strength) / (float)Strength : 0f;
    }

    public static class CellTally
    {
        public const int Count = 0;
        public const int Births = 1;
        public const int Deaths = 2;
        public const int Fruits = 3;
        public const int Seeded = 4;
        public const int Emigrants = 5;
        public const int Spores = 6;
        public const int EmigrantRefused = 7;
        public const int Starved = 8;
        public const int Failed = 9;
        public const int Founded = 10;
        public const int Apoptosis = 11;
        public const int SpeciesBase = 12;
        public const int CounterLength = SpeciesBase + CellProgram.MaxSpecies;

        public const int Soil = 0;
        public const int Yield = 1;
        public const int Basal = 2;
        public const int Division = 3;
        public const int FruitCost = 4;
        public const int Death = 5;
        public const int Seed = 6;
        public const int Energy = 7;
        public const int Mass = 8;
        public const int Rejected = 12;
        public const int Grazed = 13;
        public const int Emigrated = 14;
        public const int EmigrantReturn = 15;
        public const int Reseed = 16;
        public const int Detritus = 17;
        public const int SumLength = 18;
    }

    public unsafe struct CellTickJob
    {
        public const int ChunkSide  = TheRavine.Generator.MapGenerator.TerrainSide;
        public const int ChunkShift = 6;
        public const int ChunkCells = ChunkSide * ChunkSide;
        private const int ChunkCheck = 1 / (ChunkSide == 1 << ChunkShift ? 1 : 0);

        public ChemistryView Chem;
        public BiosphereParams P;
        public float Dt;
        public float SoilBudget;
        public float Moisture;
        public float Season;
        public float MutationMul;
        public uint  Seed;
        public int   FieldSide;
        public int   FieldShift;
        public int   SeedCount;
        public int   GrazeCount;
        public int   SpeciesCount;
        public uint  KillMask;
        public int   Capacity;
        public int   FruitCapacity;
        public int   EmigrantCapacity;
        public int   SporeCapacity;
        public int   OutboxCapacity;
        public bool  ComputeMass;
        public bool  Uniform;
        public bool  HasSoil;

        public float* Field;
        public int*   Pos;
        public float* Energy;
        public float* Timer;
        public float* FruitTimer;
        public int*   Type;
        public int*   Species;
        public int*   Bond;
        public GeneInstruction* Programs;
        public int* FounderPrograms;
        public int* ProgramOffsets;
        public GeneParameters* Parameters;
        public float* Content;
        public short* Occupancy;
        public byte*  Land;
        public SeedRequest* Seeds;
        public CellGene* Founder;
        public CellGene* SeedGenes;
        public CellGene* FruitGenes;
        public FruitRequest* Fruit;
        public EmigrantRequest* Emigrants;
        public CellGene* EmigrantGenes;
        public GrazeRequest* Grazes;
        public GrazeResult*  GrazeResults;
        public float* DeathSoil;
        public float* Humus;
        public float* Compaction;
        public byte*  Burning;
        public int*   Counters;
        public float* Sums;

        public static CellTickJob Bind(in ChunkSlot slot, in ChemistryView chem, in BiosphereParams p, CellGene* founder, int speciesCount, float dt,
            int* founderPrograms, GeneInstruction* programs)
        {
            bool flip = slot.Flip != 0;
            return new CellTickJob
            {
                Chem = chem, P = p, Dt = dt,
                SoilBudget = slot.SoilBudget, Moisture = slot.Moisture, Season = slot.Season, MutationMul = slot.MutationMul > 0f ? slot.MutationMul : 1f, Seed = slot.Seed,
                FieldSide = slot.FieldSide, FieldShift = slot.FieldShift,
                SeedCount = slot.SeedCount, GrazeCount = slot.GrazeCount, SpeciesCount = speciesCount, KillMask = slot.KillMask,
                Capacity = slot.Capacity, FruitCapacity = math.min(math.max(p.FruitPerChunkTick, 1) * slot.Ticks, slot.FruitCapacity),
                // The outbox is bounded by the rules (per tick, so a step over several ticks holds more) and by the array made at chunk creation;
                // spores and border divisions count separately.
                EmigrantCapacity = math.min(p.EmigrantsPerChunkTick * slot.Ticks, slot.EmigrantCapacity),
                SporeCapacity = math.min(p.SporesPerChunkTick * slot.Ticks, slot.EmigrantCapacity),
                OutboxCapacity = slot.EmigrantCapacity,
                ComputeMass = slot.ComputeMass != 0, Uniform = slot.Uniform != 0, HasSoil = slot.HasSoil != 0,
                _snapshot = flip ? slot.FieldA : slot.FieldB,
                Field = flip ? slot.FieldB : slot.FieldA,
                Structure = slot.Structure,
                Detritus = slot.Detritus,
                Lineage = slot.Lineage,
                Generation = slot.Generation,
                Pos = slot.Pos, Energy = slot.Energy, Timer = slot.Timer, FruitTimer = slot.FruitTimer,
                Type = slot.Type, Species = slot.Species, Bond = slot.Bond, Content = slot.Content,
                ProgramOffsets = slot.ProgramOffsets, Parameters = slot.Parameters, Programs = programs, FounderPrograms = founderPrograms,
                Occupancy = slot.Occupancy, Land = slot.Land, Seeds = slot.Seeds, Founder = founder,
                SeedGenes = slot.SeedGenes, FruitGenes = slot.FruitGenes,
                Fruit = slot.Fruit, Emigrants = slot.Emigrants, EmigrantGenes = slot.EmigrantGenes, Grazes = slot.Grazes, GrazeResults = slot.GrazeResults,
                DeathSoil = slot.DeathSoil, Humus = slot.Humus, Compaction = slot.Compaction, Burning = slot.Burning, Counters = slot.Counters, Sums = slot.Sums
            };
        }

        private void ResetTick()
        {
            if (DeathSoil != null && Sums[CellTally.Death] > 0f)
                for (int i = 0; i < TheRavine.Generator.SoilGrid.Cells; i++) DeathSoil[i] = 0f;

            Counters[CellTally.Births] = 0;
            Counters[CellTally.Apoptosis] = 0;
            Counters[CellTally.Founded] = 0;
            Counters[CellTally.Starved] = 0;
            Counters[CellTally.Failed] = 0;
            Counters[CellTally.Deaths] = 0;
            Counters[CellTally.Fruits] = 0;
            Counters[CellTally.Seeded] = 0;
            Counters[CellTally.Emigrants] = 0;
            Counters[CellTally.Spores] = 0;
            Counters[CellTally.EmigrantRefused] = 0;
            for (int i = 0; i < CellTally.Energy; i++) Sums[i] = 0f;
            Sums[CellTally.Reseed] = 0f;
            Sums[CellTally.Rejected] = 0f;
            Sums[CellTally.Grazed] = 0f;
            Sums[CellTally.Emigrated] = 0f;
            Sums[CellTally.EmigrantReturn] = 0f;
        }

        public float* Structure;
        public float* Detritus;
        public uint* Lineage;
        public int* Generation;
        private float* _snapshot;
        private float* _detritusBefore;
        private int* _occupants;
        private int _existing;

        public void Execute()
        {
            ResetTick();
            var rng = new Random(Seed | 1u);
            ApplyKills();
            ApplySeeds();
            ApplyGrazes();

            float soil = SoilBudget;
            _existing = Counters[CellTally.Count];
            if (P.Selection && _existing > 0)
            {
                // Capture occupied positions before swap-back removals and divisions. Rotate the first
                // position every tick. Array order cannot affect either traversal or the random stream.
                ulong* rows = stackalloc ulong[ChunkSide];
                for (int z = 0; z < ChunkSide; z++) rows[z] = 0;
                int patches = FieldSide * FieldSide;
                int* counts = stackalloc int[patches];
                float* detritus = stackalloc float[patches];
                _detritusBefore = detritus;
                for (int j = 0; j < patches; j++) detritus[j] = Detritus[j];
                _occupants = counts;
                for (int j = 0; j < patches; j++) counts[j] = 0;
                for (int j = 0; j < patches * Chem.Channels; j++) _snapshot[j] = Field[j];
                for (int j = 0; j < _existing; j++)
                {
                    int pos = Pos[j];
                    rows[pos >> ChunkShift] |= 1UL << (pos & (ChunkSide - 1));
                    counts[Patch(pos)]++;
                }
                int* positions = stackalloc int[_existing];
                int n = 0;
                for (int z = 0; z < ChunkSide; z++)
                    for (ulong bits = rows[z]; bits != 0; bits &= bits - 1)
                        positions[n++] = (z << ChunkShift) + math.tzcnt(bits);
                int start = rng.NextInt(n);
                for (int j = 0; j < n; j++)
                    Step(Occupancy[positions[(start + j) % n]] - 1, ref soil, ref rng);
                Finish();
                return;
            }
            int i = 0;
            while (i < _existing)
            {
                if (Step(i, ref soil, ref rng)) i++;
            }

            Finish();
        }

        private void ApplyKills()
        {
            if (KillMask == 0u) return;

            int i = 0;
            while (i < Counters[CellTally.Count])
            {
                if (((KillMask >> Species[i]) & 1u) == 0u)
                {
                    i++;
                    continue;
                }
                Remove(i, FieldOffsetOf(Pos[i]));
            }
        }

        private int Patch(int pos)
            => ((pos >> ChunkShift) >> FieldShift) * FieldSide + ((pos & (ChunkSide - 1)) >> FieldShift);

        private int FieldOffsetOf(int p)
            => (((p >> ChunkShift) >> FieldShift) * FieldSide + ((p & (ChunkSide - 1)) >> FieldShift)) * Chem.Channels;

        private void ApplySeeds()
        {
            int genome = CellProgram.GenomeSize;
            int capacity = Capacity;
            for (int k = 0; k < SeedCount; k++)
            {
                int c = Counters[CellTally.Count];
                SeedRequest req = Seeds[k];
                if (c >= capacity || (uint)req.Pos >= (uint)ChunkCells || Land[req.Pos] == 0 || Occupancy[req.Pos] != 0)
                {
                    if (req.Emigrant != 0)
                    {
                        Sums[CellTally.EmigrantReturn] += req.Energy;
                        Counters[CellTally.EmigrantRefused]++;
                    }
                    else if (req.Custom != 0) Sums[CellTally.Rejected] += req.Energy;
                    continue;
                }

                Pos[c] = req.Pos;
                Lineage[c] = req.Lineage != 0 ? req.Lineage : math.hash(new uint2(Seed, (uint)req.Pos)) | 1u;
                Generation[c] = req.Generation;
                Structure[c] = P.Selection ? req.Energy * P.StructureShare : 0f;
                Energy[c] = req.Energy - Structure[c];
                Timer[c] = 0f;
                FruitTimer[c] = 0f;
                int species = (uint)req.Species < (uint)SpeciesCount ? req.Species : 0;
                Type[c] = 0;
                Species[c] = species;
                Bond[c] = 0;
                ProgramOffsets[c] = req.Custom != 0 ? req.Custom - 1 : FounderPrograms[species];
                CellGene* source = req.Custom != 0 ? SeedGenes + k * genome : Founder + species * genome;
                for (int g = 0; g < genome; g++) Parameters[c * genome + g] = new GeneParameters(source[g]);
                for (int s = 0; s < Chem.Substances; s++) Content[c * Chem.Substances + s] = 0f;
                Occupancy[req.Pos] = (short)(c + 1);
                Counters[CellTally.Count] = c + 1;
                if (req.Reseed != 0) Sums[CellTally.Reseed] += req.Energy;
                else if (req.Custom == 0) Counters[CellTally.Founded]++;
                Counters[CellTally.Seeded]++;
                Sums[CellTally.Seed] += req.Energy;
            }
        }

        // Substances go back to the field where the cell stands, so element mass stays in the chunk.
        // The energy leaves with the result; a cell at zero energy dies in its own step.
        private void ApplyGrazes()
        {
            if (GrazeCount == 0) return;
            int S = Chem.Substances;
            for (int k = 0; k < GrazeCount; k++)
            {
                GrazeRequest req = Grazes[k];
                var result = new GrazeResult { Critter = req.Critter, Pos = req.Pos };
                int c = (uint)req.Pos < (uint)ChunkCells ? Occupancy[req.Pos] - 1 : -1;
                if (c >= 0 && c < Counters[CellTally.Count])
                {
                    float fraction = P.GrazeFraction * (1f - P.BondGuard * BondedShare(c));
                    float taken = math.max(Energy[c], 0f) * fraction;
                    Energy[c] -= taken;
                    Sums[CellTally.Grazed] += taken;
                    result.Energy = taken;

                    int fo = FieldOffsetOf(Pos[c]);
                    float dose = 0f;
                    for (int s = 0; s < S; s++)
                    {
                        float eaten = Content[c * S + s] * fraction;
                        Content[c * S + s] -= eaten;
                        Field[fo + s] += eaten;
                        dose += eaten * Chem.Toxicity[s];
                    }
                    result.Dose = dose;
                }
                GrazeResults[k] = result;
            }
        }

        private bool Step(int i, ref float soil, ref Random rng)
        {
            int S = Chem.Substances;
            int channels = Chem.Channels;
            int p = Pos[i];
            int fieldCell = ((p >> ChunkShift) >> FieldShift) * FieldSide + ((p & (ChunkSide - 1)) >> FieldShift);
            int fo = fieldCell * channels;
            int co = i * S;

            Timer[i] += Dt;
            float bonded = ShareWithBonded(i);

            var sense = default(CellSense);
            for (int m = 0; m < Chem.Morphogens; m++) sense.Morphogen[m] = (P.Selection ? _snapshot : Field)[fo + S + m];
            sense.Energy = Energy[i] / P.EnergyMax;
            sense.Timer = Timer[i];
            if (P.Selection) sense.Detritus = _detritusBefore[fieldCell];
            else if (Detritus != null) sense.Detritus = Detritus[fieldCell];
            sense.Bonds = bonded;

            GeneInstruction* program = Programs + ProgramOffsets[i];
            GeneParameters* values = Parameters + i * CellProgram.GenomeSize;
            CellDecision d = CellProgram.Step(program, values, in sense, Chem.Morphogens, Chem.Types.Length);
            Type[i] = d.Type;
            Bond[i] = CellBond.Pack(d.Adhesion, d.Adhesin);
            CellTypeDef td = Chem.Types[d.Type];

            float uptake = math.saturate(P.UptakeRate * td.UptakeMul * Dt);
            for (int s = 0; s < S; s++)
            {
                float avail = Field[fo + s];
                float room = math.max(P.ContentCapacity - Content[co + s], 0f);
                float take = P.Selection
                    ? math.min(avail, math.min(room, _snapshot[fo + s] * math.min(uptake, 1f / _occupants[fieldCell])))
                    : math.min(avail * uptake, room);
                Field[fo + s] = avail - take;
                Content[co + s] += take;
            }

            float gain = ChemistryMath.React(Chem.Intracellular, Content, co, Dt, P.ReactionMinExtent);
            Sums[CellTally.Yield] += Credit(i, gain);

            if (P.Selection)
            {
                float quota = _detritusBefore[fieldCell] * math.min(uptake, 1f / _occupants[fieldCell]);
                float eaten = math.min(Detritus[fieldCell], math.min(quota, math.max(P.EnergyMax - Energy[i], 0f)));
                Detritus[fieldCell] -= eaten;
                Energy[i] += eaten;
            }
            else if (Detritus != null && Detritus[fieldCell] > 0f)
            {
                float eaten = math.min(Detritus[fieldCell], math.min(Detritus[fieldCell] * uptake, math.max(P.EnergyMax - Energy[i], 0f)));
                Detritus[fieldCell] -= eaten;
                Energy[i] += eaten;
            }
            float intake = math.min(math.min(P.SoilUptake * td.UptakeMul * Dt, soil), math.max(P.EnergyMax - Energy[i], 0f));
            if (intake > 0f)
            {
                Energy[i] += intake;
                soil -= intake;
                Sums[CellTally.Soil] += intake;
            }

            int spIdx = Species[i];
            bool hasSpeciesDef = (uint)spIdx < (uint)Chem.Species.Length;
            CellSpeciesDef sd = hasSpeciesDef ? Chem.Species[spIdx] : default;
            float envDrain = 0f;
            if (hasSpeciesDef)
            {
                int soilSub = TheRavine.Generator.SoilGrid.OfCellIndex(p);
                if (HasSoil && sd.MinHumus > 0f && Humus != null && Humus[soilSub] < sd.MinHumus)
                    envDrain += sd.HumusStarveDrain;
                if (sd.CompactionDrain > 0f && Compaction != null)
                    envDrain += sd.CompactionDrain * math.saturate(Compaction[soilSub]);
                if (sd.FireDrain > 0f && Burning != null && Burning[soilSub] != 0)
                    envDrain += sd.FireDrain;
            }

            float paid = math.min(Energy[i], (P.BasalDrain * td.DrainMul * (1f - P.BondDrainSave * bonded) + envDrain + P.AdhesionCost * (d.Adhesion + d.Polarity)) * Dt);
            Energy[i] -= paid;
            Sums[CellTally.Basal] += paid;
            if (!(Energy[i] > 0f))
            {
                Counters[CellTally.Starved]++;
                return Remove(i, fo);
            }

            float excrete = math.saturate(P.ExcretionRate * Dt);
            for (int s = 0; s < S; s++)
            {
                float outflow = Content[co + s] * excrete;
                Content[co + s] -= outflow;
                Field[fo + s] += outflow;
            }

            for (int m = 0; m < Chem.Morphogens; m++)
            {
                float amount = d.Produce[m] * Dt;
                float cost = amount * P.MorphogenCost;
                if (!(amount > 0f) || Energy[i] < cost) continue;
                Energy[i] -= cost;
                Sums[CellTally.Basal] += cost;
                Field[fo + S + m] += amount;
            }

            if (td.FruitEnergy > 0f && td.FruitInterval > 0f)
            {
                FruitTimer[i] += Dt;
                int fruits = Counters[CellTally.Fruits];
                if (FruitTimer[i] >= td.FruitInterval && Energy[i] >= td.FruitEnergy && fruits < FruitCapacity
                    && CanSpeciesFruit(i, in sd, hasSpeciesDef, bonded))
                {
                    Energy[i] -= td.FruitEnergy;
                    Sums[CellTally.FruitCost] += td.FruitEnergy;
                    Fruit[fruits] = new FruitRequest { Pos = p, Energy = td.FruitEnergy, Species = Species[i], Toxin = ContentDose(co) };
                    for (int g = 0; g < CellProgram.GenomeSize; g++)
                        FruitGenes[fruits * CellProgram.GenomeSize + g] = program[g].With(values[g]);
                    Counters[CellTally.Fruits] = fruits + 1;
                    FruitTimer[i] = 0f;
                }
            }

            if (d.Apoptosis)
            {
                Counters[CellTally.Apoptosis]++;
                return Remove(i, fo);
            }

            if (d.Spore > 0f && Energy[i] >= P.SporeEnergy && Counters[CellTally.Spores] < SporeCapacity && Counters[CellTally.Emigrants] < OutboxCapacity)
                Emigrate(i, fo, p, 0, 0, math.max(d.Spore * P.SporeMaxCells, 1f), ref rng);

            int beforeDivision = Counters[CellTally.Count] + Counters[CellTally.Emigrants];
            if (d.Divide && Energy[i] >= P.DivideEnergy && TryFindFree(p, in d, ref rng, out int free, out int dx, out int dz))
            {
                if (free >= 0)
                {
                    if (Counters[CellTally.Count] < Capacity) Divide(i, free, ref rng);
                }
                else if (Counters[CellTally.Emigrants] - Counters[CellTally.Spores] < EmigrantCapacity && Counters[CellTally.Emigrants] < OutboxCapacity)
                    Emigrate(i, fo, p, dx, dz, 0f, ref rng);
            }

            if (d.Divide && beforeDivision == Counters[CellTally.Count] + Counters[CellTally.Emigrants])
                Counters[CellTally.Failed]++;
            return true;
        }

        private bool CanSpeciesFruit(int i, in CellSpeciesDef sd, bool hasSpeciesDef, float bonded)
        {
            if (!hasSpeciesDef) return true;
            if (sd.MinMoisture > 0f && Moisture < sd.MinMoisture) return false;
            if (sd.MinSeason > -1f && Season < sd.MinSeason) return false;
            int bondCount = (int)math.round(bonded * 8f);
            if (sd.MinBondsForFruit > 0 && bondCount < sd.MinBondsForFruit) return false;
            if (sd.FruitPoolThreshold > 0f)
            {
                float pool = Energy[i];
                for (int d = 0; d < 9; d++)
                    if (TryBonded(i, d, out int j, out _)) pool += Energy[j];
                if (pool < sd.FruitPoolThreshold) return false;
            }
            return true;
        }

        private float BondedShare(int i)
        {
            if (Bond[i] == 0) return 0f;
            int bonds = 0;
            for (int d = 0; d < 9; d++)
                if (TryBonded(i, d, out _, out _)) bonds++;
            return bonds * 0.125f;
        }

        // Each pair meets twice a tick, so only the forward half of the neighbours trades; the count takes all eight.
        // A pair moves toward the split its types pull for: energy and substances only change hands.
        private float ShareWithBonded(int i)
        {
            if (Bond[i] == 0) return 0f;
            int S = Chem.Substances;
            int bonds = 0;
            for (int d = 0; d < 9; d++)
            {
                if (!TryBonded(i, d, out int j, out float strength)) continue;
                bonds++;
                float k = math.saturate(P.BondShareRate * strength * Dt);
                if (d < 4 || k <= 0f) continue;

                float pull = Chem.Types[Type[i]].BondPull;
                float target = (Energy[i] + Energy[j]) * pull / (pull + Chem.Types[Type[j]].BondPull);
                float moved = math.clamp(k * (target - Energy[i]), Energy[j] - P.EnergyMax, P.EnergyMax - Energy[i]);
                Energy[i] += moved;
                Energy[j] -= moved;

                for (int s = 0; s < S; s++)
                {
                    float flow = 0.5f * k * (Content[j * S + s] - Content[i * S + s]);
                    Content[i * S + s] += flow;
                    Content[j * S + s] -= flow;
                }
            }
            return bonds * 0.125f;
        }

        // Direction 0..8 of the 3x3 block, 4 being the cell itself. Bonds end at the chunk border: the cells there belong to another job.
        private bool TryBonded(int i, int d, out int j, out float strength)
        {
            j = -1;
            strength = 0f;
            int x = (Pos[i] & (ChunkSide - 1)) + d % 3 - 1;
            int z = (Pos[i] >> ChunkShift) + d / 3 - 1;
            if (d == 4 || (uint)x >= (uint)ChunkSide || (uint)z >= (uint)ChunkSide) return false;
            j = Occupancy[z * ChunkSide + x] - 1;
            if (j < 0) return false;
            strength = CellBond.Between(Bond[i], Bond[j]);
            return strength > 0f;
        }

        private float ContentDose(int co)
        {
            float dose = 0f;
            for (int s = 0; s < Chem.Substances; s++) dose += Content[co + s] * Chem.Toxicity[s];
            return dose;
        }

        private float Credit(int i, float delta)
        {
            float next = math.clamp(Energy[i] + delta, 0f, P.EnergyMax);
            float applied = next - Energy[i];
            Energy[i] = next;
            return applied;
        }

        // A free land cell of the chunk: free >= 0. A neighbour across the border returns free = -1 and its offset: the land
        // and the occupancy there belong to another chunk, so the child leaves through the outbox and the target decides.
        private bool TryFindFree(int p, in CellDecision decision, ref Random rng, out int free, out int dx, out int dz)
        {
            int lz = p >> ChunkShift;
            int lx = p & (ChunkSide - 1);
            bool oriented = decision.Polarity > 0f && rng.NextFloat() < decision.Polarity;
            int start = oriented ? decision.Direction : rng.NextInt(8);
            for (int k = 0; k < (oriented ? 1 : 8); k++)
            {
                int dir = (start + k) & 7;
                int idx = dir < 4 ? dir : dir + 1;
                int ox = idx % 3 - 1;
                int oz = idx / 3 - 1;
                int x = lx + ox;
                int z = lz + oz;
                if ((uint)x >= (uint)ChunkSide || (uint)z >= (uint)ChunkSide)
                {
                    if (EmigrantCapacity <= 0) continue;
                    free = -1;
                    dx = ox;
                    dz = oz;
                    return true;
                }

                int cell = z * ChunkSide + x;
                if (Land[cell] == 0 || Occupancy[cell] != 0) continue;
                free = cell;
                dx = dz = 0;
                return true;
            }
            free = 0;
            dx = dz = 0;
            return false;
        }

        private GeneParameters Mutate(GeneParameters gene, ref Random rng)
        {
            if (rng.NextFloat() < math.saturate(P.MutationChance * MutationMul))
            {
                gene.threshold += (math.abs(gene.threshold) + P.MutationSigma) * rng.NextFloat(-1f, 1f) * P.MutationSigma;
                gene.rate = math.max(0f, gene.rate * (1f + rng.NextFloat(-1f, 1f) * P.MutationSigma));
            }
            return gene;
        }

        // The parent pays what a local division costs and the child share at once; the child leaves with a mutated copy of the genome.
        // Its content share goes back to the field where the parent stands, as a dead cell's content does.
        private void Emigrate(int i, int fo, int p, int dx, int dz, float dist, ref Random rng)
        {
            int S = Chem.Substances;
            int genome = CellProgram.GenomeSize;
            int n = Counters[CellTally.Emigrants];

            float cost = math.min(dist > 0f ? P.SporeCost : P.DivideCost, Energy[i]);
            Energy[i] -= cost;
            Sums[CellTally.Division] += cost;
            float share = Energy[i] * P.DivideChildShare;
            Energy[i] -= share;
            Sums[CellTally.Emigrated] += share;
            Timer[i] = 0f;

            for (int s = 0; s < S; s++)
            {
                float h = Content[i * S + s] * P.DivideChildShare;
                Content[i * S + s] -= h;
                Field[fo + s] += h;
            }

            GeneInstruction* program = Programs + ProgramOffsets[i];
            for (int g = 0; g < genome; g++)
                EmigrantGenes[n * genome + g] = program[g].With(Mutate(Parameters[i * genome + g], ref rng));

            Emigrants[n] = new EmigrantRequest { Lineage = Lineage[i], Generation = Generation[i] + 1, Pos = p, Dx = dx, Dz = dz, Species = Species[i], Energy = share, Dist = dist };
            Counters[CellTally.Emigrants] = n + 1;
            if (dist > 0f) Counters[CellTally.Spores]++;
        }

        private void Divide(int i, int free, ref Random rng)
        {
            int S = Chem.Substances;
            int genome = CellProgram.GenomeSize;
            int c = Counters[CellTally.Count];

            Energy[i] -= P.DivideCost;
            Sums[CellTally.Division] += P.DivideCost;
            float share = Energy[i] * P.DivideChildShare;
            Energy[i] -= share;
            Lineage[c] = Lineage[i];
            Generation[c] = Generation[i] + 1;
            Structure[c] = P.Selection ? share * P.StructureShare : 0f;
            Energy[c] = share - Structure[c];

            Pos[c] = free;
            Occupancy[free] = (short)(c + 1);
            Timer[i] = 0f;
            Timer[c] = 0f;
            FruitTimer[c] = 0f;
            Type[c] = Type[i];
            Species[c] = Species[i];
            Bond[c] = Bond[i];
            ProgramOffsets[c] = ProgramOffsets[i];

            for (int s = 0; s < S; s++)
            {
                float h = Content[i * S + s] * P.DivideChildShare;
                Content[i * S + s] -= h;
                Content[c * S + s] = h;
            }

            for (int g = 0; g < genome; g++)
                Parameters[c * genome + g] = Mutate(Parameters[i * genome + g], ref rng);

            Counters[CellTally.Count] = c + 1;
            Counters[CellTally.Births]++;
        }

        private bool Remove(int i, int fo)
        {
            int S = Chem.Substances;
            int genome = CellProgram.GenomeSize;

            for (int s = 0; s < S; s++) Field[fo + s] += Content[i * S + s];
            float died = math.max(Energy[i], 0f);
            if (P.Selection)
            {
                Detritus[Patch(Pos[i])] += Structure[i] + died;
                died = 0f;
            }
            Sums[CellTally.Death] += died;
            if (died > 0f && DeathSoil != null) DeathSoil[TheRavine.Generator.SoilGrid.OfCellIndex(Pos[i])] += died;
            Occupancy[Pos[i]] = 0;

            int last = Counters[CellTally.Count] - 1;
            if (i != last)
            {
                Lineage[i] = Lineage[last];
                Generation[i] = Generation[last];
                Structure[i] = Structure[last];
                Pos[i] = Pos[last];
                Energy[i] = Energy[last];
                Timer[i] = Timer[last];
                FruitTimer[i] = FruitTimer[last];
                Type[i] = Type[last];
                Species[i] = Species[last];
                Bond[i] = Bond[last];
                ProgramOffsets[i] = ProgramOffsets[last];
                for (int g = 0; g < genome; g++) Parameters[i * genome + g] = Parameters[last * genome + g];
                for (int s = 0; s < S; s++) Content[i * S + s] = Content[last * S + s];
                Occupancy[Pos[i]] = (short)(i + 1);
            }

            Counters[CellTally.Count] = last;
            Counters[CellTally.Deaths]++;
            if (i < _existing)
            {
                if (last < _existing) { _existing = last; return false; }
                return true;
            }
            return false;
        }

        private void Finish()
        {
            int S = Chem.Substances;
            int count = Counters[CellTally.Count];
            float energy = 0f;
            for (int k = 0; k < CellProgram.MaxSpecies; k++) Counters[CellTally.SpeciesBase + k] = 0;

            if (ComputeMass)
            {
                float4 mass = float4.zero;
                for (int i = 0; i < count; i++)
                {
                    Counters[CellTally.SpeciesBase + Species[i]]++;
                    energy += Energy[i] + Structure[i];
                    mass += ChemistryMath.ElementMass(in Chem, Content, i * S);
                }

                int channels = Chem.Channels;
                int cells = FieldSide * FieldSide;
                if (Uniform) mass += ChemistryMath.ElementMass(in Chem, Field, 0) * cells;
                else for (int c = 0; c < cells; c++) mass += ChemistryMath.ElementMass(in Chem, Field, c * channels);

                for (int e = 0; e < 4; e++) Sums[CellTally.Mass + e] = mass[e];
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    Counters[CellTally.SpeciesBase + Species[i]]++;
                    energy += Energy[i] + Structure[i];
                }

                for (int e = 0; e < 4; e++) Sums[CellTally.Mass + e] = 0f;
            }

            float litter = 0f;
            if (Detritus != null)
                for (int j = 0; j < FieldSide * FieldSide; j++) litter += Detritus[j];
            Sums[CellTally.Detritus] = litter;
            Sums[CellTally.Energy] = energy + litter;
        }
    }
}
