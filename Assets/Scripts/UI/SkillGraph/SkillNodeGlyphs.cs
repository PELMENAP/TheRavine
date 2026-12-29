using System;
using UnityEngine;
using UnityEngine.UIElements;

public static class SkillNodeGlyphs
{
    public static Func<string, Sprite> ResolveSprite;

    // Pairs of coordinates on an eight-unit grid. A space lifts the pen.
    private static string PathFor(string icon) => icon switch
    {
        "Locomotion" => "24020626 062868 2664",
        "Sprint" => "026446 426486",
        "Endurance" => "048404 2226 6266",
        "Strike" => "0862248008 2648",
        "Tempo" => "002442 406482",
        "Menace" => "044080 224662 4648",
        "Toughness" => "004280866848280600",
        "Vitality" => "2442046686446224 4448",
        "Recovery" => "244464 4246 084888",
        "Reserves" => "2026868220 2464 2666",
        "Digestion" => "40242648666440 244664",
        "Scent" => "0624446280 466886",
        "Hauling" => "0262828626080200 224262",
        "Storekeeping" => "004080880800 040484 4048",
        "Nursing" => "0464482484 244064",
        "Fertility" => "4048 44040044 44848044",
        "Lunge" => "0484 428446 0826",
        "Poise" => "0802428086 2464 4448",
        "Parry" => "0088 8008 0628 6082",
        "Footwork" => "022446 426486 0848",
        "Steadiness" => "0440844804 4048 2484",
        "Stonecutting" => "08268462204208 2646",
        "Toolcare" => "0880 406284 0628",
        "Artisanry" => "0440844804 224662 2666",
        "Thrift" => "0080088800 2464",
        "Salvaging" => "064280 40608084 822608 042808",
        "Hearthkeeping" => "482604422440846648 464462",
        "Masonry" => "0080880800 0484 4004 4484 4448",
        "Woodcraft" => "4048 084048 044084 224062",
        "Grip" => "084804022246426266828648",
        "Acclimation" => "4048 0484 2266 6226",
        "Surefoot" => "084488 064286 2888",
        "Weatherproof" => "0080088800 60442648",
        "Composure" => "024080 044284 064488",
        "Willpower" => "084080 4048 244664",
        "Wayfinding" => "0440844804 0842804608",
        "Diplomacy" => "0422446284 2666 084888",
        "Aptitude" => "00428088460800 4246",
        _ => "0440844804"
    };

    public static void Draw(Painter2D p, Vector2 center, SkillCategory category, string icon, bool muted, bool sprite)
    {
        p.lineWidth = 1f;
        p.strokeColor = muted ? SkillGraphPalette.TalentLow : SkillGraphPalette.EdgeMineral;
        int ticks = 2 + (int)category % 5;
        float offset = (int)category >= 5 ? Mathf.PI / ticks : 0f;
        p.BeginPath();
        for (int i = 0; i < ticks; i++)
        {
            float angle = offset + 2f * Mathf.PI * i / ticks;
            Vector2 dir = new(Mathf.Cos(angle), Mathf.Sin(angle));
            p.MoveTo(center + dir * 16f);
            p.LineTo(center + dir * 13f);
        }
        p.Stroke();
        if (sprite) return;
        p.lineWidth = 1.5f;
        p.strokeColor = muted ? SkillGraphPalette.TalentLow : SkillGraphPalette.EdgeActive;
        string path = PathFor(icon);
        bool start = true;
        p.BeginPath();
        for (int i = 0; i < path.Length;)
        {
            if (path[i] == ' ') { start = true; i++; continue; }
            Vector2 point = center + new Vector2(path[i++] - '4', path[i++] - '4') * 2f;
            if (start) p.MoveTo(point);
            else p.LineTo(point);
            start = false;
        }
        p.Stroke();
    }
}
