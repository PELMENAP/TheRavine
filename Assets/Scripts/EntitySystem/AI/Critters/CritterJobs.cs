using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Critters
{
    public struct CritterGridPoints : IGridPoints
    {
        [ReadOnly] public NativeArray<float2> Pos;

        public bool TryGet(int index, out float2 position)
        {
            position = Pos[index];
            return true;
        }
    }

    [BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
    public struct CritterGridJob : IJob
    {
        [ReadOnly] public NativeArray<float2> Pos;
        public NativeArray<int> CellEnd;
        public NativeArray<int> Items;
        public NativeArray<int> BucketOf;
        public int   Count;
        public int   Mask;
        public float InvCell;

        public void Execute()
        {
            var points = new CritterGridPoints { Pos = Pos };
            PointGrid.Build(ref points, CellEnd, Items, BucketOf, Count, Mask, InvCell);
        }
    }

    [BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
    public struct CritterSenseJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<float2> Pos;
        [ReadOnly] public NativeArray<float>  Heading;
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
        public int Mask;
        public float InvCell;

        public void Execute(int i)
        {
            float2 pos = Pos[i];
            float h = Heading[i];
            float2 fwd = new float2(math.cos(h), math.sin(h));
            float2 left = new float2(-fwd.y, fwd.x);
            int s0 = i * CritterSense.Count;
            for (int k = 0; k < CritterSense.Count; k++) Sense[s0 + k] = 0f;

            float r = P.SenseRadius;
            Sense[s0 + CritterSense.PlantDensity] = World.PlantAt(pos, P.DensityNorm);
            Sense[s0 + CritterSense.FruitDensity] = World.FruitAt(pos, P.DensityNorm);
            Sense[s0 + CritterSense.PlantGradFwd] = World.PlantAt(pos + fwd * r, P.DensityNorm) - World.PlantAt(pos - fwd * r, P.DensityNorm);
            Sense[s0 + CritterSense.PlantGradLat] = World.PlantAt(pos + left * r, P.DensityNorm) - World.PlantAt(pos - left * r, P.DensityNorm);

            int g0 = i * CritterGenome.Count;
            float size = math.max(Genome[g0 + CritterGenome.IdxSize], 0.05f);
            byte species = Species[i];

            float bestBigger = r * r, bestSmaller = r * r, bestSame = r * r;
            int   biggerAt = -1, smallerAt = -1, sameAt = -1;

            int2 cell = (int2)math.floor(pos * InvCell);
            FixedList64Bytes<int> seen = default;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int b = BoidHash.Bucket(cell + new int2(dx, dy), Mask);
                if (seen.Contains(b)) continue;
                seen.Add(b);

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

    [BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
    public struct CritterActJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<float>  Genome;
        [ReadOnly] public NativeArray<float>  Sense;
        [ReadOnly] public NativeArray<float>  Output;
        [ReadOnly] public NativeArray<int>    Target;
        [ReadOnly] public NativeArray<float>  TargetDist;
        [ReadOnly] public NativeArray<float>  Energy;
        [ReadOnly] public CritterWorldView    World;
        public NativeArray<float2> Pos;
        public NativeArray<float>  Heading;
        public NativeArray<float>  Speed;
        public NativeArray<byte>   Intent;
        public CritterParams P;
        public float Dt;
        public uint  Seed;

        public void Execute(int i)
        {
            var rng = Unity.Mathematics.Random.CreateFromIndex(Seed + (uint)i);
            int o0 = i * CritterOutput.Count;
            int s0 = i * CritterSense.Count;

            float heading = Heading[i]
                          + Output[o0 + CritterOutput.Turn] * P.TurnRate * Dt
                          + (rng.NextFloat() - 0.5f) * 2f * P.Wander * Dt;
            float speed = P.MaxSpeed * math.saturate(Output[o0 + CritterOutput.Speed]);

            float2 pos = Pos[i];
            if (speed > 0f)
            {
                float2 next = pos + new float2(math.cos(heading), math.sin(heading)) * speed * Dt;
                if (World.IsLand(next)) pos = next;
                else
                {
                    heading += rng.NextBool() ? math.PI * 0.5f : -math.PI * 0.5f;
                    speed = 0f;
                }
            }

            Pos[i] = pos;
            Heading[i] = heading;
            Speed[i] = speed;

            var genes = new CritterGenes(Genome, i * CritterGenome.Count);
            byte intent = 0;
            if (Output[o0 + CritterOutput.Eat] > 0f && (Sense[s0 + CritterSense.PlantDensity] > 0f || Sense[s0 + CritterSense.FruitDensity] > 0f))
                intent |= CritterIntent.Eat;
            if (Output[o0 + CritterOutput.Attack] > 0f && Target[i] >= 0 && TargetDist[i] <= P.Reach)
                intent |= CritterIntent.Attack;
            if (Output[o0 + CritterOutput.Reproduce] > 0f && Energy[i] >= genes.LitterEnergy)
                intent |= CritterIntent.Reproduce;
            Intent[i] = intent;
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
        public NativeArray<byte>  State;
        public CritterParams P;
        public float Dt;

        public void Execute(int i)
        {
            int g0 = i * CritterGenome.Count;
            float size = math.max(Genome[g0 + CritterGenome.IdxSize], 0.05f);
            float maxAge = math.max(Genome[g0 + CritterGenome.IdxMaxAge], 1f);

            float drain = (P.BasalDrain * size + P.MoveCost * size * Speed[i]) * Dt;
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
