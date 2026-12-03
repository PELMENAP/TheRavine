using UnityEngine;
using TheRavine.EntityControl.Virology;

public interface IBreeder
{
    int EntityId { get; }
    ColonyState Colony { get; }
    bool IsWild { get; }
    bool IsAvailable { get; }
    bool Accounted { get; }
    Vector3 Position { get; }
    StatsComponent Stats { get; }
    VirologyComponent Virology { get; }
    GeneticParameters Genes { get; }
    uint MateLoci { get; }
    ulong LineageId { get; }
    float SelectionFitness { get; }
    bool IsCourting { get; }
    float ReproduceEnergyCost { get; }
    float ReproduceHealthCost { get; }
    float DetectionRadius { get; }
}
