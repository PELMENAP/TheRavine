using Unity.Mathematics;

public static class BeliefInput
{
    public static float3 ForColony(ColonyState colony, float3 belief)
        => colony != null && colony.Arm == ColonyArm.KnowledgeBlind ? float3.zero : belief;
}
