using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using TheRavine.Base;

public static class AgentVisibilityCuller
{
    public const byte FlagHidden = 0;
    public const byte FlagVisible = 1;
    public const byte FlagOccluded = 2;
    public const byte FlagDistanceCulled = 3;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ClassifyAgent(
        float3 position,
        float radius,
        float footMargin,
        float height,
        in Frustum6 frustum,
        float3 cameraPos,
        float maxPresentationDistSq,
        float hysteresis,
        bool wasVisible,
        out float3 boxMin,
        out float3 boxMax)
    {
        boxMin = new float3(position.x - radius, position.y - footMargin, position.z - radius);
        boxMax = new float3(position.x + radius, position.y + height, position.z + radius);

        if (maxPresentationDistSq > 0f)
        {
            float distSq = math.lengthsq(position - cameraPos);
            float limit = wasVisible ? maxPresentationDistSq * (1f + hysteresis) * (1f + hysteresis) : maxPresentationDistSq;
            if (distSq > limit) return FlagDistanceCulled;
        }

        return frustum.TestAabb(boxMin, boxMax) == FrustumTestResult.Outside ? FlagHidden : FlagVisible;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsLabelNear(float3 agentPos, float3 cameraPos, float labelRadius, float hysteresis, bool wasNear)
    {
        if (!(labelRadius > 0f)) return true;
        float distSq = math.lengthsq(agentPos - cameraPos);
        float limit = wasNear ? labelRadius * (1f + math.max(hysteresis, 0f)) : labelRadius;
        return distSq <= limit * limit;
    }

    [BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
    public struct AgentFrustumJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<float3> Positions;
        [ReadOnly] public NativeArray<int> ManagerIndices;
        [ReadOnly] public NativeArray<byte> WasVisible;
        [WriteOnly] public NativeArray<byte> Results;
        public Frustum6 Frustum;
        public float3 CameraPos;
        public float Radius;
        public float FootMargin;
        public float Height;
        public float MaxDistSq;
        public float Hysteresis;

        public void Execute(int i)
        {
            int slot = ManagerIndices[i];
            if ((uint)slot >= (uint)Positions.Length)
            {
                Results[i] = FlagVisible;
                return;
            }
            Results[i] = ClassifyAgent(
                Positions[slot], Radius, FootMargin, Height,
                in Frustum, CameraPos, MaxDistSq, Hysteresis, WasVisible[i] != 0,
                out _, out _);
        }
    }
}
