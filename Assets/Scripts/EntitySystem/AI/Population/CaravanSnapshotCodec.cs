using System;
using System.Buffers.Binary;
using Unity.Mathematics;

// The server's picture of the caravans near one client. Everything read from the wire is checked.
public static class CaravanSnapshotCodec
{
    public const string MessageName = "ravine.caravans";
    public const byte   Version     = 2;

    public const int HeaderSize     = 6;
    public const int EntrySize      = 19;
    public const int MaxEntries     = 32;
    public const int MaxMessageSize = HeaderSize + MaxEntries * EntrySize;
    public const float MaxCoordinate = 1.0e7f;
    public const int MinTtlMs       = 100;
    public const int MaxTtlMs       = 60000;

    public struct Entry
    {
        public int Id;
        public float2 Position;
        public float Cargo;
        public CargoKind Kind;
        public byte Guards;
        public byte Pattern;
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
        BinaryPrimitives.WriteInt32LittleEndian(s[4..], BitConverter.SingleToInt32Bits(entry.Position.x));
        BinaryPrimitives.WriteInt32LittleEndian(s[8..], BitConverter.SingleToInt32Bits(entry.Position.y));
        BinaryPrimitives.WriteInt32LittleEndian(s[12..], BitConverter.SingleToInt32Bits(entry.Cargo));
        s[16] = (byte)entry.Kind;
        s[17] = entry.Guards;
        s[18] = entry.Pattern;
    }

    public static bool TryReadEntry(byte[] buffer, int index, out Entry entry)
    {
        ReadOnlySpan<byte> s = buffer.AsSpan(HeaderSize + index * EntrySize, EntrySize);
        entry = new Entry
        {
            Id = BinaryPrimitives.ReadInt32LittleEndian(s),
            Position = new float2(BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(s[4..])),
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(s[8..]))),
            Cargo = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(s[12..])),
            Kind = (CargoKind)s[16],
            Guards = s[17],
            Pattern = s[18],
        };
        return entry.Pattern <= TheRavine.EntitySystem.AI.Colony.ColonyPattern.MaxCode && entry.Id > 0 && (entry.Kind < CargoKind.Count || entry.Kind == CargoKind.Goods) && math.isfinite(entry.Cargo) && entry.Cargo >= 0f &&
            math.all(math.isfinite(entry.Position)) && math.cmax(math.abs(entry.Position)) <= MaxCoordinate;
    }
}
