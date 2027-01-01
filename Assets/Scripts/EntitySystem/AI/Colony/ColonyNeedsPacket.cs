using Unity.Mathematics;
using Unity.Netcode;

// The reading as it travels to its owner: rounded to a quantum, so a reading that did not change by one quantum is not sent again.
public struct ColonyNeedsPacket : INetworkSerializable
{
    public byte Flags;
    public byte TaskKind;
    public ushort SiteMissing;
    public float OriginX, OriginZ;
    public float TaskX, TaskZ, TaskDistance, TaskBudget, TaskSecondsLeft;
    public float SiteX, SiteZ, SiteDistance, SiteEnclosure;
    public float TargetX, TargetZ;

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref Flags);
        serializer.SerializeValue(ref TaskKind);
        serializer.SerializeValue(ref SiteMissing);
        serializer.SerializeValue(ref OriginX);
        serializer.SerializeValue(ref OriginZ);
        serializer.SerializeValue(ref TaskX);
        serializer.SerializeValue(ref TaskZ);
        serializer.SerializeValue(ref TaskDistance);
        serializer.SerializeValue(ref TaskBudget);
        serializer.SerializeValue(ref TaskSecondsLeft);
        serializer.SerializeValue(ref SiteX);
        serializer.SerializeValue(ref SiteZ);
        serializer.SerializeValue(ref SiteDistance);
        serializer.SerializeValue(ref SiteEnclosure);
        serializer.SerializeValue(ref TargetX);
        serializer.SerializeValue(ref TargetZ);
    }
}

public static class ColonyNeedsCodec
{
    public const float PositionStep = 0.25f;
    public const float DistanceStep = 0.5f;
    public const float SecondsStep = 1f;
    public const float ShareStep = 0.05f;
    public const float MaxCoordinate = 1e7f;
    public const float MaxDistance = 1e5f;
    public const float MaxSeconds = 1e5f;

    private static float Round(float value, float step) => math.round(value / step) * step;

    // The reading with every number rounded to its quantum; what the owner would see.
    public static ColonyNeedsReading Quantize(in ColonyNeedsReading source)
    {
        ColonyNeedsReading q = source;
        q.Flags = (byte)(source.Flags & ColonyNeedsReading.WireMask);
        q.Origin = Round(source.Origin, PositionStep);
        q.TaskPosition = Round(source.TaskPosition, PositionStep);
        q.TaskDistance = Round(source.TaskDistance, DistanceStep);
        q.TaskBudget = Round(source.TaskBudget, ShareStep);
        q.TaskSecondsLeft = Round(source.TaskSecondsLeft, SecondsStep);
        q.SitePosition = Round(source.SitePosition, PositionStep);
        q.SiteTarget = Round(source.SiteTarget, PositionStep);
        q.SiteDistance = Round(source.SiteDistance, DistanceStep);
        q.SiteEnclosure = Round(source.SiteEnclosure, ShareStep);
        return q;
    }

    private static float2 Round(float2 value, float step) => new(Round(value.x, step), Round(value.y, step));

    public static bool Same(in ColonyNeedsReading a, in ColonyNeedsReading b)
        => a.Flags == b.Flags && a.TaskKind == b.TaskKind && a.SiteMissing == b.SiteMissing
        && math.all(a.Origin == b.Origin) && math.all(a.TaskPosition == b.TaskPosition) && a.TaskDistance == b.TaskDistance
        && a.TaskBudget == b.TaskBudget && a.TaskSecondsLeft == b.TaskSecondsLeft
        && math.all(a.SitePosition == b.SitePosition) && math.all(a.SiteTarget == b.SiteTarget)
        && a.SiteDistance == b.SiteDistance && a.SiteEnclosure == b.SiteEnclosure;

    // False when a number is not finite or out of range; the server never sends such a reading.
    public static bool TryEncode(in ColonyNeedsReading reading, out ColonyNeedsPacket packet)
    {
        packet = default;
        ColonyNeedsReading q = Quantize(in reading);
        if (!IsValid(in q)) return false;

        packet = new ColonyNeedsPacket
        {
            Flags = q.Flags,
            TaskKind = (byte)q.TaskKind,
            SiteMissing = (ushort)q.SiteMissing,
            OriginX = q.Origin.x, OriginZ = q.Origin.y,
            TaskX = q.TaskPosition.x, TaskZ = q.TaskPosition.y,
            TaskDistance = q.TaskDistance, TaskBudget = q.TaskBudget, TaskSecondsLeft = q.TaskSecondsLeft,
            SiteX = q.SitePosition.x, SiteZ = q.SitePosition.y,
            SiteDistance = q.SiteDistance, SiteEnclosure = q.SiteEnclosure,
            TargetX = q.SiteTarget.x, TargetZ = q.SiteTarget.y,
        };
        return true;
    }

    // The owner's side: every field is checked; a packet that fails is dropped.
    public static bool TryDecode(in ColonyNeedsPacket packet, out ColonyNeedsReading reading)
    {
        reading = default;
        if ((packet.Flags & ~ColonyNeedsReading.WireMask) != 0) return false;
        if (packet.SiteMissing > BlueprintInfo.CellCap) return false;

        var candidate = new ColonyNeedsReading
        {
            Flags = packet.Flags,
            TaskKind = (TaskKind)packet.TaskKind,
            SiteMissing = packet.SiteMissing,
            Origin = new float2(packet.OriginX, packet.OriginZ),
            TaskPosition = new float2(packet.TaskX, packet.TaskZ),
            TaskDistance = packet.TaskDistance,
            TaskBudget = packet.TaskBudget,
            TaskSecondsLeft = packet.TaskSecondsLeft,
            SitePosition = new float2(packet.SiteX, packet.SiteZ),
            SiteTarget = new float2(packet.TargetX, packet.TargetZ),
            SiteDistance = packet.SiteDistance,
            SiteEnclosure = packet.SiteEnclosure,
        };
        if (!IsValid(in candidate)) return false;
        reading = candidate;
        return true;
    }

    public static bool IsValid(in ColonyNeedsReading r)
    {
        if ((r.Flags & ~ColonyNeedsReading.WireMask) != 0) return false;
        if (r.HasTask != ColonyTaskBoard.IsKind((byte)r.TaskKind)) return false;
        if (r.HasTarget && !r.HasSite) return false;
        if ((uint)r.SiteMissing > BlueprintInfo.CellCap) return false;
        return Coordinate(r.Origin) && Coordinate(r.TaskPosition) && Coordinate(r.SitePosition) && Coordinate(r.SiteTarget)
            && Within(r.TaskDistance, MaxDistance) && Within(r.SiteDistance, MaxDistance) && Within(r.TaskSecondsLeft, MaxSeconds)
            && Within(r.TaskBudget, 1f) && Within(r.SiteEnclosure, 1f);
    }

    private static bool Coordinate(float2 p) => math.isfinite(p.x) && math.isfinite(p.y) && math.abs(p.x) <= MaxCoordinate && math.abs(p.y) <= MaxCoordinate;

    private static bool Within(float value, float max) => math.isfinite(value) && value >= 0f && value <= max;
}
