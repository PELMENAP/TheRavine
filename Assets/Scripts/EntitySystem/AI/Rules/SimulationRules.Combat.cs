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
    [Tooltip("Initial horizontal push speed on a landed blow, scaled by BlowResult.Factor.")]
    [SerializeField, FrameField, Min(0f)] private float blowKnockbackSpeed = 12f;
    [Tooltip("Seconds over which blow knockback decays linearly to zero.")]
    [SerializeField, FrameField, Min(0f)] private float blowKnockbackSeconds = 0.25f;
    [Tooltip("Full angle in front of the aim in which a body that picks its target by direction can strike.")]
    [SerializeField, Range(10f, 360f)] private float strikeArcDegrees = 120f;

    [Tooltip("Way of a player's lunge along the ground, if no target is met before. An agent dashes until it is in range, for at most the time of dashDistance and dashRecovery.")]
    [SerializeField, Min(0f)] private float lungeDistance = 14f;

    [Header("Charge of a blow")]
    [Tooltip("The time a blow was held decides its strength, for players and agents. Off: every blow has the plain strength.")]
    [SerializeField] private bool strikeChargeEnabled = true;
    [SerializeField, Min(0f)] private float chargeMinMul = 0.7f;
    [SerializeField, Min(0f)] private float chargeMaxMul = 1.5f;
    [SerializeField] private ChargeCurve strikeCharge = new(ChargeShape.Hill, 1.2f, 0.55f, 0.35f);
    [SerializeField] private ChargeCurve dashCharge = new(ChargeShape.Spike, 0.9f, 0.75f, 0.12f);
    [Tooltip("With a weapon in the hands.")]
    [SerializeField] private ChargeCurve weaponStrikeCharge = new(ChargeShape.TwoHills, 1.8f, 0.8f, 0.1f);
    [SerializeField] private ChargeCurve weaponDashCharge = new(ChargeShape.Waves, 1.4f, 0.6f, 0.22f);

    public float StrikeArcDegrees => strikeArcDegrees;
    public float LungeDistance => lungeDistance;
    public bool StrikeChargeEnabled => strikeChargeEnabled;
    public float ChargeMinMul => chargeMinMul;
    public float ChargeMaxMul => chargeMaxMul;
    public ChargeCurve ChargeOf(bool dashed, bool weapon)
        => dashed ? weapon ? weaponDashCharge : dashCharge : weapon ? weaponStrikeCharge : strikeCharge;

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
        blowKnockbackSpeed = math.max(blowKnockbackSpeed, 0f);
        blowKnockbackSeconds = math.max(blowKnockbackSeconds, 0f);
        lungeDistance = math.max(lungeDistance, 0f);
        chargeMinMul = math.max(chargeMinMul, 0f);
        chargeMaxMul = math.max(chargeMaxMul, chargeMinMul);
        strikeCharge = strikeCharge.Validated();
        dashCharge = dashCharge.Validated();
        weaponStrikeCharge = weaponStrikeCharge.Validated();
        weaponDashCharge = weaponDashCharge.Validated();
        strikeArcDegrees = math.clamp(strikeArcDegrees, 10f, 360f);
    }
}
