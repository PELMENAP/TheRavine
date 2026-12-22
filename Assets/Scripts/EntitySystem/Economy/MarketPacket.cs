using System;
using System.IO;
using Unity.Mathematics;

using TheRavine.EntityControl;

public struct DepthLevel
{
    public long Price;
    public long Quantity;
}

public struct OwnLot
{
    public int Id;
    public int Good;
    public OrderSide Side;
    public long Price;
    public int Quantity;
}

// What the market panel of one player shows: the selected good, the player's lots and balance. The server builds it, the client
// takes it only when every field is inside its bounds.
public sealed class MarketPacket
{
    private const byte Version = 1;
    public const int MaxDepth = 16;
    public const int MaxOwn = 64;
    public const int MaxBytes = 16 * 1024;

    public int Good;
    public long Balance;
    // Resting while the player may trade here, otherwise why not.
    public MarketResult Trade;
    // The fee share of the place the player stands at.
    public float Fee;
    public float Density;
    public float Average;
    // Reference price of every good of the rules, in their order.
    public long[] References;
    public PriceBucket[] History;
    // Best price first.
    public DepthLevel[] Bids;
    public DepthLevel[] Asks;
    public OwnLot[] Own;

    public static MarketPacket Build(WorldEconomy economy, SimulationRules rules, int owner, int good, MarketResult trade, float fee)
    {
        int index = rules.EconomyGoodIndex(good);
        if (index < 0) return null;

        var packet = new MarketPacket
        {
            Good = good,
            Balance = economy.Accounts.BalanceOf(owner),
            Trade = trade,
            Fee = fee,
            Density = economy.Census.Density(index),
            Average = economy.Census.Average(index),
            References = new long[rules.EconomyGoodCount],
        };
        for (int i = 0; i < packet.References.Length; i++) packet.References[i] = economy.Maker.Reference(i);

        var history = new PriceBucket[economy.History.Count + 1];
        economy.History.Read(index, history, packet.Density);
        packet.History = history;

        var book = economy.Exchange.Book;
        packet.Bids = Depth(book, good, OrderSide.Buy);
        packet.Asks = Depth(book, good, OrderSide.Sell);
        packet.Own = OwnLots(book, owner);
        return packet;
    }

    // Lots of one price are one level.
    private static DepthLevel[] Depth(OrderBook book, int good, OrderSide side)
    {
        var lots = book.Side(good, side);
        Span<DepthLevel> levels = stackalloc DepthLevel[MaxDepth];
        int n = 0;
        for (int i = 0; i < lots.Count; i++)
        {
            ref BookLot lot = ref book.At(lots[i]);
            if (n > 0 && levels[n - 1].Price == lot.Price) levels[n - 1].Quantity += lot.Quantity;
            else if (n == MaxDepth) break;
            else levels[n++] = new DepthLevel { Price = lot.Price, Quantity = lot.Quantity };
        }
        return levels[..n].ToArray();
    }

    private static OwnLot[] OwnLots(OrderBook book, int owner)
    {
        Span<OwnLot> own = stackalloc OwnLot[MaxOwn];
        int n = 0;
        for (int slot = 0; slot < book.SlotCount && n < MaxOwn; slot++)
        {
            ref BookLot lot = ref book.At(slot);
            if (lot.Quantity <= 0 || lot.Owner != owner) continue;
            own[n++] = new OwnLot { Id = lot.Id, Good = lot.Good, Side = lot.Side, Price = lot.Price, Quantity = lot.Quantity };
        }
        return own[..n].ToArray();
    }

    public byte[] Encode()
    {
        using var stream = new MemoryStream(1024);
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(Version);
            writer.Write(Good);
            writer.Write(Balance);
            writer.Write((byte)Trade);
            writer.Write(Fee);
            writer.Write(Density);
            writer.Write(Average);

            writer.Write((byte)References.Length);
            foreach (long reference in References) writer.Write(reference);

            writer.Write((ushort)History.Length);
            foreach (PriceBucket bucket in History)
            {
                writer.Write(bucket.Price);
                writer.Write(bucket.Min);
                writer.Write(bucket.Max);
                writer.Write(bucket.Volume);
                writer.Write(bucket.Density);
            }

            Write(writer, Bids);
            Write(writer, Asks);

            writer.Write((byte)Own.Length);
            foreach (OwnLot lot in Own)
            {
                writer.Write(lot.Id);
                writer.Write(lot.Good);
                writer.Write((byte)lot.Side);
                writer.Write(lot.Price);
                writer.Write(lot.Quantity);
            }
        }
        return stream.ToArray();
    }

    private static void Write(BinaryWriter writer, DepthLevel[] levels)
    {
        writer.Write((byte)levels.Length);
        foreach (DepthLevel level in levels)
        {
            writer.Write(level.Price);
            writer.Write(level.Quantity);
        }
    }

    public static bool TryDecode(byte[] data, SimulationRules rules, out MarketPacket packet)
    {
        packet = null;
        if (data == null || data.Length == 0 || data.Length > MaxBytes || rules == null) return false;
        try
        {
            using var stream = new MemoryStream(data, false);
            using var reader = new BinaryReader(stream);
            if (reader.ReadByte() != Version) return false;

            var read = new MarketPacket
            {
                Good = reader.ReadInt32(),
                Balance = reader.ReadInt64(),
                Trade = (MarketResult)reader.ReadByte(),
                Fee = reader.ReadSingle(),
                Density = reader.ReadSingle(),
                Average = reader.ReadSingle(),
            };
            if (rules.EconomyGoodIndex(read.Good) < 0 || read.Balance < 0 || read.Trade > MarketResult.NoLot ||
                !Amount(read.Fee) || read.Fee > 1f || !Amount(read.Density) || !Amount(read.Average)) return false;

            if (reader.ReadByte() != rules.EconomyGoodCount) return false;
            read.References = new long[rules.EconomyGoodCount];
            for (int i = 0; i < read.References.Length; i++)
                if ((read.References[i] = reader.ReadInt64()) < 0) return false;

            int buckets = reader.ReadUInt16();
            if (buckets > rules.PriceBucketCount + 1) return false;
            read.History = new PriceBucket[buckets];
            for (int i = 0; i < buckets; i++)
            {
                var b = new PriceBucket
                {
                    Price = reader.ReadInt64(), Min = reader.ReadInt64(), Max = reader.ReadInt64(),
                    Volume = reader.ReadInt64(), Density = reader.ReadSingle(),
                };
                if (b.Price < 0 || b.Volume < 0 || !Amount(b.Density) || b.Min > b.Price || b.Price > b.Max || b.Min < 0 ||
                    (b.Volume > 0 && b.Min < 1)) return false;
                read.History[i] = b;
            }

            if (!TryRead(reader, true, out read.Bids) || !TryRead(reader, false, out read.Asks)) return false;

            int own = reader.ReadByte();
            if (own > MaxOwn) return false;
            read.Own = new OwnLot[own];
            for (int i = 0; i < own; i++)
            {
                var lot = new OwnLot
                {
                    Id = reader.ReadInt32(), Good = reader.ReadInt32(), Side = (OrderSide)reader.ReadByte(),
                    Price = reader.ReadInt64(), Quantity = reader.ReadInt32(),
                };
                if (lot.Id <= 0 || rules.EconomyGoodIndex(lot.Good) < 0 || lot.Side > OrderSide.Sell || lot.Price < 1 || lot.Quantity < 1)
                    return false;
                read.Own[i] = lot;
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

    // Bids fall and asks rise from the best level on.
    private static bool TryRead(BinaryReader reader, bool falling, out DepthLevel[] levels)
    {
        levels = null;
        int count = reader.ReadByte();
        if (count > MaxDepth) return false;
        levels = new DepthLevel[count];
        for (int i = 0; i < count; i++)
        {
            var level = new DepthLevel { Price = reader.ReadInt64(), Quantity = reader.ReadInt64() };
            if (level.Price < 1 || level.Quantity < 1) return false;
            if (i > 0 && (falling ? level.Price >= levels[i - 1].Price : level.Price <= levels[i - 1].Price)) return false;
            levels[i] = level;
        }
        return true;
    }

    private static bool Amount(float value) => math.isfinite(value) && value >= 0f;
}

public struct MarketViewEvent : IGameEvent { public MarketPacket Packet; }
