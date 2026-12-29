using Unity.Mathematics;
using TheRavine.Generator;
using TheRavine.ObjectControl;

namespace TheRavine.EntityControl
{
    public enum PlayerBuildResult : byte
    {
        Placed,
        Mended,
        Rate,
        Inactive,
        NoColony,
        NotReady,
        NoSite,
        NoMaterial,
        NoEnergy,
        Refused,
    }

    // The build request of the player body: the same selection and the same work step an agent takes, with the ledger as the stock.
    public static class PlayerBuilding
    {
        public static PlayerBuildResult Try<TStock>(ref RateBudget budget, double now, float rate, float burst, PlayerBody body, PlayerItemLedger ledger,
            in TStock stock, MapGenerator generator, ObjectInfoRegistry registry, EnergyLedger energy, float2 self, float reach, in SimulationRules.RulesFrame r)
            where TStock : struct, IBlueprintStock
        {
            if (!budget.TryConsume(now, rate, burst)) return PlayerBuildResult.Rate;
            if (body == null || !body.IsAvailable) return PlayerBuildResult.Inactive;
            var colony = body.Colony;
            if (colony == null || colony.IsWild || colony.Sites == null || !r.BuildingsEnabled) return PlayerBuildResult.NoColony;
            if (generator == null || registry == null) return PlayerBuildResult.NotReady;

            var genes = body.Genes;
            if (!BuildingWorks.TrySelect(colony, in genes, self, in stock, generator, registry, in r, now, out var site))
                return BuildingWorks.AnyMaterial(in stock) ? PlayerBuildResult.NoSite : PlayerBuildResult.NoMaterial;

            var outcome = BuildingWorks.Work(site, body.Stats, energy, colony.Stats, in stock, generator, registry, self, reach, in r, now, out int objectId, body.Practice.BuildEfficiency);
            switch (outcome)
            {
                case BuildingWorks.Outcome.Placed:
                    ledger?.TryDebit(registry.Get(objectId)?.InventoryItemInfo, 1, ItemQuality.Sound);
                    return PlayerBuildResult.Placed;
                case BuildingWorks.Outcome.Repaired: return PlayerBuildResult.Mended;
                case BuildingWorks.Outcome.NoMaterial: return PlayerBuildResult.NoMaterial;
                case BuildingWorks.Outcome.NoEnergy: return PlayerBuildResult.NoEnergy;
                case BuildingWorks.Outcome.NoSite: return PlayerBuildResult.NoSite;
                default: return PlayerBuildResult.Refused;
            }
        }
    }
}
