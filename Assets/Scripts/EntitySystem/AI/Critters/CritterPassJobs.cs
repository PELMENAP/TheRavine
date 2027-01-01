using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Critters
{
    // The read-only scans of the managed passes. Each runs on the calling thread between two of them and lists
    // the critters the next pass has to visit, in index order.

    [BurstCompile]
    public struct CritterAttackersJob : IJob
    {
        [ReadOnly] public NativeArray<float> Drain;
        [ReadOnly] public NativeArray<byte>  State;
        [ReadOnly] public NativeArray<byte>  Intent;
        public NativeArray<int>   Attackers;
        public NativeArray<int>   AttackerCount;
        public NativeArray<float> Drained;
        public int Count;

        public void Execute()
        {
            float drained = 0f;
            int attackers = 0;
            for (int i = 0; i < Count; i++)
            {
                drained += Drain[i];
                if (State[i] == CritterState.Alive && (Intent[i] & CritterIntent.Attack) != 0) Attackers[attackers++] = i;
            }
            Drained[0] = drained;
            AttackerCount[0] = attackers;
        }
    }

    // What an eater can find where it stands; the managed pass tries only these.
    public static class CritterMeal
    {
        public const byte Food  = 1;
        public const byte Nest  = 2;
        public const byte Cells = 4;
        public const byte Wood  = 8;
        public const byte Stone = 16;
    }

    // Who eats this tick: alive, asking to, due for a search, with room in the body and something of its diet in the 3x3 cells around it.
    // The genes are read here once. A chunk the world does not hold counts as full: the managed search then decides.
    [BurstCompile]
    public struct CritterEatersJob : IJob
    {
        [ReadOnly] public NativeArray<byte>  State;
        [ReadOnly] public NativeArray<byte>  Intent;
        [ReadOnly] public NativeArray<float> Energy;
        [ReadOnly] public NativeArray<float> Genome;
        [ReadOnly] public NativeArray<float2> Pos;
        [ReadOnly] public NativeArray<byte>  Grazing;
        [ReadOnly] public CritterWorldView   World;
        [ReadOnly] public NativeArray<ulong> FoodRows;
        [ReadOnly] public NativeArray<ulong> WoodRows;
        [ReadOnly] public NativeArray<ulong> StoneRows;
        [ReadOnly] public NativeArray<float3> Nests;
        [ReadOnly] public NativeArray<byte>  LivedTicks;
        public NativeArray<byte>         SinceSearch;
        public NativeArray<int>          Eaters;
        public NativeArray<CritterGenes> Genes;
        public NativeArray<byte>         Meals;
        // The ticks this search stands for: a bite of a lasting source takes that many portions.
        public NativeArray<byte>         Bites;
        public NativeArray<int>          EaterCount;
        public CritterParams P;
        public int NestCount;
        public int Count;

        public void Execute()
        {
            int eaters = 0;
            for (int i = 0; i < Count; i++)
            {
                if (State[i] != CritterState.Alive || (Intent[i] & CritterIntent.Eat) == 0) continue;

                int since = math.min(SinceSearch[i] + LivedTicks[i], 255);
                bool due = since >= P.FoodSearchTicks;
                SinceSearch[i] = (byte)(due ? since % P.FoodSearchTicks : since);
                if (!due) continue;

                var genes = new CritterGenes(Genome, CritterStore.GenomeOffset(i));
                if (Energy[i] >= P.EnergyPerSize * genes.Size * P.SatedFraction) continue;

                byte meal = MealAt(i, in genes);
                if (meal == 0) continue;

                Eaters[eaters] = i;
                Genes[eaters] = genes;
                Meals[eaters] = meal;
                Bites[eaters] = (byte)math.min(since, math.max(P.FoodSearchTicks, LivedTicks[i]));
                eaters++;
            }
            EaterCount[0] = eaters;
        }

        private byte MealAt(int i, in CritterGenes genes)
        {
            int2 cell = CritterStore.CellOf(Pos[i]);
            int lx = cell.x & (CritterWorldView.ChunkSize - 1);
            int lz = cell.y & (CritterWorldView.ChunkSize - 1);
            bool inner = lx > 0 && lx < CritterWorldView.ChunkSize - 1 && lz > 0 && lz < CritterWorldView.ChunkSize - 1;
            int row = -1;
            if (inner && World.TryLocateCell(cell, out int slot, out _, out _)) row = slot * CritterWorldView.ChunkSize + lz;

            int meal = 0;
            if ((genes.DietPlant > 0f || genes.DietFruit > 0f || genes.DietCarrion > 0f) && Near(FoodRows, cell, inner, row)) meal |= CritterMeal.Food;
            if (genes.DietPlant > 0f && InNest(Pos[i])) meal |= CritterMeal.Nest;
            if (genes.DietCell > 0f && Grazing[i] == 0) meal |= CritterMeal.Cells;
            if (Gnaws(genes.DietWood, P.GnawMinDiet) && Near(WoodRows, cell, inner, row)) meal |= CritterMeal.Wood;
            if (Gnaws(genes.DietStone, P.GnawMinDiet) && Near(StoneRows, cell, inner, row)) meal |= CritterMeal.Stone;
            return (byte)meal;
        }

        // row: the row of the cell when its 3x3 lies in one chunk, -1 when that chunk is not held.
        private bool Near(NativeArray<ulong> rows, int2 cell, bool inner, int row)
        {
            if (inner)
            {
                if (row < 0) return true;
                int lx = cell.x & (CritterWorldView.ChunkSize - 1);
                return ((rows[row - 1] | rows[row] | rows[row + 1]) & (7UL << (lx - 1))) != 0UL;
            }

            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int2 at = cell + new int2(dx, dz);
                if (!World.TryLocateCell(at, out int slot, out int idx, out _)) return true;
                ulong bits = rows[slot * CritterWorldView.ChunkSize + (idx >> CritterWorldView.ChunkShift)];
                if ((bits & (1UL << (idx & (CritterWorldView.ChunkSize - 1)))) != 0UL) return true;
            }
            return false;
        }

        private bool InNest(float2 position)
        {
            if (NestCount < 0) return true;
            for (int k = 0; k < NestCount; k++)
                if (math.distancesq(position, Nests[k].xy) <= Nests[k].z) return true;
            return false;
        }

        public static bool Gnaws(float share, float min) => share >= min && share > 0f;
    }

    // After the eating: full guts, willing parents, the walked and the fleeing. One walker in TreadSample treads, for all of them.
    [BurstCompile]
    public struct CritterAfterFeedingJob : IJob
    {
        [ReadOnly] public NativeArray<byte>   State;
        [ReadOnly] public NativeArray<byte>   Intent;
        [ReadOnly] public NativeArray<float>  Energy;
        [ReadOnly] public NativeArray<float>  Genome;
        [ReadOnly] public NativeArray<int>    GutBlock;
        [ReadOnly] public NativeArray<byte>   Moved;
        [ReadOnly] public NativeArray<int2>   Cell;
        [ReadOnly] public NativeArray<float>  Speed;
        [ReadOnly] public NativeArray<float>  Ground;
        [ReadOnly] public NativeArray<byte>   Flee;
        [ReadOnly] public NativeArray<float2> Pos;
        [ReadOnly] public NativeArray<float>  Lived;
        public NativeArray<int>    Guts;
        public NativeArray<int>    Breeders;
        public NativeArray<int>    TreadIndex;
        public NativeArray<int2>   TreadCell;
        public NativeArray<float>  TreadSpeed;
        public NativeArray<float>  TreadBody;
        public NativeArray<float>  TreadSeconds;
        public NativeArray<float2> FledAt;
        public NativeArray<int>    Counts;
        public float EnergyPerSize;
        public int TreadSample;
        public uint Seed;
        public int Count;

        public const int GutSlot = 0, BreederSlot = 1, TreadSlot = 2, FledSlot = 3, Slots = 4;

        public void Execute()
        {
            var rng = Unity.Mathematics.Random.CreateFromIndex(Seed);
            int guts = 0, breeders = 0, treads = 0, fled = 0;
            for (int i = 0; i < Count; i++)
            {
                if (Moved[i] != 0 && (TreadSample <= 1 || rng.NextInt(TreadSample) == 0))
                {
                    TreadCell[treads] = Cell[i];
                    TreadSpeed[treads] = Speed[i] * Ground[i];
                    TreadBody[treads] = EnergyPerSize * Genome[CritterStore.GenomeOffset(i) + CritterGenome.IdxSize];
                    TreadSeconds[treads] = Lived[i] * TreadSample;
                    TreadIndex[treads] = i;
                    treads++;
                }
                if (State[i] != CritterState.Alive) continue;

                if (GutBlock[i] >= 0 && Lived[i] > 0f) Guts[guts++] = i;
                if (Flee[i] != 0) FledAt[fled++] = Pos[i];
                if ((Intent[i] & CritterIntent.Reproduce) != 0
                    && Energy[i] >= new CritterGenes(Genome, CritterStore.GenomeOffset(i)).LitterEnergy)
                    Breeders[breeders++] = i;
            }
            Counts[GutSlot] = guts;
            Counts[BreederSlot] = breeders;
            Counts[TreadSlot] = treads;
            Counts[FledSlot] = fled;
        }
    }

    // The dead and the critters whose chunk left the world.
    [BurstCompile]
    public struct CritterLeaversJob : IJob
    {
        [ReadOnly] public CritterWorldView World;
        [ReadOnly] public NativeArray<byte>   State;
        [ReadOnly] public NativeArray<float2> Pos;
        public NativeArray<int> Leavers;
        public NativeArray<int> LeaverCount;
        public int Count;

        public void Execute()
        {
            int leavers = 0;
            for (int i = 0; i < Count; i++)
                if (State[i] != CritterState.Alive || !World.TryLocate(Pos[i], out _, out _, out _)) Leavers[leavers++] = i;
            LeaverCount[0] = leavers;
        }
    }

    public struct CritterTotals
    {
        public double Energy, Plant, Fruit, Meat, SpeedMeat, SpeedPlant;
        public int Infected, Legs;
    }

    [BurstCompile]
    public struct CritterRecountJob : IJob
    {
        [ReadOnly] public CritterWorldView World;
        [ReadOnly] public NativeArray<float2> Pos;
        [ReadOnly] public NativeArray<byte>   Species;
        [ReadOnly] public NativeArray<float>  Energy;
        [ReadOnly] public NativeArray<float>  Load;
        [ReadOnly] public NativeArray<float>  LegTime;
        [ReadOnly] public NativeArray<float>  Genome;
        public NativeArray<int> ChunkCount;
        public NativeArray<int> ChunkSpecies;
        public NativeArray<int> SpeciesCount;
        public NativeArray<CritterTotals> Totals;
        public int Count;

        public void Execute()
        {
            for (int s = 0; s < ChunkCount.Length; s++) ChunkCount[s] = 0;
            for (int s = 0; s < ChunkSpecies.Length; s++) ChunkSpecies[s] = 0;
            for (int s = 0; s < SpeciesCount.Length; s++) SpeciesCount[s] = 0;

            var t = default(CritterTotals);
            for (int i = 0; i < Count; i++)
            {
                if (World.TryLocate(Pos[i], out int slot, out _, out _))
                {
                    ChunkCount[slot]++;
                    ChunkSpecies[slot * CritterGenome.MaxSpecies + Species[i]]++;
                }
                SpeciesCount[Species[i]]++;
                t.Energy += Energy[i];
                if (Load[i] > 0f) t.Infected++;
                if (LegTime[i] > 0f) t.Legs++;

                var genes = new CritterGenes(Genome, CritterStore.GenomeOffset(i));
                t.Plant += genes.DietPlant;
                t.Fruit += genes.DietFruit;
                t.Meat += genes.DietMeat;
                t.SpeedMeat += genes.Speed * genes.DietMeat;
                t.SpeedPlant += genes.Speed * genes.DietPlant;
            }
            Totals[0] = t;
        }
    }
}
