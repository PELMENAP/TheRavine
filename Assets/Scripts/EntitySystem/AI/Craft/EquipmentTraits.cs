using Unity.Mathematics;

// Combined physical traits and viewer-only optics/UI unlocks of worn equipment.
// Shared math for every creature (player and agents alike). Zero allocation, no per-unit wear counters.
public struct EquipmentLoadout
{
    private const CraftChannel WearChannels = CraftChannel.Life | CraftChannel.Effect;

    public float ColdDrainMul;
    public float DamageMul;
    public float ToxinMul;
    public float CompactionPenaltyMul;
    public float CameraDistanceDelta;
    public float CameraFovDelta;
    public uint UnlockedUiMask;

    public static EquipmentLoadout Neutral => new()
    {
        ColdDrainMul = 1f,
        DamageMul = 1f,
        ToxinMul = 1f,
        CompactionPenaltyMul = 1f,
    };

    public readonly bool Unlocks(int uiElementIndex)
        => (uint)uiElementIndex < 32u && (UnlockedUiMask & (1u << uiElementIndex)) != 0u;

    public void Accumulate(in HeldThing piece)
    {
        ObjectInfo info = piece.Info;
        if (info == null) return;
        float share = CraftLaw.Loss(piece.Quality.Defect, WearChannels) == CraftChannel.Effect
            ? CraftLaw.ShareOf(piece.Quality)
            : 1f;

        ColdDrainMul *= math.max(math.lerp(1f, info.ColdDrainMul, share), 0f);
        DamageMul *= math.clamp(math.lerp(1f, info.DamageMitigation, share), 0f, 1f);
        ToxinMul *= math.clamp(math.lerp(1f, info.ToxinMul, share), 0f, 1f);
        CompactionPenaltyMul *= math.clamp(math.lerp(1f, info.CompactionSpeedMul, share), 0f, 1f);
        CameraDistanceDelta += info.CameraDistanceDelta * share;
        CameraFovDelta += info.CameraFovDelta * share;

        int unlock = info.UiUnlockElement;
        if ((uint)unlock < 32u) UnlockedUiMask |= 1u << unlock;
    }

    public static EquipmentLoadout Combine(System.ReadOnlySpan<HeldThing> worn)
    {
        EquipmentLoadout result = Neutral;
        for (int i = 0; i < worn.Length; i++) result.Accumulate(in worn[i]);
        return result;
    }

    // Probabilistic wear per hit, scaled by CraftLaw flaw share (no per-unit counters).
    public static bool HitBreaks(in HeldThing piece, float roll)
    {
        if (piece.Info == null || !(piece.Info.WearPerHit > 0f)) return false;
        return CraftLaw.Breaks(1f / piece.Info.WearPerHit, piece.Quality, CraftChannel.Life, roll);
    }

    // Probabilistic wear per cold-exposure step, scaled by dt and CraftLaw flaw share.
    public static bool ColdBreaks(in HeldThing piece, float dt, float roll)
    {
        if (piece.Info == null || !(piece.Info.WearPerColdTick > 0f) || !(dt > 0f)) return false;
        float expectedSteps = 1f / math.max(piece.Info.WearPerColdTick * dt, 1e-6f);
        return CraftLaw.Breaks(expectedSteps, piece.Quality, CraftChannel.Life, roll);
    }
}
