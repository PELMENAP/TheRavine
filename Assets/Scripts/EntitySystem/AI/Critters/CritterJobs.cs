using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Critters
{
    // Counting sort of the critters into the 8x8 food blocks of the loaded chunks: bucket = slot * 64 + block, no hash.
    // After the job CellEnd[b] is the end of bucket b; bucket b spans [b == 0 ? 0 : CellEnd[b - 1], CellEnd[b]).
    [BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
    public struct CritterGridJob : IJob
    {
        [ReadOnly] public NativeArray<int2> Cell;
        [ReadOnly] public CritterWorldView  World;
        public NativeArray<int> CellEnd;
        public NativeArray<int> Items;
        public NativeArray<int> BucketOf;
        public int Count;
        public int Buckets;

        public void Execute()
        {
            for (int b = 0; b < Buckets; b++) CellEnd[b] = 0;
            for (int i = 0; i < Count; i++)
            {
                int bucket = World.TryLocateCell(Cell[i], out int slot, out _, out int block) ? slot * CritterWorldView.Blocks + block : -1;
                BucketOf[i] = bucket;
                if (bucket >= 0) CellEnd[bucket]++;
            }
            int run = 0;
            for (int b = 0; b < Buckets; b++)
            {
                int c = CellEnd[b];
                CellEnd[b] = run;
                run += c;
            }
            for (int i = 0; i < Count; i++)
            {
                int bucket = BucketOf[i];
                if (bucket >= 0) Items[CellEnd[bucket]++] = i;
            }
        }
    }

    [BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
    public struct CritterSenseJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<int2>   Cell;
        [ReadOnly] public NativeArray<float2> Pos;
        [ReadOnly] public NativeArray<byte>   Heading;
        [ReadOnly] public NativeArray<float>  Energy;
        [ReadOnly] public NativeArray<float>  Age;
        [ReadOnly] public NativeArray<byte>   Species;
        [ReadOnly] public NativeArray<float>  Genome;
        [ReadOnly] public NativeArray<int>    CellEnd;
        [ReadOnly] public NativeArray<int>    Items;
        [ReadOnly] public NativeArray<float2> Observers;
        [ReadOnly] public CritterWorldView    World;
        [NativeDisableParallelForRestriction] public NativeArray<float> Sense;
        public NativeArray<int>   Target;
        public NativeArray<float> TargetDist;
        public CritterParams P;
        public int ObserverCount;

        public void Execute(int i)
        {
            float2 pos = Pos[i];
            float2 fwd = CritterHeading.Forward(Heading[i]);
            float2 left = new float2(-fwd.y, fwd.x);
            int s0 = i * CritterSense.Count;
            for (int k = 0; k < CritterSense.Count; k++) Sense[s0 + k] = 0f;

            float r = P.SenseRadius;
            Sense[s0 + CritterSense.PlantDensity] = World.PlantAt(pos, P.DensityNorm);
            Sense[s0 + CritterSense.FruitDensity] = World.FruitAt(pos, P.DensityNorm);
            Sense[s0 + CritterSense.Danger] = 1f - math.exp(-World.DangerAt(pos));
            Sense[s0 + CritterSense.PlantGradFwd] = World.PlantAt(pos + fwd * r, P.DensityNorm) - World.PlantAt(pos - fwd * r, P.DensityNorm);
            Sense[s0 + CritterSense.PlantGradLat] = World.PlantAt(pos + left * r, P.DensityNorm) - World.PlantAt(pos - left * r, P.DensityNorm);

            int g0 = i * CritterGenome.Count;
            float size = math.max(Genome[g0 + CritterGenome.IdxSize], 0.05f);
            byte species = Species[i];

            float bestBigger = r * r, bestSmaller = r * r, bestSame = r * r;
            int   biggerAt = -1, smallerAt = -1, sameAt = -1;

            // The 3x3 food blocks around the critter cover at least one block (16 units) in every direction.
            int2 cell = Cell[i];
            int bx = cell.x >> 3, bz = cell.y >> 3;
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int b = World.BucketOfBlock(bx + dx, bz + dz);
                if (b < 0) continue;

                int start = b == 0 ? 0 : CellEnd[b - 1];
                int end = CellEnd[b];
                for (int k = start; k < end; k++)
                {
                    int j = Items[k];
                    if (j == i) continue;
                    float2 d = Pos[j] - pos;
                    float sq = math.lengthsq(d);
                    if (sq >= r * r) continue;

                    float other = Genome[j * CritterGenome.Count + CritterGenome.IdxSize];
                    if (other > size && sq < bestBigger) { bestBigger = sq; biggerAt = j; }
                    if (other < size && sq < bestSmaller) { bestSmaller = sq; smallerAt = j; }
                    if (Species[j] == species && sq < bestSame) { bestSame = sq; sameAt = j; }
                }
            }

            Target[i] = smallerAt;
            TargetDist[i] = smallerAt >= 0 ? math.sqrt(bestSmaller) : 0f;

            Write(s0, CritterSense.BiggerNear, CritterSense.BiggerLat, pos, biggerAt, bestBigger, left, r, true);
            Write(s0, CritterSense.SmallerNear, CritterSense.SmallerLat, pos, smallerAt, bestSmaller, left, r, true);
            Write(s0, CritterSense.SameNear, -1, pos, sameAt, bestSame, left, r, false);

            float bestObs = r * r;
            int obsAt = -1;
            for (int k = 0; k < ObserverCount; k++)
            {
                float sq = math.lengthsq(Observers[k] - pos);
                if (sq < bestObs) { bestObs = sq; obsAt = k; }
            }
            if (obsAt >= 0)
            {
                float dist = math.sqrt(bestObs);
                Sense[s0 + CritterSense.AgentNear] = 1f - dist / r;
                Sense[s0 + CritterSense.AgentLat] = dist > 1e-4f ? math.dot((Observers[obsAt] - pos) / dist, left) : 0f;
            }

            Sense[s0 + CritterSense.Energy] = math.saturate(Energy[i] / (P.EnergyPerSize * size));
            Sense[s0 + CritterSense.Age] = math.saturate(Age[i] / math.max(Genome[g0 + CritterGenome.IdxMaxAge], 1f));
        }

        private void Write(int s0, int near, int lat, float2 pos, int other, float sq, float2 left, float r, bool side)
        {
            if (other < 0) return;
            float dist = math.sqrt(sq);
            Sense[s0 + near] = 1f - dist / r;
            if (side && lat >= 0)
                Sense[s0 + lat] = dist > 1e-4f ? math.dot((Pos[other] - pos) / dist, left) : 0f;
        }
    }

    [BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
    public struct CritterDecideJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<float> Genome;
        [ReadOnly] public NativeArray<float> Sense;
        [NativeDisableParallelForRestriction] public NativeArray<float> Output;

        public void Execute(int i)
            => CritterController.Run(Genome, i * CritterGenome.Count, Sense, i * CritterSense.Count, Output, i * CritterOutput.Count);
    }

    // Turns by whole directions and accumulates distance; a step is only wanted here, CritterStepJob resolves it.
    [BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
    public struct CritterActJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<float>  Genome;
        [ReadOnly] public NativeArray<float>  Sense;
        [ReadOnly] public NativeArray<float>  Output;
        [ReadOnly] public NativeArray<int>    Target;
        [ReadOnly] public NativeArray<float>  TargetDist;
        [ReadOnly] public NativeArray<float>  Energy;
        [ReadOnly] public NativeArray<int2>   Cell;
        [ReadOnly] public NativeArray<float>  Ground;
        public NativeArray<byte>   Heading;
        public NativeArray<float>  HeadAcc;
        public NativeArray<float>  StepAcc;
        public NativeArray<int2>   StepTo;
        public NativeArray<byte>   WantStep;
        public NativeArray<float>  Speed;
        public NativeArray<byte>   Intent;
        public NativeArray<byte>   Flee;
        public CritterParams P;
        public float Dt;
        public uint  Seed;

        public void Execute(int i)
        {
            var rng = Unity.Mathematics.Random.CreateFromIndex(Seed + (uint)i);
            int o0 = i * CritterOutput.Count;
            int s0 = i * CritterSense.Count;

            float turn = Output[o0 + CritterOutput.Turn] * P.TurnRate * Dt
                       + (rng.NextFloat() - 0.5f) * 2f * P.Wander * Dt;
            float acc = HeadAcc[i] + turn / CritterHeading.Angle;
            int whole = (int)acc;
            HeadAcc[i] = acc - whole;
            byte heading = (byte)((Heading[i] + whole) & 7);
            Heading[i] = heading;

            float speed = P.MaxSpeed * math.saturate(Output[o0 + CritterOutput.Speed]);
            float steps = math.min(StepAcc[i] + speed * Ground[i] * Dt * CritterWorldView.CellScale, 2f);
            StepAcc[i] = steps;
            WantStep[i] = (byte)(steps >= 1f ? 1 : 0);
            StepTo[i] = Cell[i] + CritterHeading.StepOf(heading);
            Speed[i] = speed;
            // Full speed with a larger body in range is flight; the system turns it into danger marks.
            Flee[i] = (byte)(Output[o0 + CritterOutput.Speed] >= P.FleeSpeed && Sense[s0 + CritterSense.BiggerNear] > 0f ? 1 : 0);

            var genes = new CritterGenes(Genome, i * CritterGenome.Count);
            byte intent = 0;
            if (Output[o0 + CritterOutput.Eat] > 0f
                && (Sense[s0 + CritterSense.PlantDensity] > 0f || Sense[s0 + CritterSense.FruitDensity] > 0f
                    || genes.DietCarrion > 0f || genes.DietCell > 0f))
                intent |= CritterIntent.Eat;
            if (Output[o0 + CritterOutput.Attack] > 0f && Target[i] >= 0 && TargetDist[i] <= P.Reach)
                intent |= CritterIntent.Attack;
            if (Output[o0 + CritterOutput.Reproduce] > 0f && Energy[i] >= genes.LitterEnergy)
                intent |= CritterIntent.Reproduce;
            Intent[i] = intent;
        }
    }

    // Resolves the wanted steps in index order against the cell capacity and the land mask. One job, because the
    // occupancy counters are shared; a refused critter turns a quarter circle and keeps its accumulated distance.
    [BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
    public struct CritterStepJob : IJob
    {
        [ReadOnly] public CritterWorldView World;
        public NativeArray<byte>   Occupancy;
        public NativeArray<int2>   Cell;
        public NativeArray<int2>   Prev;
        public NativeArray<float2> Pos;
        public NativeArray<byte>   Heading;
        public NativeArray<float>  StepAcc;
        public NativeArray<float>  Speed;
        [ReadOnly] public NativeArray<int2> StepTo;
        public NativeArray<byte>   WantStep;
        public NativeArray<byte>   Moved;
        public int  Count;
        public int  OccupiedCells;
        public int  Capacity;
        public uint Seed;

        public void Execute()
        {
            var rng = Unity.Mathematics.Random.CreateFromIndex(Seed);
            for (int c = 0; c < OccupiedCells; c++) Occupancy[c] = 0;

            for (int i = 0; i < Count; i++)
            {
                Prev[i] = Cell[i];
                Moved[i] = 0;
                if (World.TryLocateCell(Cell[i], out int slot, out int idx, out _))
                {
                    int at = slot * CritterWorldView.LandCells + idx;
                    if (Occupancy[at] < 255) Occupancy[at]++;
                }
            }

            for (int i = 0; i < Count; i++)
            {
                if (WantStep[i] == 0) continue;

                int2 to = StepTo[i];
                bool ok = World.TryLocateCell(to, out int slot, out int idx, out _);
                int at = slot * CritterWorldView.LandCells + idx;
                ok = ok && World.Land[at] != 0 && Occupancy[at] < Capacity;
                if (!ok)
                {
                    Heading[i] = (byte)((Heading[i] + (rng.NextBool() ? 2 : 6)) & 7);
                    Speed[i] = 0f;
                    continue;
                }

                if (World.TryLocateCell(Cell[i], out int fromSlot, out int fromIdx, out _))
                    Occupancy[fromSlot * CritterWorldView.LandCells + fromIdx]--;
                Occupancy[at]++;
                Cell[i] = to;
                Pos[i] = CritterStore.CenterOf(to);
                StepAcc[i] -= 1f;
                Moved[i] = 1;
            }
        }
    }

    [BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
    public struct CritterMetabolismJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<float> Genome;
        [ReadOnly] public NativeArray<float> Speed;
        public NativeArray<float> Energy;
        public NativeArray<float> Age;
        public NativeArray<float> Drain;
        public NativeArray<float> Load;
        public NativeArray<byte>  State;
        public CritterParams P;
        public float Dt;

        public void Execute(int i)
        {
            int g0 = i * CritterGenome.Count;
            float size = math.max(Genome[g0 + CritterGenome.IdxSize], 0.05f);
            float maxAge = math.max(Genome[g0 + CritterGenome.IdxMaxAge], 1f);

            // Immune upkeep is paid always, as an agent's is; a viral load adds to the drain and runs its course by growth against clearance.
            float immune = math.saturate(Genome[g0 + CritterGenome.IdxImmune]);
            float load = Load[i];
            float drain = (P.BasalDrain * size + P.MoveCost * size * Speed[i]) * Dt
                        * (1f + immune * P.ImmuneUpkeep) * (1f + P.ViralDrainMul * load);
            if (load > 0f)
                Load[i] = math.clamp(load + (P.ViralGrowth - P.ViralClearance - immune * P.ImmuneClearance) * Dt, 0f, 1f);
            drain = math.min(drain, Energy[i]);
            Energy[i] -= drain;
            Drain[i] = drain;
            Age[i] += Dt;

            if (State[i] != CritterState.Alive) return;
            if (Energy[i] <= 0f) State[i] = CritterState.DeadHunger;
            else if (Age[i] >= maxAge) State[i] = CritterState.DeadAge;
        }
    }
}
