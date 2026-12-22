using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Critters
{
    // Counting sort into food blocks: bucket = slot * 64 + block.
    // After the job, CellEnd[b] is the end of bucket b, and bucket b starts where b - 1 ends.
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

    // What each critter does with this tick. One in a far chunk waits and lives one tick in FarTicks over the whole time since
    // its last one, so no second is lost; a decision is repeated until ThinkTicks have passed, except in flight and attack.
    [BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
    public struct CritterClockJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<int>  BucketOf;
        [ReadOnly] public NativeArray<byte> Near;
        [ReadOnly] public NativeArray<long> Id;
        [ReadOnly] public NativeArray<byte> Flee;
        [ReadOnly] public NativeArray<byte> Intent;
        public NativeArray<float> Owed;
        public NativeArray<byte>  OwedTicks;
        public NativeArray<byte>  SinceThought;
        [WriteOnly] public NativeArray<float> Lived;
        [WriteOnly] public NativeArray<byte>  LivedTicks;
        [WriteOnly] public NativeArray<byte>  Thinks;
        public int   FarTicks;
        public int   ThinkTicks;
        public uint  Tick;
        public float Dt;

        public void Execute(int i)
        {
            float time = Owed[i] + Dt;
            int ticks = OwedTicks[i] + 1;
            int bucket = BucketOf[i];
            if (FarTicks > 1 && bucket >= 0 && Near[bucket / CritterWorldView.Blocks] == 0 && ((uint)Id[i] + Tick) % (uint)FarTicks != 0u)
            {
                Owed[i] = time;
                OwedTicks[i] = (byte)ticks;
                Lived[i] = 0f;
                LivedTicks[i] = 0;
                Thinks[i] = 0;
                return;
            }

            Owed[i] = 0f;
            OwedTicks[i] = 0;
            Lived[i] = time;
            LivedTicks[i] = (byte)ticks;

            int since = math.min(SinceThought[i] + ticks, 255);
            bool thinks = since >= ThinkTicks || Flee[i] != 0 || (Intent[i] & CritterIntent.Attack) != 0;
            SinceThought[i] = (byte)(thinks ? since % ThinkTicks : since);
            Thinks[i] = (byte)(thinks ? 1 : 0);
        }
    }

    [BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
    public struct CritterSenseJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<byte>   Thinks;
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
            // The other rows may have moved since the last look, so a repeated decision has no target.
            if (Thinks[i] == 0) { Target[i] = -1; return; }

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
            // Only a body with the gene looks: everyone else keeps zeros and pays nothing for the lookups.
            if (Genome[g0 + CritterGenome.IdxDietWood] > 0f)
            {
                Sense[s0 + CritterSense.WoodDensity] = World.WoodAt(pos, P.DensityNorm);
                Sense[s0 + CritterSense.WoodGradLat] = World.WoodAt(pos + left * r, P.DensityNorm) - World.WoodAt(pos - left * r, P.DensityNorm);
            }
            if (Genome[g0 + CritterGenome.IdxDietStone] > 0f)
            {
                Sense[s0 + CritterSense.StoneDensity] = World.StoneAt(pos, P.DensityNorm);
                Sense[s0 + CritterSense.StoneGradLat] = World.StoneAt(pos + left * r, P.DensityNorm) - World.StoneAt(pos - left * r, P.DensityNorm);
            }
            float size = math.max(Genome[g0 + CritterGenome.IdxSize], 0.05f);
            byte species = Species[i];

            float bestBigger = r * r, bestSmaller = r * r, bestSame = r * r;
            int   biggerAt = -1, smallerAt = -1, sameAt = -1;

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

            Write(s0, CritterSense.BiggerNear, CritterSense.BiggerLat, CritterSense.BiggerFwd, pos, biggerAt, bestBigger, left, fwd, r, true);
            Write(s0, CritterSense.SmallerNear, CritterSense.SmallerLat, CritterSense.SmallerFwd, pos, smallerAt, bestSmaller, left, fwd, r, true);
            Write(s0, CritterSense.SameNear, -1, -1, pos, sameAt, bestSame, left, fwd, r, false);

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

        // lat and fwd: the unit direction to the other critter against the left and the forward axis of the heading.
        private void Write(int s0, int near, int lat, int ahead, float2 pos, int other, float sq, float2 left, float2 fwd, float r, bool side)
        {
            if (other < 0) return;
            float dist = math.sqrt(sq);
            Sense[s0 + near] = 1f - dist / r;
            if (!side) return;
            float2 unit = dist > 1e-4f ? (Pos[other] - pos) / dist : float2.zero;
            if (lat >= 0) Sense[s0 + lat] = math.dot(unit, left);
            if (ahead >= 0) Sense[s0 + ahead] = math.dot(unit, fwd);
        }
    }

    [BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
    public struct CritterDecideJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<float> Genome;
        [ReadOnly] public NativeArray<float> Sense;
        [ReadOnly] public NativeArray<byte>  Thinks;
        [NativeDisableParallelForRestriction] public NativeArray<float> Output;

        public void Execute(int i)
        {
            if (Thinks[i] == 0) return;
            CritterController.Run(Genome, i * CritterGenome.Count, Sense, i * CritterSense.Count, Output, i * CritterOutput.Count);
        }
    }

    [BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
    public struct CritterActJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<float>  Genome;
        [ReadOnly] public NativeArray<float>  Sense;
        [ReadOnly] public NativeArray<float>  Output;
        [ReadOnly] public NativeArray<int>    Target;
        [ReadOnly] public NativeArray<float>  Energy;
        [ReadOnly] public NativeArray<int2>   Cell;
        [ReadOnly] public NativeArray<float>  Ground;
        [ReadOnly] public NativeArray<float>  Lived;
        [ReadOnly] public NativeArray<byte>   LivedTicks;
        public NativeArray<byte>   Heading;
        public NativeArray<float>  HeadAcc;
        public NativeArray<float>  StepAcc;
        public NativeArray<int2>   StepTo;
        public NativeArray<byte>   WantStep;
        public NativeArray<float>  Speed;
        public NativeArray<byte>   Intent;
        public NativeArray<byte>   Flee;
        public NativeArray<int2>   LegTarget;
        public NativeArray<float>  LegTime;
        public CritterParams P;
        public uint  Seed;

        public void Execute(int i)
        {
            float dt = Lived[i];
            if (!(dt > 0f))
            {
                WantStep[i] = 0;
                Intent[i] = 0;
                return;
            }
            int ticks = LivedTicks[i];
            var rng = Unity.Mathematics.Random.CreateFromIndex(Seed + (uint)i);
            int o0 = i * CritterOutput.Count;
            int s0 = i * CritterSense.Count;
            var genes = new CritterGenes(Genome, i * CritterGenome.Count);
            int2 cell = Cell[i];

            bool flee = Output[o0 + CritterOutput.Speed] >= P.FleeSpeed && Sense[s0 + CritterSense.BiggerNear] > 0f;
            Flee[i] = (byte)(flee ? 1 : 0);

            // A leg ends on arrival, on timeout and when the critter flees; a refused step ends it in CritterStepJob.
            float legLeft = LegTime[i];
            bool onLeg = legLeft > 0f;
            if (onLeg)
            {
                legLeft -= dt;
                if (flee || legLeft <= 0f || math.all(cell == LegTarget[i]))
                {
                    legLeft = 0f;
                    onLeg = false;
                }
                LegTime[i] = legLeft;
            }

            byte heading = Heading[i];
            if (onLeg)
            {
                heading = CritterHeading.Toward(LegTarget[i] - cell);
                HeadAcc[i] = 0f;
            }
            else
            {
                float turn = Output[o0 + CritterOutput.Turn] * P.TurnRate * dt
                           + (rng.NextFloat() - 0.5f) * 2f * P.Wander * dt / math.sqrt(ticks);
                if (ticks > 1) turn = math.clamp(turn, -P.FarMaxTurn, P.FarMaxTurn);
                float acc = HeadAcc[i] + turn / CritterHeading.Angle;
                int whole = (int)acc;
                HeadAcc[i] = acc - whole;
                heading = (byte)((heading + whole) & 7);

                int length = (int)math.round(math.saturate(Output[o0 + CritterOutput.Commit]) * P.LegMaxCells);
                if (!flee && length >= 1 && P.LegMaxSeconds > 0f)
                {
                    LegTarget[i] = cell + CritterHeading.StepOf(heading) * length;
                    LegTime[i] = P.LegMaxSeconds;
                }
            }
            Heading[i] = heading;

            float top = P.MaxSpeed * genes.Speed * math.pow(genes.Size, -P.SizeSpeedExponent);
            float speed = top * math.saturate(Output[o0 + CritterOutput.Speed]);
            float steps = math.min(StepAcc[i] + speed * Ground[i] * dt * CritterWorldView.CellScale, P.MaxStepsPerTick * ticks);
            StepAcc[i] = steps;
            WantStep[i] = (byte)(steps >= 1f ? 1 : 0);
            StepTo[i] = cell + CritterHeading.StepOf(heading);
            Speed[i] = speed;

            byte intent = 0;
            if (Output[o0 + CritterOutput.Eat] > 0f
                && (Sense[s0 + CritterSense.PlantDensity] > 0f || Sense[s0 + CritterSense.FruitDensity] > 0f
                    || genes.DietCarrion > 0f || genes.DietCell > 0f || genes.DietWood > 0f || genes.DietStone > 0f))
                intent |= CritterIntent.Eat;
            int target = Target[i];
            if (Output[o0 + CritterOutput.Attack] > 0f && target >= 0 && CritterHeading.Chebyshev(cell, Cell[target]) <= P.ReachCells)
                intent |= CritterIntent.Attack;
            if (Output[o0 + CritterOutput.Reproduce] > 0f && Energy[i] >= genes.LitterEnergy)
                intent |= CritterIntent.Reproduce;
            Intent[i] = intent;
        }
    }

    // Resolves the steps in index order in one job, because the occupancy counters are shared.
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
        public NativeArray<float>  LegTime;
        [ReadOnly] public NativeArray<int2> LegTarget;
        [ReadOnly] public NativeArray<byte> LivedTicks;
        public int  Count;
        public int  OccupiedCells;
        public int  Capacity;
        public int  MaxSteps;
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

                // Steps repeat along the heading while the accumulator holds a whole step; a refused step ends them and a leg with them.
                for (int taken = 0; taken < MaxSteps * LivedTicks[i] && StepAcc[i] >= 1f; taken++)
                {
                    if (LegTime[i] > 0f && math.all(Cell[i] == LegTarget[i])) break;
                    int2 to = taken == 0 ? StepTo[i] : Cell[i] + CritterHeading.StepOf(Heading[i]);
                    bool ok = World.TryLocateCell(to, out int slot, out int idx, out _);
                    int at = slot * CritterWorldView.LandCells + idx;
                    ok = ok && World.Land[at] != 0 && Occupancy[at] < Capacity;
                    if (!ok)
                    {
                        Heading[i] = (byte)((Heading[i] + (rng.NextBool() ? 2 : 6)) & 7);
                        if (taken == 0) Speed[i] = 0f;
                        LegTime[i] = 0f;
                        break;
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
    }

    [BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
    public struct CritterMetabolismJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<float> Genome;
        [ReadOnly] public NativeArray<float> Speed;
        [ReadOnly] public NativeArray<float> Lived;
        public NativeArray<float> Energy;
        public NativeArray<float> Age;
        public NativeArray<float> Drain;
        public NativeArray<float> Load;
        public NativeArray<byte>  State;
        public CritterParams P;

        public void Execute(int i)
        {
            float dt = Lived[i];
            if (!(dt > 0f)) { Drain[i] = 0f; return; }

            int g0 = i * CritterGenome.Count;
            float size = math.max(Genome[g0 + CritterGenome.IdxSize], 0.05f);
            float maxAge = math.max(Genome[g0 + CritterGenome.IdxMaxAge], 1f);

            float immune = math.saturate(Genome[g0 + CritterGenome.IdxImmune]);
            float load = Load[i];
            float speed = Speed[i];
            float basal = P.BasalDrain * size * (1f + P.SpeedUpkeep * math.max(CritterGenome.SpeedOf(Genome, g0) - 1f, 0f));
            float move = P.MoveCost * size * speed * math.pow(speed / math.max(P.MaxSpeed, 1e-3f), P.SpeedCostExponent - 1f);
            float drain = (basal + move) * dt
                        * (1f + immune * P.ImmuneUpkeep) * (1f + P.ViralDrainMul * load);
            if (load > 0f)
                Load[i] = math.clamp(load + (P.ViralGrowth - P.ViralClearance - immune * P.ImmuneClearance) * dt, 0f, 1f);
            drain = math.min(drain, Energy[i]);
            Energy[i] -= drain;
            Drain[i] = drain;
            Age[i] += dt;

            if (State[i] != CritterState.Alive) return;
            if (Energy[i] <= 0f) State[i] = CritterState.DeadHunger;
            else if (Age[i] >= maxAge) State[i] = CritterState.DeadAge;
        }
    }
}
