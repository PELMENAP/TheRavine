using Unity.Mathematics;
using UnityEngine;

using TheRavine.EntityControl;
using TheRavine.Generator;
using TheRavine.ObjectControl;

// A market terminal is a trading place that belongs to no colony: a body beside a standing one trades as in a nest, and the fee goes where
// SiteServices.FeeAt sends it, to the vault away from every post.
public static class MarketTerminals
{
    private static readonly StandingObjects Terminals = new(static info => info.IsMarketTerminal);

    public static bool IsNear(MapGenerator map, ObjectInfoRegistry registry, Vector3 body, SimulationRules rules)
        => Terminals.TryFindNearest(map, registry, body, rules.TerminalReach, out _);

    // Every place where a body may trade: a nest or a post first, so that no terminal is looked for there.
    public static bool CanTradeAt(ColonyRegistry colonies, MapGenerator map, ObjectInfoRegistry registry, Vector3 body, SimulationRules rules)
        => SiteServices.CanTradeAt(colonies, new float2(body.x, body.z), rules) || IsNear(map, registry, body, rules);
}
