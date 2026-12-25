using Unity.Mathematics;

// One unit in the hands of a creature: what it is and in what state. Empty hands are the default. One law for agents and players.
public readonly struct HeldThing
{
    private const CraftChannel BlowChannels = CraftChannel.Life | CraftChannel.Effect | CraftChannel.Cost;
    private const CraftChannel FlameChannels = CraftChannel.Life | CraftChannel.Yield;

    public readonly ObjectInfo Info;
    public readonly ItemQuality Quality;

    public HeldThing(ObjectInfo info, ItemQuality quality)
    {
        Info = info;
        Quality = quality;
    }

    public bool IsFlame => Info != null && Info.EmitsWhenHeld;

    private bool IsWeapon => Info != null && Info.StrikeMul != 1f;

    private float ShareIn(CraftChannel channel, CraftChannel channels)
        => CraftLaw.Loss(Quality.Defect, channels) == channel ? CraftLaw.ShareOf(Quality) : 1f;

    public float StrikeMul => IsWeapon ? math.max(1f + (Info.StrikeMul - 1f) * ShareIn(CraftChannel.Effect, BlowChannels), 0f) : 1f;

    // What a blow costs the body that strikes with it.
    public float StrikeCost(float bare) => IsWeapon ? bare / ShareIn(CraftChannel.Cost, BlowChannels) : bare;

    // Asked once for every blow that landed.
    public bool BlowBreaks(float roll) => Info != null && CraftLaw.Breaks(Info.ExpectedUses, Quality, BlowChannels, roll);

    // Mining has no channel but the life, so every defect wears the tool out sooner.
    public bool MiningBreaks(float roll) => Info != null && CraftLaw.Breaks(Info.ExpectedUses, Quality, CraftChannel.Life, roll);

    public float FlameHeat(float sound) => sound * ShareIn(CraftChannel.Yield, FlameChannels);

    public bool FlameBreaks(float dt, float roll)
        => IsFlame && dt > 0f && CraftLaw.Breaks(Info.FlameSeconds / dt, Quality, FlameChannels, roll);
}
