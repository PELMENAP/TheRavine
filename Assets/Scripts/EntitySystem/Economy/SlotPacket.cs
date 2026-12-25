using System;
using System.IO;

// What the server answers to a request at a slot machine. The client takes it only when every field is inside its bounds.
public sealed class SlotPacket
{
    private const byte Version = 1;
    private const int HeadBytes = 1 + 1 + 1 + 8 + 8 + 8 + 4 + 1;
    public const int MaxBytes = HeadBytes + SlotLaw.MaxGrids * SlotLaw.Cells;

    public CasinoVerb Verb;
    public CasinoResult Result;
    public long Win;
    public long Balance;
    // The greatest cost the house covers now.
    public long MaxCost;
    // The colony whose treasury plays, 0 for the vault.
    public int HouseColony;
    // The grids of a spin one after another, empty for any other answer.
    public byte[] Grids = Array.Empty<byte>();

    public byte[] Encode()
    {
        using var stream = new MemoryStream(HeadBytes + Grids.Length);
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(Version);
            writer.Write((byte)Verb);
            writer.Write((byte)Result);
            writer.Write(Win);
            writer.Write(Balance);
            writer.Write(MaxCost);
            writer.Write(HouseColony);
            writer.Write((byte)(Grids.Length / SlotLaw.Cells));
            writer.Write(Grids);
        }
        return stream.ToArray();
    }

    public static bool TryDecode(byte[] data, out SlotPacket packet)
    {
        packet = null;
        if (data == null || data.Length < HeadBytes || data.Length > MaxBytes) return false;

        using var stream = new MemoryStream(data, false);
        using var reader = new BinaryReader(stream);
        if (reader.ReadByte() != Version) return false;

        var read = new SlotPacket
        {
            Verb = (CasinoVerb)reader.ReadByte(),
            Result = (CasinoResult)reader.ReadByte(),
            Win = reader.ReadInt64(),
            Balance = reader.ReadInt64(),
            MaxCost = reader.ReadInt64(),
            HouseColony = reader.ReadInt32(),
        };
        if (read.Verb > CasinoVerb.Spin || read.Result > CasinoResult.HouseShort || read.Win < 0 || read.Balance < 0 || read.MaxCost < 0 ||
            read.HouseColony < 0) return false;

        int grids = reader.ReadByte();
        bool spun = read.Verb == CasinoVerb.Spin && read.Result == CasinoResult.Ok;
        if (grids > SlotLaw.MaxGrids || data.Length != HeadBytes + grids * SlotLaw.Cells || spun != grids > 0 || (!spun && read.Win > 0)) return false;
        read.Grids = reader.ReadBytes(grids * SlotLaw.Cells);
        foreach (byte symbol in read.Grids)
            if (symbol >= SlotLaw.Symbols) return false;

        packet = read;
        return true;
    }
}

public struct CasinoResultEvent : IGameEvent { public SlotPacket Packet; }
