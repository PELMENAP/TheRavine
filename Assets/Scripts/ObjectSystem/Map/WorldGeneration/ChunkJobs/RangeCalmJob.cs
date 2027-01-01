using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace TheRavine.Generator
{
    // Evens the relief of the valley out on the mountain range: its cliffs would open ways through the rock face under the crest.
    // Runs before the erosion. UnexploredRelief in RavineBackdrop.shader mirrors it.
    [BurstCompile(FloatPrecision.Low, FloatMode.Fast, DisableSafetyChecks = true)]
    public struct RangeCalmJob : IJobParallelFor
    {
        private const float Level = 0.2f;
        private const float FootTo = 0.2f;
        private const float BackFrom = 0.93f;

        public NativeArray<float> heights;
        public RavineProfile ravine;
        public float2 origin;
        public float keptShare;

        public void Execute(int i) =>
            heights[i] = math.lerp(heights[i], Level, (1f - keptShare) * Calm(ravine.Blend(ChunkGenerator.CellWorld(origin, i).y)));

        // 0 in the valley and on the plateau, 1 from above the foot of the range to behind its crest.
        public static float Calm(float blend) =>
            math.smoothstep(0f, FootTo, blend) * (1f - math.smoothstep(BackFrom, 1f, blend));
    }
}
