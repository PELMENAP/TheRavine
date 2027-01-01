using UnityEngine;
using Unity.Mathematics;

// Craft by likeness of properties (CraftLaw); the recipes are CraftAttractor assets, the materials are fields of ObjectInfo.
public sealed partial class SimulationRules
{
    [Header("Craft")]
    [Tooltip("Off, nobody can make a thing out of others.")]
    [SerializeField, FrameField] private bool craftEnabled = true;
    [SerializeField, FrameField, Range(1, 255)] private int craftMaxUnitsPerPart = 4;
    [SerializeField, FrameField, Min(1)] private int craftMinUnits = 2;
    [Tooltip("The match, as a share, of a mix that lies exactly at the radius of a recipe.")]
    [SerializeField, FrameField, Range(0.01f, 0.99f)] private float craftScrapMatch = 0.45f;
    [Tooltip("The smallest match in percent that gives a thing at all.")]
    [SerializeField, FrameField, Range(1, 100)] private int craftRoughFrom = 45;
    [SerializeField, FrameField, Range(1, 100)] private int craftWorkingFrom = 80;
    [Tooltip("From this match on the thing has no flaw.")]
    [SerializeField, FrameField, Range(1, 100)] private int craftSoundFrom = 95;
    [Tooltip("Flaws are rounded up to a multiple of this, so that things of a kind stack.")]
    [SerializeField, FrameField, Range(1, 50)] private int craftFlawStep = 5;
    [Tooltip("Chance of each unit put in to come back when the attempt gives scrap.")]
    [SerializeField, FrameField, Range(0f, 1f)] private float craftSalvageShare = 0.5f;
    [SerializeField, FrameField, Min(0f)] private float craftEnergyPerUnit = 1f;
    [SerializeField, FrameField, Min(0f)] private float craftSecondsPerUnit = 0.5f;
    [Tooltip("Warmth of the field at the body that counts as a full hearth.")]
    [SerializeField, FrameField, Min(0.001f)] private float craftHearthFull = 8f;
    [SerializeField, FrameField] private MaterialVector craftHearthShift = new(0.10f, 0f, 0.20f, 0f, 0f, 0f);
    [SerializeField, FrameField] private MaterialVector craftFrostShift = new(0.15f, 0f, -0.10f, 0f, 0f, 0f);
    [Tooltip("How long a creature feels its last attempt, fading evenly.")]
    [SerializeField, FrameField, Min(0.001f)] private float craftMemorySeconds = 120f;
    [Tooltip("Paid once per colony and recipe, for the first sound result.")]
    [SerializeField, FrameField, Range(0f, 10f)] private float craftSoundReward = 1f;
    [Tooltip("Paid for a match above the best one of the colony, in proportion to the gain: this much for the whole way from 0 to 100.")]
    [SerializeField, FrameField, Range(0f, 10f)] private float craftGainReward = 1f;

    private void ValidateCraft()
    {
        craftMaxUnitsPerPart = math.clamp(craftMaxUnitsPerPart, 1, byte.MaxValue);
        craftMinUnits = math.max(craftMinUnits, 1);
        craftScrapMatch = craftScrapMatch >= 0.01f ? math.min(craftScrapMatch, 0.99f) : 0.01f;
        craftRoughFrom = math.clamp(craftRoughFrom, 1, 100);
        craftWorkingFrom = math.clamp(craftWorkingFrom, craftRoughFrom, 100);
        craftSoundFrom = math.clamp(craftSoundFrom, craftWorkingFrom, 100);
        craftFlawStep = math.clamp(craftFlawStep, 1, 50);
        craftSalvageShare = craftSalvageShare >= 0f ? math.min(craftSalvageShare, 1f) : 0f;
        if (!(craftEnergyPerUnit >= 0f)) craftEnergyPerUnit = 0f;
        if (!(craftSecondsPerUnit >= 0f)) craftSecondsPerUnit = 0f;
        if (!(craftHearthFull > 0f)) craftHearthFull = 0.001f;
        if (!(craftMemorySeconds > 0f)) craftMemorySeconds = 0.001f;
        craftSoundReward = craftSoundReward >= 0f ? math.min(craftSoundReward, 10f) : 0f;
        craftGainReward = craftGainReward >= 0f ? math.min(craftGainReward, 10f) : 0f;
        if (!craftHearthShift.IsFinite) craftHearthShift = default;
        if (!craftFrostShift.IsFinite) craftFrostShift = default;
    }
}
