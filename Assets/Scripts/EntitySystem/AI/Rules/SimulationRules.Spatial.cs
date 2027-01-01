using UnityEngine;
using TheRavine.Base;
using TheRavine.Generator;

public sealed partial class SimulationRules
{
    [Header("Personal geography")]
    [SerializeField, FrameField] private bool spatialMemoryEnabled = true;
    [SerializeField, FrameField] private bool spatialAdaptiveCapacity = true;
    [SerializeField, FrameField] private bool spatialReinforcement = true;
    [SerializeField, FrameField] private int spatialCapacity = 256;
    [SerializeField, FrameField] private int spatialLandmarks = 16;
    [SerializeField, FrameField] private int spatialEvictionSamples = 8;
    [SerializeField, FrameField] private int spatialHistory = 8;
    [SerializeField, FrameField] private float spatialCellSize = 4f;
    [SerializeField, FrameField] private float spatialMinConfidence = 0.05f;
    [SerializeField, FrameField] private float spatialHalfLife = 600f;
    [SerializeField, FrameField] private float spatialTerrainLife = 1200f;
    [SerializeField, FrameField] private float spatialObstacleLife = 1200f;
    [SerializeField, FrameField] private float spatialRouteLife = 1800f;
    [SerializeField, FrameField] private float spatialFoodLife = 180f;
    [SerializeField, FrameField] private float spatialFuelLife = 300f;
    [SerializeField, FrameField] private float spatialMaterialLife = 600f;
    [SerializeField, FrameField] private float spatialWarmthLife = 120f;
    [SerializeField, FrameField] private float spatialShelterLife = 900f;
    [SerializeField, FrameField] private float spatialDangerLife = 300f;
    [SerializeField, FrameField] private float spatialBlockLife = 15f;
    [SerializeField, FrameField] private float spatialLearning = 0.45f;
    [SerializeField, FrameField] private float spatialVariation = 0.4f;
    [SerializeField, FrameField] private float spatialObservationInterval = 2f;
    [SerializeField, FrameField] private float spatialRetrySeconds = 45f;
    [SerializeField, FrameField] private float spatialAdvice = 0.6f;
    [SerializeField, FrameField] private float spatialHeatScale = 1f;

    [SerializeField, FrameField, Min(0f)] private float spatialSwitchMargin = 0.3f;
    [SerializeField, FrameField, Min(0f)] private float spatialDemandWeight = 3f;
    [SerializeField, FrameField, Min(0f)] private float spatialStoneNeed = 0.4f;

    [Header("Remembered routes")]
    [SerializeField, FrameField] private int spatialLoopLimit = 2;
    [SerializeField, FrameField] private float spatialEscapeWeight = 2f;
    [SerializeField, FrameField] private bool spatialPartialPaths = true;
    [SerializeField, FrameField] private bool spatialSmoothing = true;
    [SerializeField, FrameField] private bool spatialDiagonal = true;
    [SerializeField, FrameField, Min(1)] private int spatialWindowBudget = 4096;
    [SerializeField, FrameField, Min(1)] private int spatialWorkspaces = 32;
    [SerializeField, FrameField, Min(1)] private int spatialUrgentBurst = 3;
    [SerializeField, FrameField] private int spatialExpansions = 32;
    [SerializeField, FrameField] private float spatialHeuristic = 1.2f;
    [SerializeField, FrameField] private float spatialMaxHeuristic = 1.8f;
    [SerializeField, FrameField] private float spatialUnfamiliar = 0.25f;
    [SerializeField, FrameField] private float spatialFamiliar = 0.7f;
    [SerializeField, FrameField] private float spatialReplanSeconds = 2f;
    [SerializeField, FrameField] private float spatialChangeThreshold = 0.3f;
    [SerializeField, FrameField] private float spatialProgressSeconds = 3f;
    [SerializeField, FrameField] private int spatialSmoothingSteps = 4;
    [SerializeField, FrameField] private float spatialProgress = 0.25f;
    [SerializeField, FrameField] private float spatialTerrainCost = 1f;
    [SerializeField, FrameField] private float spatialSlopeCost = 1f;
    [SerializeField, FrameField] private float spatialEnergyCost = 0.5f;
    [SerializeField, FrameField] private float spatialRiskCost = 4f;
    [SerializeField, FrameField] private float spatialColdCost = 0.6f;
    [SerializeField, FrameField] private float spatialUnknownCost = 1.5f;
    [SerializeField, FrameField] private float spatialFailureCost = 5f;
    [SerializeField, FrameField] private float spatialReturnCost = 0.5f;
    [SerializeField, FrameField] private float spatialPersistence = 0.65f;
    [SerializeField, FrameField] private float spatialNovelty = 1f;
    [SerializeField, FrameField] private float spatialRecentPenalty = 2f;
    [SerializeField, FrameField] private float spatialJitter = 0.35f;
    [SerializeField, FrameField] private float spatialIntentSeconds = 4f;

    [SerializeField, FrameField, Min(1)] private int spatialFrontierSamples = 16;
    [SerializeField, FrameField, Min(0f)] private float spatialFrontierInterval = 2f;
    [SerializeField, FrameField, Min(0f)] private float spatialExploreAdvice = 0.25f;

    private void ValidateSpatial()
    {
        spatialCellSize = Mathf.Max(MapGenerator.TerrainScale, spatialCellSize);
        spatialCapacity = Mathf.Clamp(spatialCapacity, 1, PopulationSnapshot.MaxRegions);
        spatialLandmarks = Mathf.Clamp(spatialLandmarks, 1, PopulationSnapshot.MaxLandmarks);
        spatialHistory = Mathf.Clamp(spatialHistory, 1, PopulationSnapshot.MaxLandmarks);
        spatialWindowBudget = Mathf.Max(1, spatialWindowBudget);
        spatialWorkspaces = Mathf.Max(1, spatialWorkspaces);
        spatialUrgentBurst = Mathf.Max(1, spatialUrgentBurst);
        spatialExpansions = Mathf.Max(1, spatialExpansions);
        spatialLoopLimit = Mathf.Max(1, spatialLoopLimit);
        spatialMinConfidence = Mathf.Clamp(spatialMinConfidence, Mathf.Epsilon, 1f);
        spatialUnfamiliar = Mathf.Clamp(spatialUnfamiliar, spatialMinConfidence, 1f);
        spatialFamiliar = Mathf.Clamp(spatialFamiliar, spatialUnfamiliar, 1f);
        spatialMaxHeuristic = Mathf.Max(1f, spatialMaxHeuristic);
        spatialHeuristic = Mathf.Clamp(spatialHeuristic, 1f, spatialMaxHeuristic);
    }
}
