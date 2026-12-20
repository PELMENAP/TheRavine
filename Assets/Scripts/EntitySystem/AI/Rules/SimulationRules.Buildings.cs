using UnityEngine;
using TheRavine.Base;

public sealed partial class SimulationRules
{
    [SerializeField, FrameField] private bool buildingsEnabled;
    [SerializeField, FrameField] private int buildSitesPerColony = 2;
    [SerializeField, FrameField] private int buildingMaxCells = 48;
    [SerializeField, FrameField] private int buildingMaxRadius = 4;
    [SerializeField, FrameField] private int buildingMaxLevels = 3;
    [SerializeField, FrameField] private int buildingSupportSpan = 2;
    [SerializeField, FrameField] private float buildingMaxStep = 0.6f;
    [SerializeField, FrameField] private float buildingWindAngle;
    [SerializeField] private int[] buildingMaterialIds = { 40 };
    [SerializeField, FrameField] private float buildingReach = 3f;
    [SerializeField, FrameField] private float buildingEnergyPerCell = 2f;
    [SerializeField, FrameField] private float buildingCellReward = 0.05f;
    [SerializeField, FrameField] private float buildingSiteSpacing = 12f;
    [SerializeField, FrameField] private float buildingSiteRadius = 24f;
    [SerializeField, FrameField] private float buildingDecaySeconds = 1800f;
    [SerializeField, FrameField] private float buildingRepairFraction = 0.5f;
    [SerializeField, FrameField] private float buildingSweepInterval = 30f;
    [SerializeField, FrameField] private int buildingSweepBudget = 8;
    [SerializeField, FrameField] private float buildingWarmthShield = 0.5f;
    [SerializeField, FrameField] private float buildingRaidShield = 0.5f;
    [SerializeField, FrameField] private float buildingRaidStorageWeight = 0.5f;

    public bool BuildingsEnabled => buildingsEnabled;
    public int BuildingMaterialCount => buildingMaterialIds != null ? buildingMaterialIds.Length : 0;

    public int BuildingMaterial(int index)
        => buildingMaterialIds != null && (uint)index < (uint)buildingMaterialIds.Length ? buildingMaterialIds[index] : 0;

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
    }
}
