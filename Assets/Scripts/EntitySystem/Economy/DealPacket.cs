using System;
using System.IO;
using Unity.Mathematics;

using TheRavine.Events;

public enum DealRowKind : byte { Bounty, LessonOffer, Lesson, NewsOffer, NewsSale, Caravan, CaravanQuote, Loan, Borrower, Count }

[Flags]
public enum DealFlags : byte { None = 0, Own = 1, CanAct = 2, Returning = 4 }

// One line of a deals list. The kind says what the numbers mean; see DealDesk.
public struct DealRow
{
    public DealRowKind Kind;
    public DealFlags Flags;
    public int Id;
    public int Party;
    public int Subject;
    public int Aux;
    public float Value;
    public float Score;
    public long Amount;
    // What returns to whoever paid when the deal fails.
    public long Back;
    public float Seconds;
    public float X;
    public float Z;
}

// What one tab of the deals shows to one player.
public sealed class DealPacket
{
    public const byte Version = 1;
    public const int MaxRows = 64;
    private const int RowBytes = 54;
    public const int MaxBytes = 16 + MaxRows * RowBytes;

    public DealTab Tab;
    public long Balance;
    public readonly DealRow[] Rows = new DealRow[MaxRows];
    public int Count;

    public void Reset(DealTab tab, long balance)
    {
        Tab = tab;
        Balance = balance;
        Count = 0;
    }

    // False when the list is full.
    public bool Add(in DealRow row)
    {
        if (Count == MaxRows) return false;
        Rows[Count++] = row;
        return true;
    }

    public byte[] Encode()
    {
        using var stream = new MemoryStream(16 + Count * RowBytes);
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(Version);
            writer.Write((byte)Tab);
            writer.Write(Balance);
            writer.Write((byte)Count);
            for (int i = 0; i < Count; i++)
            {
                ref readonly DealRow row = ref Rows[i];
                writer.Write((byte)row.Kind);
                writer.Write((byte)row.Flags);
                writer.Write(row.Id);
                writer.Write(row.Party);
                writer.Write(row.Subject);
                writer.Write(row.Aux);
                writer.Write(row.Value);
                writer.Write(row.Score);
                writer.Write(row.Amount);
                writer.Write(row.Back);
                writer.Write(row.Seconds);
                writer.Write(row.X);
                writer.Write(row.Z);
            }
        }
        return stream.ToArray();
    }

    public static bool TryDecode(byte[] data, out DealPacket packet)
    {
        packet = null;
        if (data == null || data.Length == 0 || data.Length > MaxBytes) return false;
        try
        {
            using var stream = new MemoryStream(data, false);
            using var reader = new BinaryReader(stream);
            if (reader.ReadByte() != Version) return false;

            var read = new DealPacket { Tab = (DealTab)reader.ReadByte(), Balance = reader.ReadInt64(), Count = reader.ReadByte() };
            if (read.Tab >= DealTab.Count || read.Balance < 0 || read.Count > MaxRows) return false;
            for (int i = 0; i < read.Count; i++)
            {
                var row = new DealRow
                {
                    Kind = (DealRowKind)reader.ReadByte(), Flags = (DealFlags)reader.ReadByte(), Id = reader.ReadInt32(),
                    Party = reader.ReadInt32(), Subject = reader.ReadInt32(), Aux = reader.ReadInt32(), Value = reader.ReadSingle(),
                    Score = reader.ReadSingle(), Amount = reader.ReadInt64(), Back = reader.ReadInt64(), Seconds = reader.ReadSingle(),
                    X = reader.ReadSingle(), Z = reader.ReadSingle(),
                };
                if (row.Kind >= DealRowKind.Count || row.Amount < 0 || row.Back < 0 || !math.isfinite(row.Value) ||
                    !math.isfinite(row.Score) || !math.isfinite(row.Seconds) || !math.isfinite(row.X) || !math.isfinite(row.Z))
                    return false;
                read.Rows[i] = row;
            }
            if (stream.Position != stream.Length) return false;
            packet = read;
            return true;
        }
        catch (EndOfStreamException)
        {
            return false;
        }
    }
}

public struct DealViewEvent : IGameEvent { public DealPacket Packet; }
public struct DealResultEvent : IGameEvent { public byte Verb; public byte Result; public int Id; public long Amount; }
