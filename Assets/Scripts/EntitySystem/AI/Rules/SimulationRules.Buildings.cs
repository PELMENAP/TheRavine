using System;
using UnityEngine;
using TheRavine.Base;

[Serializable]
public struct FounderBuildingEntry
{
    public FounderBuildingTemplate template;
    [Min(0f)] public float weight;
}

public sealed partial class SimulationRules
{
    [SerializeField, FrameField] private bool buildingsEnabled = true;
    [SerializeField, FrameField] private int buildSitesPerColony = 2;
    [SerializeField, FrameField] private int buildingMaxCells = 384;
    [SerializeField, FrameField] private int buildingMaxRadius = 8;
    [SerializeField, FrameField] private int buildingMaxLevels = 12;
    [SerializeField, FrameField] private int buildingSupportSpan = 4;
    [SerializeField, FrameField] private float buildingMaxStep = 1.2f;
    [SerializeField, FrameField] private float buildingWindAngle;
    [SerializeField] private int[] buildingMaterialIds = { 40 };
    [SerializeField] private FounderBuildingEntry[] founderBuildingTemplates = Array.Empty<FounderBuildingEntry>();
    [SerializeField, FrameField] private float buildingReach = 6f;
    [SerializeField, FrameField] private float buildingEnergyPerCell = 2f;
    [SerializeField, FrameField] private float buildingCellReward = 0.05f;
    [SerializeField, FrameField] private float buildingSiteSpacing = 24f;
    [SerializeField, FrameField] private float buildingSiteRadius = 48f;
    [SerializeField, FrameField] private float buildingDecaySeconds = 1800f;
    [SerializeField, FrameField] private float buildingRepairFraction = 0.5f;
    [SerializeField, FrameField] private float buildingSweepInterval = 30f;
    [SerializeField, FrameField] private int buildingSweepBudget = 8;
    [SerializeField, FrameField] private float buildingWarmthShield = 0.5f;
    [SerializeField, FrameField] private float buildingRaidShield = 0.5f;
    [SerializeField, FrameField] private float buildingRaidStorageWeight = 0.5f;
    [SerializeField, FrameField] private float stoneGatherMaxSize = 2f;
    [SerializeField, FrameField] private float stoneDeliveryReward = 0.05f;
    [SerializeField] private float stoneBlocksPerVolume = 0.5f;
    [SerializeField] private int stoneBlockId = 40;
    [SerializeField] private float stoneBlockEnergy = 1f;
    [SerializeField] private float stoneSweepInterval = 10f;
    [SerializeField] private int stoneSweepBudget = 4;
    [SerializeField] private float needsReplicateInterval = 0.5f;

    public bool BuildingsEnabled => buildingsEnabled;
    public int StoneBlockId => stoneBlockId;
    public float StoneBlockEnergy => stoneBlockEnergy;
    public float StoneSweepInterval => stoneSweepInterval;
    public int StoneSweepBudget => stoneSweepBudget;
    public float NeedsReplicateInterval => needsReplicateInterval;

    // Blocks a rock of the given width yields: its volume times the rate.
    public float StoneBlocks(float size) => size * size * size * stoneBlocksPerVolume;

    public int BuildingMaterialCount => buildingMaterialIds != null ? buildingMaterialIds.Length : 0;

    public int BuildingMaterial(int index)
        => buildingMaterialIds != null && (uint)index < (uint)buildingMaterialIds.Length ? buildingMaterialIds[index] : 0;

    // The template of one colony's founders, drawn by weight; none when the list is empty or every weight is zero.
    public FounderBuildingTemplate DrawFounderBuilding()
    {
        var list = founderBuildingTemplates;
        if (list == null) return null;

        float total = 0f;
        for (int i = 0; i < list.Length; i++)
            if (list[i].template != null) total += Mathf.Max(list[i].weight, 0f);
        if (total <= 0f) return null;

        float roll = RavineRandom.RangeFloat(0f, total);
        FounderBuildingTemplate last = null;
        for (int i = 0; i < list.Length; i++)
        {
            if (list[i].template == null || list[i].weight <= 0f) continue;
            last = list[i].template;
            roll -= list[i].weight;
            if (roll < 0f) return last;
        }
        return last;
    }

    public bool IsBuildingMaterial(int objectId)
    {
        if (buildingMaterialIds == null) return false;
        for (int i = 0; i < buildingMaterialIds.Length; i++)
            if (buildingMaterialIds[i] == objectId) return true;
        return false;
    }

    private void ValidateBuildings()
    {
        buildSitesPerColony = Mathf.Clamp(buildSitesPerColony, 0, PopulationSnapshot.MaxSitesPerColony);
        buildingMaxCells = Mathf.Clamp(buildingMaxCells, 1, BlueprintInfo.CellCap);
        buildingMaxRadius = Mathf.Clamp(buildingMaxRadius, 1, BlueprintInfo.RadiusCap);
        buildingMaxLevels = Mathf.Clamp(buildingMaxLevels, 1, ObjectInfo.MaxLevels - 1);
        buildingSupportSpan = Mathf.Clamp(buildingSupportSpan, 0, BlueprintInfo.RadiusCap);
        buildingMaxStep = Mathf.Max(buildingMaxStep, 0f);
        founderBuildingTemplates ??= Array.Empty<FounderBuildingEntry>();
        buildingReach = Mathf.Max(buildingReach, 0f);
        buildingEnergyPerCell = Mathf.Max(buildingEnergyPerCell, 0f);
        buildingCellReward = Mathf.Max(buildingCellReward, 0f);
        buildingSiteSpacing = Mathf.Max(buildingSiteSpacing, 0f);
        buildingSiteRadius = Mathf.Max(buildingSiteRadius, 0f);
        buildingDecaySeconds = Mathf.Max(buildingDecaySeconds, 1f);
        buildingRepairFraction = Mathf.Clamp01(buildingRepairFraction);
        buildingSweepInterval = Mathf.Max(buildingSweepInterval, 0.1f);
        buildingSweepBudget = Mathf.Max(buildingSweepBudget, 1);
        buildingWarmthShield = Mathf.Clamp01(buildingWarmthShield);
        buildingRaidShield = Mathf.Clamp01(buildingRaidShield);
        buildingRaidStorageWeight = Mathf.Clamp01(buildingRaidStorageWeight);
        stoneGatherMaxSize = Mathf.Max(stoneGatherMaxSize, 0f);
        stoneDeliveryReward = Mathf.Max(stoneDeliveryReward, 0f);
        stoneBlocksPerVolume = Mathf.Max(stoneBlocksPerVolume, 0f);
        stoneBlockId = Mathf.Max(stoneBlockId, 0);
        stoneBlockEnergy = Mathf.Max(stoneBlockEnergy, 0f);
        stoneSweepInterval = Mathf.Max(stoneSweepInterval, 0.1f);
        stoneSweepBudget = Mathf.Max(stoneSweepBudget, 1);
        needsReplicateInterval = Mathf.Max(needsReplicateInterval, 0.1f);
    }
}
