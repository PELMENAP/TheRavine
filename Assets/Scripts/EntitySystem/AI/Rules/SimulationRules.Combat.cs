using UnityEngine;
using Unity.Mathematics;

// Meeting a blow: the same stances for every creature. A blow itself is in SimulationRules.Movement (dash) and EntityTuning (attack).
public sealed partial class SimulationRules
{
    [Header("Combat")]
    [Tooltip("Agents meet blows as well: a stalker guards, an ambusher dodges while its next strike is not ready.")]
    [SerializeField, FrameField] private bool agentStancesEnabled = true;
    [SerializeField, FrameField, Range(0f, 1f)] private float guardDamageMul = 0.5f;
    [SerializeField, FrameField, Min(0f)] private float guardSeconds = 1f;
    [SerializeField, FrameField, Min(0f)] private float guardEnergyCost = 4f;
    [SerializeField, FrameField, Range(0f, 1f)] private float dodgeChance = 0.6f;
    [SerializeField, FrameField, Min(1f)] private float dodgeFailMul = 1.5f;
    [SerializeField, FrameField, Min(0f)] private float dodgeSeconds = 0.7f;
    [SerializeField, FrameField, Min(0f)] private float dodgeEnergyCost = 3f;
    [Tooltip("Seconds from raising a stance until the next one.")]
    [SerializeField, FrameField, Min(0f)] private float stanceCooldown = 1.5f;
    [Tooltip("Full angle in front of the aim in which a body that picks its target by direction can strike.")]
    [SerializeField, Range(10f, 360f)] private float strikeArcDegrees = 120f;

    public float StrikeArcDegrees => strikeArcDegrees;

    private void ValidateCombat()
    {
        guardDamageMul = math.saturate(guardDamageMul);
        guardSeconds = math.max(guardSeconds, 0f);
        guardEnergyCost = math.max(guardEnergyCost, 0f);
        dodgeChance = math.saturate(dodgeChance);
        dodgeFailMul = math.max(dodgeFailMul, 1f);
        dodgeSeconds = math.max(dodgeSeconds, 0f);
        dodgeEnergyCost = math.max(dodgeEnergyCost, 0f);
        stanceCooldown = math.max(stanceCooldown, 0f);
        strikeArcDegrees = math.clamp(strikeArcDegrees, 10f, 360f);
    }
}
