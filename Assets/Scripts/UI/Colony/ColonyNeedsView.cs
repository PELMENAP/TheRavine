using System;
using Unity.Mathematics;

[Serializable]
public struct ColonyNeedsSettings
{
    public float BottomOffset;
    public float UrgentSeconds;
    public float MarkHalfSize;
    public float MarkArm;
    public float MarkLift;
    public float MarkRange;
    public float MarkWidth;

    public static ColonyNeedsSettings Default => new()
    {
        BottomOffset = 96f,
        UrgentSeconds = 30f,
        MarkHalfSize = 1.5f,
        MarkArm = 0.6f,
        MarkLift = 0.35f,
        MarkRange = 96f,
        MarkWidth = 0.06f,
    };
}

public enum ColonyNeedsRow : byte
{
    Task,
    Site,
    None
}

public struct ColonyNeedsLines
{
    public const int RowCount = 2;

    public byte Mask;
    public long TaskKey;
    public long SiteKey;
    public int TaskSector;
    public int SiteSector;
    public ColonyNeedsRow Accent;

    public readonly bool IsEmpty => Mask == 0;
    public readonly bool Has(ColonyNeedsRow row) => (Mask & (1 << (int)row)) != 0;
}

// What the colony needs view shows of one reading. Nothing here reads more than the reading: the nearest task and the nearest site that needs work.
public static class ColonyNeedsView
{
    public const int MaxText = 48;
    public static string FuelTask => Loc.Get("colony.bring_fuel");
    public static string FoodTask => Loc.Get("colony.bring_food");
    public static string UnknownTask => Loc.Get("colony.help_colony");
    public static string SiteTask => Loc.Get("colony.build");
    public static string NoMaterial => Loc.Get("colony.no_material");

    public static readonly string[] Glyphs = { "\u2191", "\u2197", "\u2192", "\u2198", "\u2193", "\u2199", "\u2190", "\u2196" };

    // 0 ahead, then clockwise in steps of 45 degrees as the view sees the target: forward and right are the view axes on the ground.
    public static int Sector(float2 delta, float2 forward, float2 right)
    {
        if (!math.all(math.isfinite(delta)) || math.lengthsq(delta) < 1e-8f) return 0;
        float angle = math.atan2(math.dot(delta, right), math.dot(delta, forward));
        int sector = (int)math.round(angle / (math.PI * 0.25f));
        return (sector % 8 + 8) % 8;
    }

    public static string Glyph(int sector) => Glyphs[(sector % 8 + 8) % 8];

    public static string TaskName(TaskKind kind) => kind switch
    {
        TaskKind.BringFuel => FuelTask,
        TaskKind.BringFood => FoodTask,
        _ => UnknownTask,
    };

    public static ColonyNeedsLines Evaluate(in ColonyNeedsReading reading, float2 forward, float2 right, in ColonyNeedsSettings settings)
    {
        var lines = new ColonyNeedsLines { Accent = ColonyNeedsRow.None };
        if (reading.HasTask)
        {
            lines.Mask |= 1 << (int)ColonyNeedsRow.Task;
            lines.TaskSector = Sector(reading.TaskPosition - reading.Origin, forward, right);
            lines.TaskKey = Pack((int)reading.TaskKind, Whole(reading.TaskDistance), lines.TaskSector, 0, Whole(reading.TaskSecondsLeft));
        }
        if (reading.HasSite)
        {
            lines.Mask |= 1 << (int)ColonyNeedsRow.Site;
            float2 to = (reading.HasTarget ? reading.SiteTarget : reading.SitePosition) - reading.Origin;
            lines.SiteSector = Sector(to, forward, right);
            lines.SiteKey = Pack(reading.SiteMissing, Whole(reading.SiteDistance), lines.SiteSector, 0, reading.MaterialHeld ? 1 : 0);
        }
        lines.Accent = Accent(in reading, in settings);
        return lines;
    }

    // The row of the more urgent need: a task by the time it has left, a site by how open it still is. Alone, a row is the accent.
    public static ColonyNeedsRow Accent(in ColonyNeedsReading reading, in ColonyNeedsSettings settings)
    {
        if (!reading.HasTask && !reading.HasSite) return ColonyNeedsRow.None;
        if (!reading.HasSite) return ColonyNeedsRow.Task;
        if (!reading.HasTask) return ColonyNeedsRow.Site;
        float task = 1f - math.saturate(reading.TaskSecondsLeft / math.max(settings.UrgentSeconds, 1e-3f));
        float site = reading.SiteMissing > 0 ? 1f - math.saturate(reading.SiteEnclosure) : 0f;
        return site > task ? ColonyNeedsRow.Site : ColonyNeedsRow.Task;
    }

    public static string Text(ColonyNeedsRow row, in ColonyNeedsReading reading, in ColonyNeedsLines lines) => row switch
    {
        ColonyNeedsRow.Task => TaskText(in reading, lines.TaskSector),
        ColonyNeedsRow.Site => SiteText(in reading, lines.SiteSector),
        _ => string.Empty,
    };

    public static string TaskText(in ColonyNeedsReading reading, int sector)
        => Cap(string.Concat(TaskName(reading.TaskKind), "  ", Whole(reading.TaskDistance).ToString(System.Globalization.CultureInfo.InvariantCulture), Loc.Get("colony.m"), Glyph(sector), "  ",
            Whole(reading.TaskSecondsLeft).ToString(System.Globalization.CultureInfo.InvariantCulture), Loc.Get("body.s")));

    public static string SiteText(in ColonyNeedsReading reading, int sector)
        => Cap(string.Concat(SiteTask, "  ", Whole(reading.SiteDistance).ToString(System.Globalization.CultureInfo.InvariantCulture), Loc.Get("colony.m"), Glyph(sector), "  ",
            Loc.Get("colony.cells"), reading.SiteMissing.ToString(System.Globalization.CultureInfo.InvariantCulture), reading.MaterialHeld ? string.Empty : ", " + NoMaterial));

    // World marks: the task place and the next cell of the site, each only when the reading holds it.
    public static bool TryTaskMark(in ColonyNeedsReading reading, out float2 position)
    {
        position = reading.TaskPosition;
        return reading.HasTask;
    }

    public static bool TrySiteMark(in ColonyNeedsReading reading, out float2 position)
    {
        position = reading.SiteTarget;
        return reading.HasSite && reading.HasTarget;
    }

    private static string Cap(string text) => text.Length <= MaxText ? text : text.Substring(0, MaxText);

    private static int Whole(float value) => math.isfinite(value) ? (int)math.round(math.clamp(value, 0f, 99999f)) : 0;

    private static int Percent(float value) => math.isfinite(value) ? (int)math.round(math.saturate(value) * 100f) : 0;

    // Whole numbers of at most 17 bits each, so two displays have one key only when they read alike.
    private static long Pack(int a, int b, int c, int d, int e)
        => ((long)a << 44) | ((long)(b & 0x1FFFF) << 27) | ((long)(c & 7) << 24) | ((long)(d & 0x7F) << 17) | (long)(e & 0x1FFFF);
}
