using Unity.Mathematics;

namespace TheRavine.EntityControl
{
    public enum FuelDepositResult : byte
    {
        Ok,
        Dead,
        NoColony,
        NotAtNest,
        NotFuel,
        NoStock,
        NotReady,
    }

    public static class PlayerFuelDeposit
    {
        public static FuelDepositResult Try(PlayerBody body, float2 position, ObjectInfo info, PlayerItemLedger ledger,
            WarmthField warmth, EnergyLedger energy, in SimulationRules.RulesFrame r, out float heat)
        {
            heat = 0f;
            if (body == null || !body.IsAvailable) return FuelDepositResult.Dead;
            var colony = body.Colony;
            if (colony == null || colony.IsWild) return FuelDepositResult.NoColony;
            if (!CreatureCore.AtNest(colony.Nest, position, body.AtNest, in r)) return FuelDepositResult.NotAtNest;
            if (!ObjectSensor.IsFuel(info)) return FuelDepositResult.NotFuel;
            if (warmth == null || !(r.ObjectFuelHeatPerUnit > 0f)) return FuelDepositResult.NotReady;
            if (ledger != null && !ledger.TryDebit(info.InventoryItemInfo, 1)) return FuelDepositResult.NoStock;

            heat = CreatureCore.DepositFuel(warmth, energy, colony.Stats, position, 1, in r);
            if (!(heat > 0f)) return FuelDepositResult.NotReady;
            colony.Tasks.Complete(TaskKind.BringFuel, position, SimulationClock.TimeD, in r);
            return FuelDepositResult.Ok;
        }

        // Safe food goes into the nest storage, as PutCommand stores what an agent carries. The inventory is outside the energy stock, so no flow is booked.
        public static FuelDepositResult TryFood(PlayerBody body, float2 position, ObjectInfo info, PlayerItemLedger ledger,
            in SimulationRules.RulesFrame r, out float stored)
        {
            stored = 0f;
            if (body == null || !body.IsAvailable) return FuelDepositResult.Dead;
            var colony = body.Colony;
            if (colony == null || colony.IsWild) return FuelDepositResult.NoColony;
            if (!CreatureCore.AtNest(colony.Nest, position, body.AtNest, in r)) return FuelDepositResult.NotAtNest;
            if (!IsStorable(info, in r)) return FuelDepositResult.NotFuel;
            float nutrition = PlayerEating.Nutrition(info.FoodKind, in r);
            if (!(nutrition > 0f)) return FuelDepositResult.NotReady;
            if (ledger != null && !ledger.TryDebit(info.InventoryItemInfo, 1)) return FuelDepositResult.NoStock;

            stored = nutrition;
            colony.Nest.Storage += stored;
            colony.Stats?.RecordStorageStored(stored);
            colony.Stats?.RecordInteraction(ColonyStats.Interaction.Delivered);
            colony.Stats?.RecordInteraction(ColonyStats.Interaction.DeliveredEnergy, stored);
            colony.Tasks.Complete(TaskKind.BringFood, position, SimulationClock.TimeD, in r);
            return FuelDepositResult.Ok;
        }

        public static bool IsStorable(ObjectInfo info, in SimulationRules.RulesFrame r)
            => PlayerEating.IsEdible(info) && r.TraitsOf(info.FoodKind).Toxicity <= 0f;
    }
}
