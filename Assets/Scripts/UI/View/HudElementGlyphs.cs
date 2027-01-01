using UnityEngine;
using UnityEngine.UIElements;
using TheRavine.Base;

public enum HudGlyph : byte
{
    Window,
    Health,
    Energy,
    Cold,
    Strike,
    Block,
    Dodge,
    Fight,
    Cue,
    Colony,
    Tool,
    Jump,
    Sound,
    Weather,
}

// Compact monochrome 16 px vector icons on an 8-unit grid, following SkillNodeGlyphs conventions.
public static class HudElementGlyphs
{
    public static HudGlyph GlyphFor(UiElement element) => element switch
    {
        UiElement.HealthLine => HudGlyph.Health,
        UiElement.EnergyLine or UiElement.SprintStamina => HudGlyph.Energy,
        UiElement.ColdLine => HudGlyph.Cold,
        UiElement.BodyCue => HudGlyph.Cue,
        UiElement.StrikeRecovery or UiElement.StrikeCharge => HudGlyph.Strike,
        UiElement.BlockRecovery => HudGlyph.Block,
        UiElement.DodgeRecovery => HudGlyph.Dodge,
        UiElement.DamageNumbers or UiElement.FightLines => HudGlyph.Fight,
        UiElement.ColonyNeeds => HudGlyph.Colony,
        UiElement.MiningBar or UiElement.CraftReadout => HudGlyph.Tool,
        UiElement.JumpCharge => HudGlyph.Jump,
        UiElement.WeatherIndicator => HudGlyph.Weather,
        UiElement.MusicSound or UiElement.RadioSound or UiElement.BraamSound => HudGlyph.Sound,
        _ => HudGlyph.Window,
    };

    private static string PathFor(HudGlyph glyph) => glyph switch
    {
        HudGlyph.Health => "4147 1474",
        HudGlyph.Energy => "4174471441",
        HudGlyph.Cold => "4147 1474 2266 2662",
        HudGlyph.Strike => "1771 517173",
        HudGlyph.Block => "41727547151241",
        HudGlyph.Dodge => "144174 2653",
        HudGlyph.Fight => "124572 1676",
        HudGlyph.Cue => "4144 4647",
        HudGlyph.Colony => "1713417377 37355557",
        HudGlyph.Tool => "1753 4264 5173",
        HudGlyph.Jump => "4741 234163",
        HudGlyph.Sound => "133351573515 7276",
        HudGlyph.Weather => "1474 527456 2666",
        _ => "1171771711 1373",
    };

    public static void Draw(MeshGenerationContext context, UiElement element)
    {
        Rect rect = context.visualElement.contentRect;
        float side = Mathf.Min(rect.width, rect.height);
        if (side <= 0f) return;
        float scale = side / 8f;
        Vector2 origin = rect.center - new Vector2(4f, 4f) * scale;
        var pen = context.painter2D;
        pen.lineWidth = Mathf.Max(1f, side / 12f);
        pen.strokeColor = context.visualElement.resolvedStyle.color;
        string path = PathFor(GlyphFor(element));
        bool start = true;
        pen.BeginPath();
        for (int i = 0; i < path.Length;)
        {
            if (path[i] == ' ')
            {
                start = true;
                i++;
                continue;
            }
            Vector2 point = origin + new Vector2(path[i++] - '0', path[i++] - '0') * scale;
            if (start) pen.MoveTo(point);
            else pen.LineTo(point);
            start = false;
        }
        pen.Stroke();
    }
}
