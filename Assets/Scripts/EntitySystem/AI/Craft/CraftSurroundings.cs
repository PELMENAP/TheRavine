using Unity.Mathematics;

// How strongly each of the surroundings is at a body, a byte for each: what the server tells the owner, who has no warmth field.
public readonly struct CraftSurroundings
{
    public readonly ushort Bits;

    public CraftSurroundings(ushort bits) => Bits = bits;

    public CraftSurroundings(float warmth, float winter, in SimulationRules.RulesFrame r)
        => Bits = (ushort)(Pack(CraftLaw.AmbientStrength(CraftAmbient.Hearth, warmth, winter, in r)) |
            Pack(CraftLaw.AmbientStrength(CraftAmbient.Frost, warmth, winter, in r)) << 8);

    // 0..1, and 0 for no surroundings at all.
    public float Of(CraftAmbient ambient) => ambient switch
    {
        CraftAmbient.Hearth => (Bits & byte.MaxValue) / (float)byte.MaxValue,
        CraftAmbient.Frost => (Bits >> 8) / (float)byte.MaxValue,
        _ => 0f,
    };

    // Rounded up: what is there at all is told, for the server accepts it.
    private static int Pack(float strength) => strength > 0f ? (int)math.ceil(math.min(strength, 1f) * byte.MaxValue) : 0;
}
