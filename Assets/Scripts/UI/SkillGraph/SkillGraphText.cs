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
        "Lunge" => Loc.Get("skills.name_lunge"),
        "Poise" => Loc.Get("skills.name_poise"),
        "Parry" => Loc.Get("skills.name_parry"),
        "Footwork" => Loc.Get("skills.name_footwork"),
        "Steadiness" => Loc.Get("skills.name_steadiness"),
        "Stonecutting" => Loc.Get("skills.name_stonecutting"),
        "Toolcare" => Loc.Get("skills.name_toolcare"),
        "Artisanry" => Loc.Get("skills.name_artisanry"),
        "Thrift" => Loc.Get("skills.name_thrift"),
        "Salvaging" => Loc.Get("skills.name_salvaging"),
        "Hearthkeeping" => Loc.Get("skills.name_hearthkeeping"),
        "Masonry" => Loc.Get("skills.name_masonry"),
        "Woodcraft" => Loc.Get("skills.name_woodcraft"),
        "Grip" => Loc.Get("skills.name_grip"),
        "Acclimation" => Loc.Get("skills.name_acclimation"),
        "Surefoot" => Loc.Get("skills.name_surefoot"),
        "Weatherproof" => Loc.Get("skills.name_weatherproof"),
        "Composure" => Loc.Get("skills.name_composure"),
        "Willpower" => Loc.Get("skills.name_willpower"),
        "Wayfinding" => Loc.Get("skills.name_wayfinding"),
        "Diplomacy" => Loc.Get("skills.name_diplomacy"),
        "Aptitude" => Loc.Get("skills.name_aptitude"),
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
        SkillChannel.DashReach => Loc.Get("skills.effect_dashreach"),
        SkillChannel.ChargeRate => Loc.Get("skills.effect_chargerate"),
        SkillChannel.GuardCost => Loc.Get("skills.effect_guardcost"),
        SkillChannel.DodgeChance => Loc.Get("skills.effect_dodgechance"),
        SkillChannel.KnockbackTaken => Loc.Get("skills.effect_knockbacktaken"),
        SkillChannel.MineSpeed => Loc.Get("skills.effect_minespeed"),
        SkillChannel.ToolWear => Loc.Get("skills.effect_toolwear"),
        SkillChannel.CraftMatch => Loc.Get("skills.effect_craftmatch"),
        SkillChannel.CraftCost => Loc.Get("skills.effect_craftcost"),
        SkillChannel.SalvageChance => Loc.Get("skills.effect_salvagechance"),
        SkillChannel.FlameEfficiency => Loc.Get("skills.effect_flameefficiency"),
        SkillChannel.BuildEfficiency => Loc.Get("skills.effect_buildefficiency"),
        SkillChannel.GatherYield => Loc.Get("skills.effect_gatheryield"),
        SkillChannel.HandleWeight => Loc.Get("skills.effect_handleweight"),
        SkillChannel.ColdResist => Loc.Get("skills.effect_coldresist"),
        SkillChannel.SlopePenalty => Loc.Get("skills.effect_slopepenalty"),
        SkillChannel.HazardResist => Loc.Get("skills.effect_hazardresist"),
        SkillChannel.StressGain => Loc.Get("skills.effect_stressgain"),
        SkillChannel.WillCost => Loc.Get("skills.effect_willcost"),
        SkillChannel.SpatialMemory => Loc.Get("skills.effect_spatialmemory"),
        SkillChannel.FamiliarityRate => Loc.Get("skills.effect_familiarityrate"),
        SkillChannel.LessonGain => Loc.Get("skills.effect_lessongain"),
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

    private static string EventLabel(SkillEvent ev) => ev switch
    {
        SkillEvent.Sprint => Loc.Get("skills.event_sprint"),
        SkillEvent.Dash => Loc.Get("skills.event_dash"),
        SkillEvent.Charge => Loc.Get("skills.event_charge"),
        SkillEvent.Guard => Loc.Get("skills.event_guard"),
        SkillEvent.Dodge => Loc.Get("skills.event_dodge"),
        SkillEvent.Impact => Loc.Get("skills.event_impact"),
        SkillEvent.Mine => Loc.Get("skills.event_mine"),
        SkillEvent.Tool => Loc.Get("skills.event_tool"),
        SkillEvent.Salvage => Loc.Get("skills.event_salvage"),
        SkillEvent.Flame => Loc.Get("skills.event_flame"),
        SkillEvent.Gather => Loc.Get("skills.event_gather"),
        SkillEvent.Handle => Loc.Get("skills.event_handle"),
        SkillEvent.Cold => Loc.Get("skills.event_cold"),
        SkillEvent.Terrain => Loc.Get("skills.event_terrain"),
        SkillEvent.Hazard => Loc.Get("skills.event_hazard"),
        SkillEvent.Stress => Loc.Get("skills.event_stress"),
        SkillEvent.Will => Loc.Get("skills.event_will"),
        SkillEvent.Route => Loc.Get("skills.event_route"),
        SkillEvent.Social => Loc.Get("skills.event_social"),
        SkillEvent.Lesson => Loc.Get("skills.event_lesson"),
        _ => Loc.Get("skills.unknown_action"),
    };

    public static string SourcesLine(SkillAtlas atlas, int skill)
    {
        var builder = new StringBuilder();
        for (int i = 0; i < atlas.XpSourceCount; i++)
        {
            ref readonly var source = ref atlas.XpSourceAt(i);
            if (source.Skill != skill) continue;
            if (builder.Length > 0) builder.Append(", ");
            builder.Append(source.Action < ActionCatalog.Count ? ActionLabel((EntityAction)source.Action) : EventLabel((SkillEvent)source.Action));
        }
        return builder.Length > 0 ? Loc.Get("skills.training") + builder : Loc.Get("skills.no_training_actions");
    }
}
