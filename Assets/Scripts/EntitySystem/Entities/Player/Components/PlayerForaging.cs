using Unity.Mathematics;

using TheRavine.EntityControl.Virology;

namespace TheRavine.EntityControl
{
    public enum ForageResult : byte
    {
        Plant,
        Meat,
        Hunted,
        Store,
        Raid,
        Missed,
        Full,
        Poisonous,
        KeptForYoung,
        StoreEmpty,
        Nothing,
        Dead,
        NotReady,
    }

    // Eating what is at hand by the order of EatCommand: food in reach, the store of the own nest, a foreign store; a critter in reach is struck
    // when there is nothing else. Player bodies are outside the tracked stocks, so what one eats leaves them as StoreLoss.
    public static class PlayerForaging
    {
        public static bool Fed(ForageResult result) => result <= ForageResult.Raid;

        public static ForageResult Try(PlayerBody body, DigestionComponent digestion, ChunkFoodIndex index, ColonyRegistry colonies,
            InfectionService infection, EnergyLedger energy, float2 at, in SimulationRules.RulesFrame r, out float damage)
        {
            damage = 0f;
            if (body == null || !body.IsAvailable) return ForageResult.Dead;
            if (digestion == null) return ForageResult.NotReady;
            if (digestion.Fill >= body.Genes.SatedFill) return ForageResult.Full;

            ForageResult ground = TryGround(body, digestion, index, infection, energy, at, in r, out damage);
            if (Fed(ground) || ground == ForageResult.Full) return ground;

            ForageResult store = TryStore(body, digestion, energy, at, in r);
            if (Fed(store) || store == ForageResult.Full) return store;

            ForageResult raid = TryRaid(body, digestion, colonies, energy, at, in r);
            if (Fed(raid) || raid == ForageResult.Full) return raid;

            ForageResult hunt = TryHunt(body, digestion, index, infection, energy, at, in r, out damage);
            if (hunt != ForageResult.Nothing) return hunt;
            return ground == ForageResult.Poisonous ? ground : store;
        }

        // Large food needs a second eater and poison is a choice: both are left to the hand that picks them up.
        private static ForageResult TryGround(PlayerBody body, DigestionComponent digestion, ChunkFoodIndex index, InfectionService infection,
            EnergyLedger energy, float2 at, in SimulationRules.RulesFrame r, out float damage)
        {
            damage = 0f;
            int colonyId = body.Colony != null ? body.Colony.ColonyId : 0;
            if (index == null || !index.TryFindNearestFood(at.x, at.y, r.EatRange, out long cell, out _, colonyId)
                || !index.TryGetKind(cell, out FoodKind kind, out _)) return ForageResult.Nothing;
            if (kind == FoodKind.Toxic) return ForageResult.Poisonous;
            if (kind == FoodKind.Large) return ForageResult.Nothing;

            float yield = body.EatYield(kind, in r);
            float most = kind == FoodKind.Meat ? r.CorpseBiteEnergy : r.EatEnergyFood * index.YieldOfThing(cell);
            if (!(yield > 0f)) return ForageResult.Nothing;
            if (!CreatureCore.FitsStomach(digestion, most * yield, in r)) return ForageResult.Full;
            if (!index.TryClaim(cell, null, SimulationClock.TimeD, out var claim, true)) return ForageResult.Nothing;
            index.Handled?.NoteTaken(ChunkFoodIndex.AnchorOf(cell), 0);

            if (claim.Infected && index.TryTakePayload(cell, out var payload))
            {
                infection?.InfectFromPayload(body.Virology, in payload);
                ViralPayloadPool.Release(ref payload);
            }
            float seed = 0f;
            if (claim.Origin >= 0)
            {
                damage = CreatureCore.ToxinCost(index.ToxinOf(claim.Origin), in r, body.Equipment.ToxinMul);
                if (energy != null) seed = CreatureCore.TakeSeed(ref body.Gut, index, claim.Origin, claim.Energy, in r, ref energy.Flows);
                else index.FreeOrigin(claim.Origin);
            }
            Eat(body, digestion, energy, claim.Energy - seed, yield);
            return kind == FoodKind.Meat ? ForageResult.Meat : ForageResult.Plant;
        }

        // The portion, the cost and the juvenile reserve of an agent; whether a juvenile is near is not looked up, as in ComputeStoredFood.
        private static ForageResult TryStore(PlayerBody body, DigestionComponent digestion, EnergyLedger energy, float2 at,
            in SimulationRules.RulesFrame r)
        {
            NestState nest = body.Nest;
            if (nest == null || !CreatureCore.AtNest(nest, at, body.AtNest, in r)) return ForageResult.Nothing;
            if (nest.Storage < r.NestEatPortion * r.NestFoodMinPortionFraction || !(nest.Storage > 0f)) return ForageResult.StoreEmpty;
            if (nest.Storage < r.NestJuvenileReserve && body.TimeAlive >= r.JuvenileTime && body.Colony.JuvenileCount > 0)
                return ForageResult.KeptForYoung;

            float yield = body.EatYield(FoodKind.Plant, in r);
            float cost = math.max(body.NestFoodCost, 1e-3f);
            float take = math.min(nest.Storage, r.NestEatPortion * cost);
            if (!CreatureCore.FitsStomach(digestion, take / cost * yield, in r)) return ForageResult.Full;

            nest.Storage -= take;
            body.Colony.Stats?.RecordStorageEaten(take);
            if (energy != null) energy.Flows.StoreLoss += take - take / cost;
            Eat(body, digestion, energy, take / cost, yield);
            return ForageResult.Store;
        }

        private static ForageResult TryRaid(PlayerBody body, DigestionComponent digestion, ColonyRegistry colonies, EnergyLedger energy,
            float2 at, in SimulationRules.RulesFrame r)
        {
            ColonyState owner = colonies?.NestAt(at);
            if (owner == null || ReferenceEquals(owner, body.Colony)) return ForageResult.Nothing;

            float yield = body.EatYield(FoodKind.Plant, in r);
            if (!CreatureCore.FitsStomach(digestion, r.NestRaidPortion * yield, in r)) return ForageResult.Full;
            float raided = NestRaid.Bite(owner, body.Colony != null ? body.Colony.ColonyId : -1, at, in r);
            if (!(raided > 0f)) return ForageResult.Nothing;
            Eat(body, digestion, energy, raided, yield);
            return ForageResult.Raid;
        }

        // A struck critter falls as a corpse, and the first bite is taken from it at once.
        private static ForageResult TryHunt(PlayerBody body, DigestionComponent digestion, ChunkFoodIndex index, InfectionService infection,
            EnergyLedger energy, float2 at, in SimulationRules.RulesFrame r, out float damage)
        {
            damage = 0f;
            var critters = index?.Critters;
            if (critters == null || !critters.TryFindNearest(at, body.Tuning.AttackRange, out _, out _, out _)) return ForageResult.Nothing;
            if (!body.StrikeCritter(index, at, in r, out _)) return ForageResult.Missed;
            TryGround(body, digestion, index, infection, energy, at, in r, out damage);
            return ForageResult.Hunted;
        }

        private static void Eat(PlayerBody body, DigestionComponent digestion, EnergyLedger energy, float portion, float yield)
        {
            CreatureCore.Ingest(digestion, portion, yield, out _, out _);
            if (energy != null) energy.Flows.StoreLoss += portion;
            body.Colony?.Stats?.RecordFoodEaten(portion);
            body.NoteEaten();
        }
    }
}
