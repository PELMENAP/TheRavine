using System;

using TheRavine.EntityControl;

[Flags]
public enum AmbientCues : byte
{
    None = 0,
    Hungry = 1,
    Cold = 2,
    Hurt = 4,
}

public static class AmbientCue
{
    public static string HungryText => Loc.Get("body.hunger");
    public static string ColdText => Loc.Get("body.cold");
    public static string HurtText => Loc.Get("hints.wound");
    private const string Separator = ", ";
    private static string SuffixTail => Loc.Get("hints.body_readings");

    private static string[] Texts => TextsCache.Value;
    private static readonly Loc.Cache<string[]> TextsCache = new(() => BuildTexts());

    public static AmbientCues Select(in BodyReading reading, float hurtBelow)
    {
        if (reading == null || reading.Status != BodyReadStatus.Ok) return AmbientCues.None;

        AmbientCues cues = AmbientCues.None;
        bool drain = false;
        bool warm = false;
        int count = Math.Min(reading.Count, reading.Rows.Length);
        for (int i = 0; i < count; i++)
        {
            ref readonly Reason row = ref reading.Rows[i];
            switch (row.Kind)
            {
                case ReasonKind.Hunger:
                    if (!row.Met) cues |= AmbientCues.Hungry;
                    break;
                case ReasonKind.ColdDrain:
                    drain = !row.Met;
                    break;
                case ReasonKind.WarmthHere:
                    warm = row.Met;
                    break;
            }
        }
        if (drain && !warm) cues |= AmbientCues.Cold;
        if (reading.Health < hurtBelow) cues |= AmbientCues.Hurt;
        return cues;
    }

    public static string Text(AmbientCues cues) => Texts[(int)cues & (Texts.Length - 1)];

    public static string Suffix(string keys) => keys + SuffixTail;

    private static string[] BuildTexts()
    {
        var texts = new string[8];
        for (int mask = 0; mask < texts.Length; mask++)
        {
            string text = string.Empty;
            Append(ref text, mask, (int)AmbientCues.Hungry, HungryText);
            Append(ref text, mask, (int)AmbientCues.Cold, ColdText);
            Append(ref text, mask, (int)AmbientCues.Hurt, HurtText);
            texts[mask] = text;
        }
        return texts;
    }

    private static void Append(ref string text, int mask, int bit, string word)
    {
        if ((mask & bit) == 0) return;
        text = text.Length == 0 ? word : text + Separator + word;
    }
}
