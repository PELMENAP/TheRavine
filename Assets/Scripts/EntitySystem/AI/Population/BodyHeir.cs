using Unity.Mathematics;
using UnityEngine;

public struct BodyHeir
{
    public GeneticParameters Genes;
    public float Age;
    public uint MateLoci;
    public int EntityId;
    public int ParentId;
    public int MateId;
    public ColonyState Colony;
    public Vector3 Position;
    public float HealthFraction;
    public float Energy;
    public SkillInheritance Skills;

    public readonly bool Found => EntityId > 0;

    public static bool Prefers(float distanceSq, float age, float bestDistanceSq, float bestAge)
        => distanceSq < bestDistanceSq || (distanceSq == bestDistanceSq && age < bestAge);
}

public struct HeirPreview
{
    public int Descendants;
    public float Distance;
}
