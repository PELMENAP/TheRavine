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
        Flawed,
    }

    public static class PlayerFuelDeposit
    {
        // economy and performer pay the open bounty for the delivery, as they do for an agent.
        public static FuelDepositResult Try(PlayerBody body, float2 position, ObjectInfo info, PlayerItemLedger ledger,
            WarmthField warmth, EnergyLedger energy, in SimulationRules.RulesFrame r, out float heat,
            WorldEconomy economy = null, int performer = 0, ItemQuality quality = default)
        {
            heat = 0f;
            if (body == null || !body.IsAvailable) return FuelDepositResult.Dead;
            var colony = body.Colony;
            if (colony == null || colony.IsWild) return FuelDepositResult.NoColony;
            if (!CreatureCore.AtNest(colony.Nest, position, body.AtNest, in r)) return FuelDepositResult.NotAtNest;
            if (!ObjectSensor.IsFuel(info)) return FuelDepositResult.NotFuel;
            if (warmth == null || !(r.ObjectFuelHeatPerUnit > 0f)) return FuelDepositResult.NotReady;
            if (ledger != null && !ledger.TryDebit(info.InventoryItemInfo, 1, quality)) return FuelDepositResult.NoStock;

            float need = Need(economy, colony, warmth, position, TaskKind.BringFuel, in r);
            heat = CreatureCore.DepositFuel(warmth, energy, colony.Stats, position, 1, in r,
                info.YieldMul * CraftLaw.YieldOf(quality, CraftChannel.Yield) * body.Practice.FlameEfficiency);
            if (!(heat > 0f)) return FuelDepositResult.NotReady;
            colony.Tasks.Complete(TaskKind.BringFuel, position, SimulationClock.TimeD, in r);
            if (need > 0f) economy.Bounties.Pay(colony.ColonyId, TaskKind.BringFuel, performer, heat, need, SimulationClock.TimeD);
            return FuelDepositResult.Ok;
        }

        // Safe food goes into the nest storage, as PutCommand stores what an agent carries. The inventory is outside the energy stock, so no flow is booked.
        public static FuelDepositResult TryFood(PlayerBody body, float2 position, ObjectInfo info, PlayerItemLedger ledger,
            in SimulationRules.RulesFrame r, out float stored, WorldEconomy economy = null, int performer = 0)
        {
            stored = 0f;
            if (body == null || !body.IsAvailable) return FuelDepositResult.Dead;
            var colony = body.Colony;
            if (colony == null || colony.IsWild) return FuelDepositResult.NoColony;
            if (!CreatureCore.AtNest(colony.Nest, position, body.AtNest, in r)) return FuelDepositResult.NotAtNest;
            if (!IsStorable(info, in r)) return FuelDepositResult.NotFuel;
            float nutrition = PlayerEating.Nutrition(info.FoodKind, in r) * info.YieldMul;
            if (!(nutrition > 0f)) return FuelDepositResult.NotReady;
            if (ledger != null && !ledger.TryDebit(info.InventoryItemInfo, 1, ItemQuality.Sound)) return FuelDepositResult.NoStock;

            stored = nutrition;
            float need = Need(economy, colony, null, position, TaskKind.BringFood, in r);
            colony.Nest.Storage += stored;
            body.RecordStored(stored);
            colony.Stats?.RecordStorageStored(stored);
            colony.Stats?.RecordInteraction(ColonyStats.Interaction.Delivered);
            colony.Stats?.RecordInteraction(ColonyStats.Interaction.DeliveredEnergy, stored);
            colony.Tasks.Complete(TaskKind.BringFood, position, SimulationClock.TimeD, in r);
            if (need > 0f) economy.Bounties.Pay(colony.ColonyId, TaskKind.BringFood, performer, stored, need, SimulationClock.TimeD);
            return FuelDepositResult.Ok;
        }

        // Stores a carried food item using its server-tracked FoodThing energy (after spoilage); viral payloads are dropped on storage, matching PackHeldFood.
        public static FuelDepositResult TryCarriedFood(PlayerBody body, float2 position, ObjectInfo info, PlayerItemLedger ledger,
            PlayerCarriedFood carriedFood, ChunkFoodIndex foodIndex, EnergyLedger energy, in SimulationRules.RulesFrame r,
            out float stored, WorldEconomy economy = null, int performer = 0)
        {
            stored = 0f;
            if (body == null || !body.IsAvailable) return FuelDepositResult.Dead;
            var colony = body.Colony;
            if (colony == null || colony.IsWild) return FuelDepositResult.NoColony;
            if (!CreatureCore.AtNest(colony.Nest, position, body.AtNest, in r)) return FuelDepositResult.NotAtNest;
            if (!IsStorable(info, in r)) return FuelDepositResult.NotFuel;
            if (ledger != null && ledger.Count(info.InventoryItemInfo, ItemQuality.Sound) < 1) return FuelDepositResult.NoStock;

            string itemId = info.InventoryItemInfo.id;
            if (carriedFood == null || !carriedFood.TryPop(itemId, SimulationClock.TimeD, position, foodIndex, energy, in r, out PlayerCarriedFood.Entry entry))
                return TryFood(body, position, info, ledger, in r, out stored, economy, performer);

            if (!(entry.Thing.Energy > 0f))
            {
                ledger?.TryDebit(info.InventoryItemInfo, 1, ItemQuality.Sound);
                ChunkFoodIndex.DiscardThing(foodIndex, ref entry.Thing);
                return FuelDepositResult.NotReady;
            }
            if (ledger != null && !ledger.TryDebit(info.InventoryItemInfo, 1, ItemQuality.Sound))
            {
                carriedFood.Unpop(itemId, ref entry);
                return FuelDepositResult.NoStock;
            }

            stored = entry.Thing.Energy;
            if (energy != null) energy.Flows.GutRelease += stored;
            ChunkFoodIndex.DiscardThing(foodIndex, ref entry.Thing);

            float need = Need(economy, colony, null, position, TaskKind.BringFood, in r);
            colony.Nest.Storage += stored;
            body.RecordStored(stored);
            colony.Stats?.RecordStorageStored(stored);
            colony.Stats?.RecordInteraction(ColonyStats.Interaction.Delivered);
            colony.Stats?.RecordInteraction(ColonyStats.Interaction.DeliveredEnergy, stored);
            colony.Tasks.Complete(TaskKind.BringFood, position, SimulationClock.TimeD, in r);
            if (need > 0f) economy.Bounties.Pay(colony.ColonyId, TaskKind.BringFood, performer, stored, need, SimulationClock.TimeD);
            return FuelDepositResult.Ok;
        }

        // Rock goes into the nest's stone stock, as EntityModel.DepositStone puts it there; the blocks come out of it later (StoneWorks).
        public static FuelDepositResult TryStone(PlayerBody body, float2 position, ObjectInfo info, PlayerItemLedger ledger,
            SimulationRules rules, in SimulationRules.RulesFrame r, out float blocks)
        {
            blocks = 0f;
            if (body == null || !body.IsAvailable) return FuelDepositResult.Dead;
            var colony = body.Colony;
            if (colony == null || colony.IsWild) return FuelDepositResult.NoColony;
            if (!CreatureCore.AtNest(colony.Nest, position, body.AtNest, in r)) return FuelDepositResult.NotAtNest;
            if (!ObjectSensor.IsStone(info)) return FuelDepositResult.NotFuel;
            float yield = rules.StoneBlocks(info.StoneSize);
            if (!(yield > 0f)) return FuelDepositResult.NotReady;
            if (ledger != null && !ledger.TryDebit(info.InventoryItemInfo, 1, ItemQuality.Sound)) return FuelDepositResult.NoStock;

            blocks = yield * body.Practice.MineSpeed;
            body.Train(SkillEvent.Mine);
            colony.Nest.Stone += blocks;
            return FuelDepositResult.Ok;
        }

        private static float Need(WorldEconomy economy, ColonyState colony, WarmthField warmth, float2 position, TaskKind kind,
            in SimulationRules.RulesFrame r)
        {
            if (economy == null || economy.Bounties.Count == 0) return 0f;
            ColonyTaskBoard.ReadNeed(colony, warmth, position, in r, out float warmthHere, out float storage);
            return ColonyTaskBoard.Need(kind, warmthHere, storage, in r);
        }

        // The store is below the level at which the colony itself posts a food task.
        public static bool IsStarving(PlayerBody body, in SimulationRules.RulesFrame r)
            => body?.Nest != null && body.Nest.Storage < r.TaskStorageLow * r.NestStorageNorm;

        public static bool IsStorable(ObjectInfo info, in SimulationRules.RulesFrame r)
            => PlayerEating.IsEdible(info) && r.TraitsOf(info.FoodKind).Toxicity <= 0f;
    }
}
