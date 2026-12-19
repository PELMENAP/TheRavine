using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Biosphere
{
    // One chunk's chemistry: reactions in place, diffusion Current -> Spare, exchange on Spare. BiosphereStepJob calls Step per slot.
    public static unsafe class ChemistryKernels
    {
        public static void React(in ChemistryView chem, float* amounts, int cells, float dt, float minExtent)
        {
            if (chem.Environmental.Length == 0) return;
            int channels = chem.Channels;
            for (int c = 0; c < cells; c++)
                ChemistryMath.React(chem.Environmental, amounts, c * channels, dt, minExtent);
        }

        public static void Diffuse(in ChemistryView chem, float* read, float* write, int side, float dt)
        {
            int channels = chem.Channels;
            if (side <= 0 || channels <= 0) return;

            if (side == 1)
            {
                for (int ch = 0; ch < channels; ch++) write[ch] = read[ch];
                return;
            }

            const int StackCap = 16;
            if (channels > StackCap)
            {
                DiffuseScalar(in chem, read, write, side, channels, dt);
                return;
            }

            float* ks = stackalloc float[StackCap];
            for (int ch = 0; ch < channels; ch++)
                ks[ch] = math.min(0.25f, chem.Diffusion[ch] * dt);

            int row = side * channels;
            int last = side - 1;

            // Interior cells: branchless 4-neighbour stencil.
            for (int z = 1; z < last; z++)
            {
                int zBase = z * row;
                for (int x = 1; x < last; x++)
                {
                    int o = zBase + x * channels;
                    for (int ch = 0; ch < channels; ch++)
                    {
                        int i = o + ch;
                        float v = read[i];
                        float acc = read[i - channels] + read[i + channels] + read[i - row] + read[i + row] - 4f * v;
                        write[i] = v + ks[ch] * acc;
                    }
                }
            }

            // Border rows (z = 0 and z = last).
            int bottomBase = last * row;
            for (int x = 0; x < side; x++)
            {
                bool hasLeft = x > 0;
                bool hasRight = x < last;
                int xOff = x * channels;
                DiffuseBorderCell(read, write, ks, channels, row, xOff, hasLeft, hasRight, false, true);
                DiffuseBorderCell(read, write, ks, channels, row, bottomBase + xOff, hasLeft, hasRight, true, false);
            }

            // Remaining border columns (x = 0 and x = last for interior rows).
            int rightOff = last * channels;
            for (int z = 1; z < last; z++)
            {
                int zBase = z * row;
                DiffuseBorderCell(read, write, ks, channels, row, zBase, false, true, true, true);
                DiffuseBorderCell(read, write, ks, channels, row, zBase + rightOff, true, false, true, true);
            }
        }

        private static void DiffuseBorderCell(float* read, float* write, float* ks, int channels, int row, int o,
            bool hasLeft, bool hasRight, bool hasUp, bool hasDown)
        {
            for (int ch = 0; ch < channels; ch++)
            {
                int i = o + ch;
                float v = read[i];
                float acc = 0f;
                if (hasLeft)  acc += read[i - channels] - v;
                if (hasRight) acc += read[i + channels] - v;
                if (hasUp)    acc += read[i - row] - v;
                if (hasDown)  acc += read[i + row] - v;
                write[i] = v + ks[ch] * acc;
            }
        }

        private static void DiffuseScalar(in ChemistryView chem, float* read, float* write, int side, int channels, float dt)
        {
            int row = side * channels;
            for (int z = 0; z < side; z++)
            for (int x = 0; x < side; x++)
            {
                int o = (z * side + x) * channels;
                for (int ch = 0; ch < channels; ch++)
                {
                    float k = math.min(0.25f, chem.Diffusion[ch] * dt);
                    int   i = o + ch;
                    float v = read[i];
                    float acc = 0f;
                    if (x > 0)        acc += read[i - channels] - v;
                    if (x < side - 1) acc += read[i + channels] - v;
                    if (z > 0)        acc += read[i - row] - v;
                    if (z < side - 1) acc += read[i + row] - v;
                    write[i] = v + k * acc;
                }
            }
        }

        public static bool Exchange(in ChemistryView chem, float* amounts, int cells, float dt, bool checkUniform = false)
        {
            int channels = chem.Channels;
            int substances = chem.Substances;
            for (int c = 0; c < cells; c++)
            {
                int o = c * channels;
                for (int s = 0; s < substances; s++)
                    amounts[o + s] += (chem.Reference[s] - amounts[o + s]) * math.saturate(chem.Exchange[s] * dt);
                for (int m = 0; m < chem.Morphogens; m++)
                    amounts[o + substances + m] *= math.exp(-chem.Decay[m] * dt);

                // Only on extinction. Stop comparing at the first differing bit, including morphogens.
                if (checkUniform && c != 0)
                    checkUniform = UnsafeUtility.MemCmp(amounts, amounts + o, channels * sizeof(float)) == 0;
            }
            return checkUniform;
        }

        public static void StepUniform(in ChemistryView chem, float* current, float* spare, float dt, float minExtent)
        {
            React(in chem, current, 1, dt, minExtent);
            if (current != spare) UnsafeUtility.MemCpy(spare, current, chem.Channels * sizeof(float));
            Exchange(in chem, spare, 1, dt);
        }

        public static void Step(in ChemistryView chem, NativeArray<float> current, NativeArray<float> spare, int side, float dt, float minExtent, bool exchange)
            => Step(in chem, (float*)current.GetUnsafePtr(), (float*)spare.GetUnsafePtr(), side, dt, minExtent, exchange);

        public static bool Step(in ChemistryView chem, float* current, float* spare, int side, float dt, float minExtent, bool exchange, bool checkUniform = false)
        {
            int cells = side * side;
            React(in chem, current, cells, dt, minExtent);
            Diffuse(in chem, current, spare, side, dt);
            return exchange && Exchange(in chem, spare, cells, dt, checkUniform);
        }
    }

    // Single-field diffusion for ChemistryField.ScheduleDiffusion (tests of the diffusion alone).
    [BurstCompile(FloatMode = FloatMode.Fast)]
    public unsafe struct ChemistryDiffusionJob : IJob
    {
        public ChemistryView Chem;
        [ReadOnly] public NativeArray<float> Read;
        [WriteOnly] public NativeArray<float> Write;
        public int   Side;
        public float Dt;

        public void Execute()
            => ChemistryKernels.Diffuse(in Chem, (float*)Read.GetUnsafeReadOnlyPtr(), (float*)Write.GetUnsafePtr(), Side, Dt);
    }
}
