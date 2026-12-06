public static class BirthOutcome
{
    public const byte Born = 0;
    public const byte NotAttempted = 254;
    public const byte None = 255;

    public static byte Failed(ColonyStats.BirthFailure failure) => (byte)((int)failure + 1);

    public static bool TryFailure(byte code, out ColonyStats.BirthFailure failure)
    {
        failure = default;
        if (code == Born || code > (byte)ColonyStats.BirthFailure.Count) return false;
        failure = (ColonyStats.BirthFailure)(code - 1);
        return true;
    }
}
