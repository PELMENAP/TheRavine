using System;
using System.Buffers.Binary;
using Unity.Mathematics;

// Server-to-client snapshot codec for overhead trolleybus carriages. Every byte read from the wire is validated.
public static class TransitSnapshotCodec
{
    public const string MessageName = "ravine.transit";
    public const string NetworkMessageName = "ravine.transit.net";
    public const byte Version = 1;
    public const byte NetworkVersion = 1;

    public const int HeaderSize = 6;
    public const int EntrySize = 16;
    public const int MaxEntries = 64;
    public const int MaxMessageSize = HeaderSize + MaxEntries * EntrySize;
    public const int NetworkHeaderSize = 10;
    public const int NetworkEntrySize = 20;
    public const int MaxNetworkSize = NetworkHeaderSize + SimulationRules.MaxTransitStops * NetworkEntrySize;
    public const float MaxCoordinate = 1.0e7f;
    public const int MinTtlMs = 100;
    public const int MaxTtlMs = 60000;
    public const int MaxSpanIndex = 1_000_000;
    public const int MaxSlotCount = 64;

    public static int WriteNetwork(byte[] buffer, TransitNetwork network, int revision, bool seeded)
    {
        int count = network != null ? math.min(network.StopCount, SimulationRules.MaxTransitStops) : 0;
        buffer[0] = NetworkVersion;
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(1), math.max(revision, 0));
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(5), count);
        buffer[9] = seeded ? (byte)1 : (byte)0;

        for (int i = 0; i < count; i++)
        {
            ref readonly TransitNetwork.Stop stop = ref network.GetStop(i);
            Span<byte> s = buffer.AsSpan(NetworkHeaderSize + i * NetworkEntrySize, NetworkEntrySize);
            BinaryPrimitives.WriteInt32LittleEndian(s, stop.ColonyId);
            BinaryPrimitives.WriteInt32LittleEndian(s[4..], BitConverter.SingleToInt32Bits(stop.Position.x));
            BinaryPrimitives.WriteInt32LittleEndian(s[8..], BitConverter.SingleToInt32Bits(stop.Position.y));
            BinaryPrimitives.WriteInt32LittleEndian(s[12..], BitConverter.SingleToInt32Bits(stop.Position.z));
            BinaryPrimitives.WriteInt32LittleEndian(s[16..], stop.LoopOrder);
        }
        return NetworkHeaderSize + count * NetworkEntrySize;
    }

    public static bool TryReadNetwork(byte[] buffer, int length, out int revision, out TheRavine.Base.TransitSave save)
    {
        revision = 0;
        save = null;
        if (buffer == null || length < NetworkHeaderSize || length > buffer.Length || buffer[0] != NetworkVersion) return false;
        revision = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(1));
        int count = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(5));
        byte seeded = buffer[9];
        if (revision < 0 || count < 0 || count > SimulationRules.MaxTransitStops || seeded > 1) return false;
        if (length != NetworkHeaderSize + count * NetworkEntrySize) return false;

        var stops = new TheRavine.Base.TransitStopSave[count];
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> s = buffer.AsSpan(NetworkHeaderSize + i * NetworkEntrySize, NetworkEntrySize);
            int colonyId = BinaryPrimitives.ReadInt32LittleEndian(s);
            float x = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(s[4..]));
            float y = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(s[8..]));
            float z = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(s[12..]));
            int order = BinaryPrimitives.ReadInt32LittleEndian(s[16..]);
            if (colonyId <= 0 || order < 0 || order >= count) return false;
            if (!math.isfinite(x) || !math.isfinite(y) || !math.isfinite(z)) return false;
            if (math.abs(x) > MaxCoordinate || math.abs(y) > MaxCoordinate || math.abs(z) > MaxCoordinate) return false;
            for (int j = 0; j < i; j++)
                if (stops[j].colonyId == colonyId) return false;
            stops[i] = new TheRavine.Base.TransitStopSave { colonyId = colonyId, x = x, y = y, z = z, loopOrder = order };
        }

        save = new TheRavine.Base.TransitSave
        {
            version = TheRavine.Base.TransitSave.CurrentVersion,
            seeded = seeded == 1,
            stops = stops,
        };
        return true;
    }

    public struct Entry
    {
        public int Id;
        public int SpanIndex;
        public float U;
        public bool Dwell;
        public byte PassengerCount;
        public byte CargoCount;
    }

    public static void WriteHeader(byte[] buffer, int count, int ttlMs)
    {
        buffer[0] = Version;
        buffer[1] = (byte)count;
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(2), math.clamp(ttlMs, MinTtlMs, MaxTtlMs));
    }

    public static bool TryReadHeader(byte[] buffer, int length, out int count, out int ttlMs)
    {
        count = ttlMs = 0;
        if (buffer == null || length < HeaderSize || length > buffer.Length || buffer[0] != Version) return false;
        count = buffer[1];
        ttlMs = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(2));
        return count <= MaxEntries && length == HeaderSize + count * EntrySize && ttlMs >= MinTtlMs && ttlMs <= MaxTtlMs;
    }

    public static void WriteEntry(byte[] buffer, int index, in Entry entry)
    {
        Span<byte> s = buffer.AsSpan(HeaderSize + index * EntrySize, EntrySize);
        BinaryPrimitives.WriteInt32LittleEndian(s, entry.Id);
        BinaryPrimitives.WriteInt32LittleEndian(s[4..], entry.SpanIndex);
        BinaryPrimitives.WriteInt32LittleEndian(s[8..], BitConverter.SingleToInt32Bits(entry.U));
        s[12] = entry.Dwell ? (byte)1 : (byte)0;
        s[13] = entry.PassengerCount;
        s[14] = entry.CargoCount;
        s[15] = 0;
    }

    public static bool TryReadEntry(byte[] buffer, int index, out Entry entry)
    {
        entry = default;
        if (buffer == null) return false;
        int offset = HeaderSize + index * EntrySize;
        if (offset < HeaderSize || offset + EntrySize > buffer.Length) return false;

        ReadOnlySpan<byte> s = buffer.AsSpan(offset, EntrySize);
        byte dwell = s[12];
        byte passengers = s[13];
        byte cargo = s[14];
        byte reserved = s[15];
        if (dwell > 1 || reserved != 0 || passengers > MaxSlotCount || cargo > MaxSlotCount) return false;

        entry = new Entry
        {
            Id = BinaryPrimitives.ReadInt32LittleEndian(s),
            SpanIndex = BinaryPrimitives.ReadInt32LittleEndian(s[4..]),
            U = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(s[8..])),
            Dwell = dwell == 1,
            PassengerCount = passengers,
            CargoCount = cargo,
        };
        return entry.Id > 0 &&
               entry.SpanIndex >= 0 && entry.SpanIndex <= MaxSpanIndex &&
               math.isfinite(entry.U) && entry.U >= 0f && entry.U <= 1f;
    }
}
