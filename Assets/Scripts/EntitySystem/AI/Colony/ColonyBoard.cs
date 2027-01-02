using System;
using System.IO;
using Unity.Mathematics;
using Unity.Collections;
using TheRavine.EntitySystem.AI.Colony;

using TheRavine.Base;

public enum BoardState : byte
{
    Open,
    NotReady,
    Dead,
    NoColony,
    // The board in reach belongs to another colony, or there is none.
    Away,
    Count,
}

public struct BoardPlace : IEquatable<BoardPlace>
{
    public int ColonyId;
    public float2 Position;

    public byte Pattern;
    public FixedList128Bytes<float2> Banners;

    public readonly bool Equals(BoardPlace other)
    {
        if (ColonyId != other.ColonyId || Pattern != other.Pattern || math.any(Position != other.Position) ||
            Banners.Length != other.Banners.Length) return false;
        for (int i = 0; i < Banners.Length; i++)
            if (math.any(Banners[i] != other.Banners[i])) return false;
        return true;
    }
}

public struct BoardTask
{
    public TaskKind Kind;
    public float2 Position;
    public float Budget;
    public float SecondsLeft;
    public bool Funded;
}

public struct BoardSite
{
    public float2 Position;
    public int Missing;
    public float Enclosure;
}

public struct BoardPoi
{
    public float2 Position;
    public float Energy;
    public float Danger;
}

// The board that stands in the middle of a civil nest: where the boards in sight are, and who may read one.
public static class ColonyBoard
{
    public const int MaxPlaces = 16;
    public const float MaxCoordinate = 1e7f;
    private const int PlaceBytes = 14;

    public static int CollectPlaces(ColonyRegistry colonies, float2 at, float sight, BoardPlace[] into)
    {
        int n = 0;
        for (int c = 0; c < colonies.Count && n < into.Length && n < MaxPlaces; c++)
        {
            var colony = colonies[c];
            if (colony.IsWild || colony.MemberCount <= 0 || colony.Nest == null) continue;
            if (math.distancesq(colony.Nest.Position, at) > sight * sight) continue;
            var place = new BoardPlace { ColonyId = colony.ColonyId, Position = colony.Nest.Position, Pattern = colony.PatternCode };
            if (colony.Sites != null)
                foreach (var site in colony.Sites.Slots)
                    if (site.Active && site.Standing > 0 && math.distancesq(site.Position, at) <= sight * sight)
                        place.Banners.Add(site.Position);
            into[n++] = place;
        }
        return n;
    }

    public static bool TryNearest(ReadOnlySpan<BoardPlace> places, float2 at, float reach, out BoardPlace nearest)
    {
        nearest = default;
        float best = reach * reach;
        bool found = false;
        foreach (BoardPlace place in places)
        {
            float d2 = math.distancesq(place.Position, at);
            if (d2 > best) continue;
            best = d2;
            nearest = place;
            found = true;
        }
        return found;
    }

    // A colony shows its board to its own members, at the board.
    public static BoardState Check(ColonyState colony, bool alive, float2 at, float reach)
    {
        if (!alive) return BoardState.Dead;
        if (colony == null || colony.IsWild || colony.Nest == null) return BoardState.NoColony;
        return colony.Nest.Contains(at, reach) ? BoardState.Open : BoardState.Away;
    }

    public static byte[] EncodePlaces(ReadOnlySpan<BoardPlace> places)
    {
        int length = places.Length * PlaceBytes;
        foreach (ref readonly var place in places) length += 8 * place.Banners.Length;
        var data = new byte[length];
        Span<byte> row = data;
        foreach (ref readonly var place in places)
        {
            BitConverter.TryWriteBytes(row, place.ColonyId);
            BitConverter.TryWriteBytes(row[4..], place.Position.x);
            BitConverter.TryWriteBytes(row[8..], place.Position.y);
            row[12] = place.Pattern;
            row[13] = (byte)place.Banners.Length;
            row = row[PlaceBytes..];
            for (int j = 0; j < place.Banners.Length; j++)
            {
                BitConverter.TryWriteBytes(row, place.Banners[j].x);
                BitConverter.TryWriteBytes(row[4..], place.Banners[j].y);
                row = row[8..];
            }
        }
        return data;
    }

    public static bool TryDecodePlaces(byte[] data, BoardPlace[] into, out int count)
    {
        count = 0;
        if (data == null || into == null) return false;
        ReadOnlySpan<byte> row = data;
        int n = 0;
        while (!row.IsEmpty)
        {
            if (row.Length < PlaceBytes || n >= MaxPlaces || n >= into.Length) return false;
            var place = new BoardPlace
            {
                ColonyId = BitConverter.ToInt32(row),
                Position = new float2(BitConverter.ToSingle(row[4..]), BitConverter.ToSingle(row[8..])),
                Pattern = row[12]
            };
            int sites = row[13];
            row = row[PlaceBytes..];
            if (place.ColonyId <= 0 || !Coordinate(place.Position) || place.Pattern is 0 or > ColonyPattern.MaxCode ||
                sites > PopulationSnapshot.MaxSitesPerColony || sites > place.Banners.Capacity || row.Length < sites * 8) return false;
            for (int i = 0; i < sites; i++)
            {
                var p = new float2(BitConverter.ToSingle(row), BitConverter.ToSingle(row[4..]));
                if (!Coordinate(p)) return false;
                place.Banners.Add(p);
                row = row[8..];
            }
            into[n++] = place;
        }
        count = n;
        return true;
    }

    public static bool Coordinate(float2 p) => math.all(math.isfinite(p)) && math.all(math.abs(p) <= MaxCoordinate);
}

// What the board of a colony shows: its tasks, its building sites and the places its members told of. Nothing the colony does not know.
// The server builds it, the client takes it only when every field is inside its bounds.
public sealed class ColonyBoardPacket
{
    private const byte Version = 1;
    public const int MaxTasks = 32;
    public const int MaxPois = 64;
    public const int MaxBytes = 4 * 1024;

    public BoardState State;
    public int ColonyId;
    public float2 Nest;
    public float Radius;
    public float2 Self;
    public int Members;
    public int Juveniles;
    public float Storage;
    public float StorageShare;
    public float Hunger;
    public float Alarm;
    public BoardTask[] Tasks = Array.Empty<BoardTask>();
    public BoardSite[] Sites = Array.Empty<BoardSite>();
    public BoardPoi[] Pois = Array.Empty<BoardPoi>();

    public static ColonyBoardPacket Build(ColonyState colony, BoardState state, float2 self, double now, in SimulationRules.RulesFrame r)
    {
        var packet = new ColonyBoardPacket { State = state };
        if (state != BoardState.Open) return packet;

        packet.ColonyId = colony.ColonyId;
        packet.Nest = colony.Nest.Position;
        packet.Radius = colony.Nest.Radius;
        packet.Self = math.round(self * 2f) * 0.5f;
        packet.Members = colony.MemberCount;
        packet.Juveniles = math.clamp(colony.JuvenileCount, 0, colony.MemberCount);
        packet.Storage = math.round(math.max(colony.Nest.Storage, 0f));
        packet.StorageShare = Share(colony.Nest.Storage / math.max(r.NestStorageNorm, 1e-3f));
        packet.Hunger = Share(colony.Nest.Hunger);
        packet.Alarm = Share(colony.Nest.Alarm);

        Span<BoardTask> tasks = stackalloc BoardTask[MaxTasks];
        int n = 0;
        for (int i = 0; colony.Tasks != null && i < colony.Tasks.Count && n < MaxTasks; i++)
        {
            ref readonly var task = ref colony.Tasks.At(i);
            if (task.Expires <= now || !(task.Budget > 0f)) continue;
            tasks[n++] = new BoardTask
            {
                Kind = task.Kind, Position = task.Position, Budget = Share(task.Budget / math.max(r.TaskBudget, 1e-3f)),
                SecondsLeft = (float)math.ceil(task.Expires - now), Funded = task.Funded,
            };
        }
        packet.Tasks = tasks[..n].ToArray();

        if (r.BuildingsEnabled && colony.Sites != null)
        {
            Span<BoardSite> sites = stackalloc BoardSite[PopulationSnapshot.MaxSitesPerColony];
            n = 0;
            foreach (BuildSite site in colony.Sites.Slots)
                if (site.Active && n < sites.Length)
                    sites[n++] = new BoardSite { Position = site.Position, Missing = math.max(site.Missing, 0), Enclosure = Share(site.Enclosure) };
            packet.Sites = sites[..n].ToArray();
        }

        Span<BoardPoi> pois = stackalloc BoardPoi[MaxPois];
        n = 0;
        for (int i = 0; colony.Pois != null && i < colony.Pois.Count && n < MaxPois; i++)
        {
            ref readonly var poi = ref colony.Pois.At(i);
            pois[n++] = new BoardPoi
            {
                Position = poi.Position, Energy = math.round(math.max(poi.EnergyEma, 0f)), Danger = Share(colony.Pois.DangerAt(i, now)),
            };
        }
        packet.Pois = pois[..n].ToArray();
        return packet;
    }

    // In steps of 5 %, so a reading that hardly moved is not sent again.
    private static float Share(float value) => math.round(math.saturate(value) * 20f) / 20f;

    public byte[] Encode()
    {
        using var stream = new MemoryStream(512);
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(Version);
            writer.Write((byte)State);
            writer.Write(ColonyId);
            Write(writer, Nest);
            writer.Write(Radius);
            Write(writer, Self);
            writer.Write((ushort)math.min(Members, ushort.MaxValue));
            writer.Write((ushort)math.min(Juveniles, ushort.MaxValue));
            writer.Write(Storage);
            writer.Write(StorageShare);
            writer.Write(Hunger);
            writer.Write(Alarm);

            writer.Write((byte)Tasks.Length);
            foreach (BoardTask task in Tasks)
            {
                writer.Write((byte)task.Kind);
                Write(writer, task.Position);
                writer.Write(task.Budget);
                writer.Write(task.SecondsLeft);
                writer.Write(task.Funded);
            }

            writer.Write((byte)Sites.Length);
            foreach (BoardSite site in Sites)
            {
                Write(writer, site.Position);
                writer.Write((ushort)math.min(site.Missing, ushort.MaxValue));
                writer.Write(site.Enclosure);
            }

            writer.Write((byte)Pois.Length);
            foreach (BoardPoi poi in Pois)
            {
                Write(writer, poi.Position);
                writer.Write(poi.Energy);
                writer.Write(poi.Danger);
            }
        }
        return stream.ToArray();
    }

    public static bool TryDecode(byte[] data, out ColonyBoardPacket packet)
    {
        packet = null;
        if (data == null || data.Length == 0 || data.Length > MaxBytes) return false;
        try
        {
            using var stream = new MemoryStream(data, false);
            using var reader = new BinaryReader(stream);
            if (reader.ReadByte() != Version) return false;

            var read = new ColonyBoardPacket
            {
                State = (BoardState)reader.ReadByte(),
                ColonyId = reader.ReadInt32(),
                Nest = Read(reader),
                Radius = reader.ReadSingle(),
                Self = Read(reader),
                Members = reader.ReadUInt16(),
                Juveniles = reader.ReadUInt16(),
                Storage = reader.ReadSingle(),
                StorageShare = reader.ReadSingle(),
                Hunger = reader.ReadSingle(),
                Alarm = reader.ReadSingle(),
            };
            if (read.State >= BoardState.Count || read.ColonyId < 0 || !ColonyBoard.Coordinate(read.Nest) || !ColonyBoard.Coordinate(read.Self) ||
                !Amount(read.Radius) || !Amount(read.Storage) || !IsShare(read.StorageShare) || !IsShare(read.Hunger) || !IsShare(read.Alarm) ||
                read.Juveniles > read.Members) return false;

            int tasks = reader.ReadByte();
            if (tasks > MaxTasks) return false;
            read.Tasks = new BoardTask[tasks];
            for (int i = 0; i < tasks; i++)
            {
                byte kind = reader.ReadByte();
                var task = new BoardTask
                {
                    Kind = (TaskKind)kind, Position = Read(reader), Budget = reader.ReadSingle(), SecondsLeft = reader.ReadSingle(),
                    Funded = reader.ReadBoolean(),
                };
                if (!ColonyTaskBoard.IsKind(kind) || !ColonyBoard.Coordinate(task.Position) || !IsShare(task.Budget) || !Amount(task.SecondsLeft)) return false;
                read.Tasks[i] = task;
            }

            int sites = reader.ReadByte();
            if (sites > PopulationSnapshot.MaxSitesPerColony) return false;
            read.Sites = new BoardSite[sites];
            for (int i = 0; i < sites; i++)
            {
                var site = new BoardSite { Position = Read(reader), Missing = reader.ReadUInt16(), Enclosure = reader.ReadSingle() };
                if (!ColonyBoard.Coordinate(site.Position) || site.Missing > BlueprintInfo.CellCap || !IsShare(site.Enclosure)) return false;
                read.Sites[i] = site;
            }

            int pois = reader.ReadByte();
            if (pois > MaxPois) return false;
            read.Pois = new BoardPoi[pois];
            for (int i = 0; i < pois; i++)
            {
                var poi = new BoardPoi { Position = Read(reader), Energy = reader.ReadSingle(), Danger = reader.ReadSingle() };
                if (!ColonyBoard.Coordinate(poi.Position) || !Amount(poi.Energy) || !IsShare(poi.Danger)) return false;
                read.Pois[i] = poi;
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

    private static void Write(BinaryWriter writer, float2 value)
    {
        writer.Write(value.x);
        writer.Write(value.y);
    }

    private static float2 Read(BinaryReader reader)
    {
        float x = reader.ReadSingle();
        return new float2(x, reader.ReadSingle());
    }

    private static bool Amount(float value) => math.isfinite(value) && value >= 0f;

    private static bool IsShare(float value) => Amount(value) && value <= 1f;
}

public struct ColonyBoardEvent : IGameEvent { public ColonyBoardPacket Packet; }
