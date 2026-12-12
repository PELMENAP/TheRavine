using Unity.Mathematics;

public static class ColonyPhenotype
{
    public const int NoColony = -1;
    public const int AgeSteps = 20;
    public const float WeatherStart = 0.35f;
    public const float WeatherFull = 0.95f;

    private const float AshWeight = 0.9f;
    private const int CodeTableSize = 100;
    private const int BucketBits = 5;
    private const int BucketMask = (1 << BucketBits) - 1;
    private const string NoCode = "--";

    public static readonly float3 Stone = new(0.62f, 0.61f, 0.58f);
    public static readonly float3 AshSlate = new(0.50f, 0.52f, 0.54f);

    private static readonly float3[] Palette =
    {
        new(0.78f, 0.58f, 0.28f),
        new(0.52f, 0.60f, 0.68f),
        new(0.78f, 0.55f, 0.46f),
        new(0.38f, 0.68f, 0.60f),
        new(0.70f, 0.54f, 0.38f),
        new(0.56f, 0.66f, 0.46f),
        new(0.86f, 0.50f, 0.38f),
        new(0.44f, 0.56f, 0.80f),
    };

    private static readonly string[] Hexes = BuildHexes();
    private static readonly string[] Codes = BuildCodes();

    public static int PaletteSize => Palette.Length;

    public static float3 Mineral(int colonyId) => colonyId < 0 ? Stone : Palette[PaletteIndex(colonyId)];

    public static float Weathering(float ageFraction)
    {
        if (!math.isfinite(ageFraction)) return 0f;
        float t = math.saturate((ageFraction - WeatherStart) / (WeatherFull - WeatherStart));
        return t * t * (3f - 2f * t);
    }

    public static float3 Weather(float3 rgb, float ageFraction) => math.lerp(rgb, AshSlate, Weathering(ageFraction) * AshWeight);

    public static float3 Tint(int colonyId, float ageFraction) => Weather(Mineral(colonyId), ageFraction);

    public static int AgeBucket(float ageFraction)
        => math.min((int)(Saturate(ageFraction) * AgeSteps), AgeSteps - 1);

    public static float AgeOfBucket(int bucket) => (math.clamp(bucket, 0, AgeSteps - 1) + 0.5f) / AgeSteps;

    public static int TintKey(int colonyId, float ageFraction)
        => (math.max(colonyId, NoColony) + 1 << BucketBits) | AgeBucket(ageFraction);

    public static int KeyColony(int key) => (key >> BucketBits) - 1;

    public static float KeyAge(int key) => AgeOfBucket(key & BucketMask);

    public static string Hex(int colonyId) => colonyId < 0 ? Hexes[Palette.Length] : Hexes[PaletteIndex(colonyId)];

    public static string Code(int colonyId)
    {
        if (colonyId < 0) return NoCode;
        return colonyId < CodeTableSize ? Codes[colonyId] : colonyId.ToString();
    }

    private static int PaletteIndex(int colonyId)
    {
        int n = Palette.Length;
        return ((colonyId - 1) % n + n) % n;
    }

    private static float Saturate(float value) => math.isfinite(value) ? math.saturate(value) : 0f;

    private static string[] BuildHexes()
    {
        var hexes = new string[Palette.Length + 1];
        for (int i = 0; i < Palette.Length; i++) hexes[i] = ToHex(Palette[i]);
        hexes[Palette.Length] = ToHex(Stone);
        return hexes;
    }

    private static string[] BuildCodes()
    {
        var codes = new string[CodeTableSize];
        for (int i = 0; i < codes.Length; i++) codes[i] = i.ToString("00");
        return codes;
    }

    private static string ToHex(float3 rgb)
    {
        int3 c = (int3)math.round(math.saturate(rgb) * 255f);
        return "#" + c.x.ToString("X2") + c.y.ToString("X2") + c.z.ToString("X2");
    }
}
