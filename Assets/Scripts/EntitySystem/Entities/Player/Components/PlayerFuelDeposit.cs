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
    }
}
