using Unity.Mathematics;

namespace TheRavine.EntitySystem.Biosphere
{
    public struct SeedRequest
    {
        public int   Pos;
        public int   Species;
        public float Energy;
        // Zero for a founder, otherwise the carried program offset plus one. Refused carried seeds return energy to soil.
        public int   Custom;
    }

    public struct FruitRequest
    {
        public int   Pos;
        public float Energy;
        public int   Species;
        // Toxin dose the producing cell held when the fruit was made: the sum of its content weighted by substance toxicity.
        public float Toxin;
    }

    public static class CellTally
    {
        public const int Count = 0;
        public const int Births = 1;
        public const int Deaths = 2;
        public const int Fruits = 3;
        public const int Seeded = 4;
        public const int SpeciesBase = 8;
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
        public const int SumLength = 14;
    }

    // The cell tick of one chunk, run by BiosphereStepJob over a ChunkSlot. Plain struct over the slot's raw pointers.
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
        public uint  Seed;
        public int   FieldSide;
        public int   FieldShift;
        public int   SeedCount;
        public int   GrazeCount;
        public int   SpeciesCount;
        public uint  KillMask;
        public int   Capacity;
        public int   FruitCapacity;
        public bool  ComputeMass;
        public bool  Uniform;

        public float* Field;
        public int*   Pos;
        public float* Energy;
        public float* Timer;
        public float* FruitTimer;
        public int*   Type;
        public int*   Species;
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
        public GrazeRequest* Grazes;
        public GrazeResult*  GrazeResults;
        public float* DeathSoil;
        public int*   Counters;
        public float* Sums;

        public static CellTickJob Bind(in ChunkSlot slot, in ChemistryView chem, in BiosphereParams p, CellGene* founder, int speciesCount, float dt,
            int* founderPrograms, GeneInstruction* programs)
        {
            bool flip = slot.Flip != 0;
            return new CellTickJob
            {
                Chem = chem, P = p, Dt = dt,
                SoilBudget = slot.SoilBudget, Seed = slot.Seed,
                FieldSide = slot.FieldSide, FieldShift = slot.FieldShift,
                SeedCount = slot.SeedCount, GrazeCount = slot.GrazeCount, SpeciesCount = speciesCount, KillMask = slot.KillMask,
                Capacity = slot.Capacity, FruitCapacity = slot.FruitCapacity,
                ComputeMass = slot.ComputeMass != 0, Uniform = slot.Uniform != 0,
                Field = flip ? slot.FieldB : slot.FieldA,
                Pos = slot.Pos, Energy = slot.Energy, Timer = slot.Timer, FruitTimer = slot.FruitTimer,
                Type = slot.Type, Species = slot.Species, Content = slot.Content,
                ProgramOffsets = slot.ProgramOffsets, Parameters = slot.Parameters, Programs = programs, FounderPrograms = founderPrograms,
                Occupancy = slot.Occupancy, Land = slot.Land, Seeds = slot.Seeds, Founder = founder,
                SeedGenes = slot.SeedGenes, FruitGenes = slot.FruitGenes,
                Fruit = slot.Fruit, Grazes = slot.Grazes, GrazeResults = slot.GrazeResults, DeathSoil = slot.DeathSoil, Counters = slot.Counters, Sums = slot.Sums
            };
        }

        private void ResetTick()
        {
            if (DeathSoil != null && Sums[CellTally.Death] > 0f)
                for (int i = 0; i < TheRavine.Generator.SoilGrid.Cells; i++) DeathSoil[i] = 0f;

            Counters[CellTally.Births] = 0;
            Counters[CellTally.Deaths] = 0;
            Counters[CellTally.Fruits] = 0;
            Counters[CellTally.Seeded] = 0;
            for (int i = 0; i < CellTally.Energy; i++) Sums[i] = 0f;
            Sums[CellTally.Rejected] = 0f;
            Sums[CellTally.Grazed] = 0f;
        }

        public void Execute()
        {
            ResetTick();
            var rng = new Random(Seed | 1u);
            ApplyKills();
            ApplySeeds();
            ApplyGrazes();

            float soil = SoilBudget;
            int i = 0;
            while (i < Counters[CellTally.Count])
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
                    if (req.Custom != 0) Sums[CellTally.Rejected] += req.Energy;
                    continue;
                }

                Pos[c] = req.Pos;
                Energy[c] = req.Energy;
                Timer[c] = 0f;
                FruitTimer[c] = 0f;
                int species = (uint)req.Species < (uint)SpeciesCount ? req.Species : 0;
                Type[c] = 0;
                Species[c] = species;
                ProgramOffsets[c] = req.Custom != 0 ? req.Custom - 1 : FounderPrograms[species];
                CellGene* source = req.Custom != 0 ? SeedGenes + k * genome : Founder + species * genome;
                for (int g = 0; g < genome; g++) Parameters[c * genome + g] = new GeneParameters(source[g]);
                for (int s = 0; s < Chem.Substances; s++) Content[c * Chem.Substances + s] = 0f;
                Occupancy[req.Pos] = (short)(c + 1);
                Counters[CellTally.Count] = c + 1;
                Counters[CellTally.Seeded]++;
                Sums[CellTally.Seed] += req.Energy;
            }
        }

        // Critters on living cells take a share of the cell's energy and of each substance in it. The substances go back to the
        // field where the cell stands (the grazer excretes them at once), so element mass stays in the chunk; the energy leaves
        // with the result and the critter system books who gets it. A cell at zero energy dies in its own step.
        private void ApplyGrazes()
        {
            if (GrazeCount == 0) return;
            int S = Chem.Substances;
            float fraction = P.GrazeFraction;
            for (int k = 0; k < GrazeCount; k++)
            {
                GrazeRequest req = Grazes[k];
                var result = new GrazeResult { Critter = req.Critter, Pos = req.Pos };
                int c = (uint)req.Pos < (uint)ChunkCells ? Occupancy[req.Pos] - 1 : -1;
                if (c >= 0 && c < Counters[CellTally.Count])
                {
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

            var sense = default(CellSense);
            for (int m = 0; m < Chem.Morphogens; m++) sense.Morphogen[m] = Field[fo + S + m];
            sense.Energy = Energy[i] / P.EnergyMax;
            sense.Timer = Timer[i];

            GeneInstruction* program = Programs + ProgramOffsets[i];
            GeneParameters* values = Parameters + i * CellProgram.GenomeSize;
            CellDecision d = CellProgram.Step(program, values, in sense, Chem.Morphogens, Chem.Types.Length);
            Type[i] = d.Type;
            CellTypeDef td = Chem.Types[d.Type];

            float uptake = math.saturate(P.UptakeRate * td.UptakeMul * Dt);
            for (int s = 0; s < S; s++)
            {
                float avail = Field[fo + s];
                float room = math.max(P.ContentCapacity - Content[co + s], 0f);
                float take = math.min(avail * uptake, room);
                Field[fo + s] = avail - take;
                Content[co + s] += take;
            }

            float gain = ChemistryMath.React(Chem.Intracellular, Content, co, Dt, P.ReactionMinExtent);
            Sums[CellTally.Yield] += Credit(i, gain);

            float intake = math.min(math.min(P.SoilUptake * td.UptakeMul * Dt, soil), math.max(P.EnergyMax - Energy[i], 0f));
            if (intake > 0f)
            {
                Energy[i] += intake;
                soil -= intake;
                Sums[CellTally.Soil] += intake;
            }

            float paid = math.min(Energy[i], P.BasalDrain * td.DrainMul * Dt);
            Energy[i] -= paid;
            Sums[CellTally.Basal] += paid;
            if (!(Energy[i] > 0f))
            {
                Remove(i, fo);
                return false;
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
                if (FruitTimer[i] >= td.FruitInterval && Energy[i] >= td.FruitEnergy && fruits < FruitCapacity)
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
                Remove(i, fo);
                return false;
            }

            if (d.Divide && Energy[i] >= P.DivideEnergy && Counters[CellTally.Count] < Capacity && TryFindFree(p, ref rng, out int free))
                Divide(i, free, ref rng);

            return true;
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

        private bool TryFindFree(int p, ref Random rng, out int free)
        {
            int lz = p >> ChunkShift;
            int lx = p & (ChunkSide - 1);
            int start = rng.NextInt(8);
            for (int k = 0; k < 8; k++)
            {
                int dir = (start + k) & 7;
                int idx = dir < 4 ? dir : dir + 1;
                int x = lx + idx % 3 - 1;
                int z = lz + idx / 3 - 1;
                if ((uint)x >= (uint)ChunkSide || (uint)z >= (uint)ChunkSide) continue;

                int cell = z * ChunkSide + x;
                if (Land[cell] == 0 || Occupancy[cell] != 0) continue;
                free = cell;
                return true;
            }
            free = 0;
            return false;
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
            Energy[c] = share;

            Pos[c] = free;
            Occupancy[free] = (short)(c + 1);
            Timer[i] = 0f;
            Timer[c] = 0f;
            FruitTimer[c] = 0f;
            Type[c] = Type[i];
            Species[c] = Species[i];
            ProgramOffsets[c] = ProgramOffsets[i];

            for (int s = 0; s < S; s++)
            {
                float h = Content[i * S + s] * P.DivideChildShare;
                Content[i * S + s] -= h;
                Content[c * S + s] = h;
            }

            for (int g = 0; g < genome; g++)
            {
                GeneParameters gene = Parameters[i * genome + g];
                if (rng.NextFloat() < P.MutationChance)
                {
                    gene.threshold += (math.abs(gene.threshold) + P.MutationSigma) * rng.NextFloat(-1f, 1f) * P.MutationSigma;
                    gene.rate = math.max(0f, gene.rate * (1f + rng.NextFloat(-1f, 1f) * P.MutationSigma));
                }
                Parameters[c * genome + g] = gene;
            }

            Counters[CellTally.Count] = c + 1;
            Counters[CellTally.Births]++;
        }

        private void Remove(int i, int fo)
        {
            int S = Chem.Substances;
            int genome = CellProgram.GenomeSize;

            for (int s = 0; s < S; s++) Field[fo + s] += Content[i * S + s];
            float died = math.max(Energy[i], 0f);
            Sums[CellTally.Death] += died;
            if (died > 0f && DeathSoil != null) DeathSoil[TheRavine.Generator.SoilGrid.OfCellIndex(Pos[i])] += died;
            Occupancy[Pos[i]] = 0;

            int last = Counters[CellTally.Count] - 1;
            if (i != last)
            {
                Pos[i] = Pos[last];
                Energy[i] = Energy[last];
                Timer[i] = Timer[last];
                FruitTimer[i] = FruitTimer[last];
                Type[i] = Type[last];
                Species[i] = Species[last];
                ProgramOffsets[i] = ProgramOffsets[last];
                for (int g = 0; g < genome; g++) Parameters[i * genome + g] = Parameters[last * genome + g];
                for (int s = 0; s < S; s++) Content[i * S + s] = Content[last * S + s];
                Occupancy[Pos[i]] = (short)(i + 1);
            }

            Counters[CellTally.Count] = last;
            Counters[CellTally.Deaths]++;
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
                    energy += Energy[i];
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
                    energy += Energy[i];
                }

                for (int e = 0; e < 4; e++) Sums[CellTally.Mass + e] = 0f;
            }

            Sums[CellTally.Energy] = energy;
        }
    }
}
