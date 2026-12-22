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

    // Who eats this tick: alive, asking to, with a diet and room in the body. The genes are read here once.
    [BurstCompile]
    public struct CritterEatersJob : IJob
    {
        [ReadOnly] public NativeArray<byte>  State;
        [ReadOnly] public NativeArray<byte>  Intent;
        [ReadOnly] public NativeArray<float> Energy;
        [ReadOnly] public NativeArray<float> Genome;
        public NativeArray<int>          Eaters;
        public NativeArray<CritterGenes> Genes;
        public NativeArray<int>          EaterCount;
        public CritterParams P;
        public int Count;

        public void Execute()
        {
            int eaters = 0;
            for (int i = 0; i < Count; i++)
            {
                if (State[i] != CritterState.Alive || (Intent[i] & CritterIntent.Eat) == 0) continue;

                var genes = new CritterGenes(Genome, CritterStore.GenomeOffset(i));
                bool any = genes.DietPlant > 0f || genes.DietFruit > 0f || genes.DietCarrion > 0f || genes.DietCell > 0f
                    || Gnaws(genes.DietWood, P.GnawMinDiet) || Gnaws(genes.DietStone, P.GnawMinDiet);
                if (!any || Energy[i] >= P.EnergyPerSize * genes.Size * P.SatedFraction) continue;

                Eaters[eaters] = i;
                Genes[eaters] = genes;
                eaters++;
            }
            EaterCount[0] = eaters;
        }

        public static bool Gnaws(float share, float min) => share >= min && share > 0f;
    }

    // After the eating: full guts, willing parents, the walked and the fleeing.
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
        public NativeArray<int>    Guts;
        public NativeArray<int>    Breeders;
        public NativeArray<int>    TreadIndex;
        public NativeArray<int2>   TreadCell;
        public NativeArray<float>  TreadSpeed;
        public NativeArray<float>  TreadBody;
        public NativeArray<float2> FledAt;
        public NativeArray<int>    Counts;
        public float EnergyPerSize;
        public int Count;

        public const int GutSlot = 0, BreederSlot = 1, TreadSlot = 2, FledSlot = 3, Slots = 4;

        public void Execute()
        {
            int guts = 0, breeders = 0, treads = 0, fled = 0;
            for (int i = 0; i < Count; i++)
            {
                if (Moved[i] != 0)
                {
                    TreadCell[treads] = Cell[i];
                    TreadSpeed[treads] = Speed[i] * Ground[i];
                    TreadBody[treads] = EnergyPerSize * Genome[CritterStore.GenomeOffset(i) + CritterGenome.IdxSize];
                    TreadIndex[treads] = i;
                    treads++;
                }
                if (State[i] != CritterState.Alive) continue;

                if (GutBlock[i] >= 0) Guts[guts++] = i;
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
