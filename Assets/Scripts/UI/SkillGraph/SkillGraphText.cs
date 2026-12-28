using System.Text;

public static class SkillGraphText
{
    public static string DisplayName(string name) => name switch
    {
        "Locomotion" => Loc.Get("skills.walking"),
        "Sprint" => Loc.Get("hints.run"),
        "Endurance" => Loc.Get("skills.endurance"),
        "Strike" => Loc.Get("fight.strike"),
        "Tempo" => Loc.Get("skills.tempo"),
        "Menace" => Loc.Get("skills.menace"),
        "Toughness" => Loc.Get("skills.toughness"),
        "Vitality" => Loc.Get("skills.vitality"),
        "Recovery" => Loc.Get("skills.rest_2"),
        "Reserves" => Loc.Get("skills.reserves"),
        "Digestion" => Loc.Get("skills.digestion"),
        "Scent" => Loc.Get("skills.scent"),
        "Hauling" => Loc.Get("skills.hauling"),
        "Storekeeping" => Loc.Get("skills.storage"),
        "Nursing" => Loc.Get("skills.care"),
        "Fertility" => Loc.Get("skills.fertility"),
        "Flight" => Loc.Get("skills.flight"),
        "Swimming" => Loc.Get("skills.swimming"),
        _ => name,
    };

    public static string ChannelLabel(SkillChannel channel) => channel switch
    {
        SkillChannel.Speed => Loc.Get("body.walking_speed"),
        SkillChannel.RunSpeed => Loc.Get("skills.running_speed"),
        SkillChannel.MoveEnergyCost => Loc.Get("skills.walking_energy_cost"),
        SkillChannel.Attack => Loc.Get("skills.strike_power"),
        SkillChannel.Cooldown => Loc.Get("skills.strike_cooldown"),
        SkillChannel.GroupBonus => Loc.Get("skills.group_bonus"),
        SkillChannel.DamageTaken => Loc.Get("skills.damage_taken"),
        SkillChannel.Health => Loc.Get("skills.health_capacity"),
        SkillChannel.RestHeal => Loc.Get("skills.healing_at_rest"),
        SkillChannel.EnergyCapacity => Loc.Get("skills.energy_capacity"),
        SkillChannel.EatSpeed => Loc.Get("skills.eating_speed"),
        SkillChannel.Detection => Loc.Get("skills.detection_radius"),
        SkillChannel.Carry => Loc.Get("skills.carrying_capacity"),
        SkillChannel.StoreEfficiency => Loc.Get("skills.storage_efficiency"),
        SkillChannel.Feed => Loc.Get("skills.food_transfer"),
        SkillChannel.ReproduceCost => Loc.Get("skills.reproduction_cost"),
        _ => string.Empty,
    };

    public static string Percent(float multiplier)
    {
        float change = (multiplier - 1f) * 100f;
        return (change >= 0f ? "+" : "-") + System.Math.Abs(change).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";
    }

    public static string ActionLabel(EntityAction action) => action switch
    {
        EntityAction.Idle => Loc.Get("skills.idle"),
        EntityAction.MoveTo => Loc.Get("skills.movement"),
        EntityAction.Attack => Loc.Get("skills.attack"),
        EntityAction.Eat => Loc.Get("skills.feeding"),
        EntityAction.Reproduce => Loc.Get("skills.offspring_care"),
        EntityAction.Signal => Loc.Get("skills.call"),
        EntityAction.Rest => Loc.Get("skills.rest"),
        EntityAction.Give => Loc.Get("skills.transfer"),
        EntityAction.Take => Loc.Get("skills.pickup"),
        EntityAction.Put => Loc.Get("skills.placement"),
        EntityAction.MoveNest => Loc.Get("skills.moving_nest"),
        EntityAction.Build => Loc.Get("skills.construction"),
        EntityAction.Craft => Loc.Get("skills.crafting"),
        _ => Loc.Get("skills.unknown_action"),
    };

    // How many links can be added now, or how near the next one is.
    public static string BudgetLine(SkillGraphSnapshot snapshot)
        => snapshot.Available > 0
            ? Loc.Get("skills.available_links") + snapshot.Available
            : Loc.Get("skills.new_link") + (NextLinkShare(snapshot) * 100f).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";

    public static float NextLinkShare(SkillGraphSnapshot snapshot)
        => snapshot.NextPointPhi > 0f ? System.Math.Min(System.Math.Max(snapshot.PhiPeak / snapshot.NextPointPhi, 0f), 1f) : 0f;

    public static string StateLine(SkillGraphSnapshot snapshot, int slot) => snapshot.State[slot] switch
    {
        SkillVertexState.Silhouette or SkillVertexState.Island => Loc.Get("skills.link_to_learned_skill_required"),
        SkillVertexState.Pruned => Loc.Get("skills.level") + snapshot.Level[slot] + Loc.Get("skills.frozen"),
        _ => Loc.Get("skills.level") + snapshot.Level[slot],
    };

    // The calculation behind the level and the speed of training.
    public static string Numbers(SkillGraphSnapshot snapshot, int slot)
        => Loc.Get("skills.peak") + snapshot.Peak[slot].ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + Loc.Get("skills.floor") + snapshot.Floor[slot].ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "\n" +
           Loc.Get("skills.talent") + snapshot.Talent[slot].ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "\n" +
           Loc.Get("skills.decay_in_cycles") + snapshot.Decay[slot].ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "\n" +
           Loc.Get("skills.group_growth") + snapshot.CliqueBoost[slot].ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "\n" +
           Loc.Get("skills.neighbours") + snapshot.LogicBoost[slot].ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "\n" +
           Loc.Get("skills.focus") + snapshot.FocusBoost.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    public static string EffectLine(SkillAtlas atlas, SkillGraphSnapshot snapshot, int slot)
    {
        int skill = snapshot.Skill[slot];
        var channel = atlas.SkillAt(skill).Channel;
        if (channel == SkillChannel.None) return Loc.Get("skills.no_direct_effect_yet");

        var state = snapshot.State[slot];
        string label = ChannelLabel(channel);
        if (state != SkillVertexState.Open && state != SkillVertexState.Available) return label + Loc.Get("skills.inactive");
        return label + " " + Percent(snapshot.Effect[slot]) + Loc.Get("skills.nnext_level") + Percent(snapshot.NextEffect[slot]);
    }

    public static string SourcesLine(SkillAtlas atlas, int skill)
    {
        var builder = new StringBuilder();
        for (int i = 0; i < atlas.XpSourceCount; i++)
        {
            ref readonly var source = ref atlas.XpSourceAt(i);
            if (source.Skill != skill) continue;
            if (builder.Length > 0) builder.Append(", ");
            builder.Append(ActionLabel((EntityAction)source.Action));
        }
        return builder.Length > 0 ? Loc.Get("skills.training") + builder : Loc.Get("skills.no_training_actions");
    }
}
