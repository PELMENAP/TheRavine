using System.Text;

public static class SkillGraphText
{
    public static string ChannelLabel(SkillChannel channel) => channel switch
    {
        SkillChannel.Speed => "Move speed",
        SkillChannel.RunSpeed => "Run speed",
        SkillChannel.MoveEnergyCost => "Energy cost of moving",
        SkillChannel.Attack => "Attack damage",
        SkillChannel.Cooldown => "Attack cooldown",
        SkillChannel.GroupBonus => "Group attack bonus",
        SkillChannel.DamageTaken => "Damage taken",
        SkillChannel.Health => "Maximum health",
        SkillChannel.RestHeal => "Healing while resting",
        SkillChannel.EnergyCapacity => "Maximum energy",
        SkillChannel.EatSpeed => "Eating speed",
        SkillChannel.Detection => "Detection radius",
        SkillChannel.Carry => "Carry capacity",
        SkillChannel.StoreEfficiency => "Storage efficiency",
        SkillChannel.Feed => "Food sharing",
        SkillChannel.ReproduceCost => "Cost of reproduction",
        _ => string.Empty,
    };

    public static string Percent(float multiplier)
    {
        float change = (multiplier - 1f) * 100f;
        return (change >= 0f ? "+" : "-") + System.Math.Abs(change).ToString("0") + "%";
    }

    public static string ActionLabel(EntityAction action) => action switch
    {
        EntityAction.Idle => "standing still",
        EntityAction.MoveTo => "moving",
        EntityAction.Attack => "attacking",
        EntityAction.Eat => "eating",
        EntityAction.Reproduce => "raising young",
        EntityAction.Signal => "calling",
        EntityAction.Rest => "resting",
        EntityAction.Give => "giving",
        EntityAction.Take => "picking up",
        EntityAction.Put => "putting down",
        EntityAction.MoveNest => "moving the nest",
        EntityAction.Build => "building",
        EntityAction.Craft => "making things",
        _ => "unknown action",
    };

    // How many links can be added now, or how near the next one is.
    public static string BudgetLine(SkillGraphSnapshot snapshot)
        => snapshot.Available > 0
            ? "You can add " + snapshot.Available + (snapshot.Available == 1 ? " link" : " links")
            : "No links to add. Train any skill: the next link is " + (NextLinkShare(snapshot) * 100f).ToString("0") + "% ready";

    public static float NextLinkShare(SkillGraphSnapshot snapshot)
        => snapshot.NextPointPhi > 0f ? System.Math.Min(System.Math.Max(snapshot.PhiPeak / snapshot.NextPointPhi, 0f), 1f) : 0f;

    public static string StateLine(SkillGraphSnapshot snapshot, int slot) => snapshot.State[slot] switch
    {
        SkillVertexState.Silhouette or SkillVertexState.Island => "Needs a link from a learned skill",
        SkillVertexState.Pruned => "Level " + snapshot.Level[slot] + ", frozen",
        _ => "Level " + snapshot.Level[slot],
    };

    // The calculation behind the level and the speed of training.
    public static string Numbers(SkillGraphSnapshot snapshot, int slot)
        => "Peak " + snapshot.Peak[slot].ToString("0.0") + ", never below " + snapshot.Floor[slot].ToString("0.0") + "\n" +
           "Talent " + snapshot.Talent[slot].ToString("0.00") + "\n" +
           "Decay in cycles x" + snapshot.Decay[slot].ToString("0.00") + "\n" +
           "Training: clique x" + snapshot.CliqueBoost[slot].ToString("0.00") + "\n" +
           "  neighbours x" + snapshot.LogicBoost[slot].ToString("0.00") + "\n" +
           "  focus x" + snapshot.FocusBoost.ToString("0.00");

    public static string EffectLine(SkillAtlas atlas, SkillGraphSnapshot snapshot, int slot)
    {
        int skill = snapshot.Skill[slot];
        var channel = atlas.SkillAt(skill).Channel;
        if (channel == SkillChannel.None) return "No direct effect yet";

        var state = snapshot.State[slot];
        string label = ChannelLabel(channel);
        if (state != SkillVertexState.Open && state != SkillVertexState.Available) return label + ": inactive";
        return label + " " + Percent(snapshot.Effect[slot]) + "\nNext level " + Percent(snapshot.NextEffect[slot]);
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
        return builder.Length > 0 ? "Grows with " + builder : "No action trains this skill";
    }
}
