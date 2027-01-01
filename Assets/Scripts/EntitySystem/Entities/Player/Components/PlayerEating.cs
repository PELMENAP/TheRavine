using Unity.Mathematics;
using TheRavine.EntityControl.Virology;

namespace TheRavine.EntityControl
{
    public enum EatResult : byte
    {
        Ok,
        Dead,
        NotFood,
        NoStock,
        Full,
        NotReady,
    }

    public static class PlayerEating
    {
        public static bool IsEdible(ObjectInfo info)
            => info != null && info.IsFood && info.InventoryItemInfo != null
            && (info.FoodKind == FoodKind.Plant || info.FoodKind == FoodKind.Toxic || info.FoodKind == FoodKind.Meat);

        public static float Nutrition(FoodKind kind, in SimulationRules.RulesFrame r)
            => kind == FoodKind.Toxic ? r.EatEnergyFood * r.ToxicNutritionMul
            : kind == FoodKind.Meat ? r.CorpseFallbackEnergy
            : r.EatEnergyFood;

        // quality is that of the unit eaten, roll a number in 0..1 that decides whether a toxic flaw hurts.
        public static EatResult Try(PlayerBody body, DigestionComponent digestion, ObjectInfo info, PlayerItemLedger ledger,
            in SimulationRules.RulesFrame r, out float taken, out float damage,
            ItemQuality quality = default, float roll = 1f)
        {
            taken = 0f;
            damage = 0f;
            if (body == null || !body.IsAvailable) return EatResult.Dead;
            if (digestion == null) return EatResult.NotReady;
            if (!IsEdible(info)) return EatResult.NotFood;
            if (digestion.Fill >= body.Genes.SatedFill) return EatResult.Full;

            float raw = Nutrition(info.FoodKind, in r) * info.YieldMul * CraftLaw.YieldOf(quality, CraftLaw.FoodChannels);
            float yield = body.EatYield(info.FoodKind, in r);
            float gain = raw * yield;
            if (!(gain > 0f)) return EatResult.NotReady;
            if (!CreatureCore.FitsStomach(digestion, gain, in r)) return EatResult.Full;
            if (ledger != null && !ledger.TryDebit(info.InventoryItemInfo, 1, quality)) return EatResult.NoStock;

            taken = CreatureCore.Ingest(digestion, raw, yield, out _, out _);
            body.NoteEaten();
            if (r.TraitsOf(info.FoodKind).Toxicity > 0f || CraftLaw.Poisons(quality, CraftLaw.FoodChannels, roll))
                damage = r.ToxicDamage * math.clamp(body.Equipment.ToxinMul, 0f, 1f);
            return EatResult.Ok;
        }

        // Eats a food item using its server-tracked FoodThing (energy, freshness/spoilage, viral payload) when present.
        // Spoiled energy and quality loss return to soil via ChunkFoodIndex.ReturnToSoil; energy ledger stays closed.
        public static EatResult TryCarried(PlayerBody body, DigestionComponent digestion, ObjectInfo info, PlayerItemLedger ledger,
            PlayerCarriedFood carriedFood, float2 at, ChunkFoodIndex foodIndex, EnergyLedger energy, InfectionService infection,
            in SimulationRules.RulesFrame r, out float taken, out float damage,
            ItemQuality quality = default, float roll = 1f)
        {
            taken = 0f;
            damage = 0f;
            if (body == null || !body.IsAvailable) return EatResult.Dead;
            if (digestion == null) return EatResult.NotReady;
            if (!IsEdible(info)) return EatResult.NotFood;
            if (digestion.Fill >= body.Genes.SatedFill) return EatResult.Full;
            if (ledger != null && ledger.Count(info.InventoryItemInfo, quality) < 1) return EatResult.NoStock;

            string itemId = info.InventoryItemInfo.id;
            if (carriedFood == null || !carriedFood.TryPop(itemId, SimulationClock.TimeD, at, foodIndex, energy, in r, out PlayerCarriedFood.Entry entry))
                return Try(body, digestion, info, ledger, in r, out taken, out damage, quality, roll);

            if (entry.Kind == FoodKind.Meat && !(entry.Thing.Energy > 0f))
            {
                ledger?.TryDebit(info.InventoryItemInfo, 1, quality);
                return EatResult.Ok;
            }

            float qualityYield = CraftLaw.YieldOf(quality, CraftLaw.FoodChannels);
            float flawLost = entry.Thing.Energy * (1f - qualityYield);
            float raw = entry.Thing.Energy - flawLost;
            float yield = body.EatYield(info.FoodKind, in r);
            float gain = raw * yield;
            if (!(gain > 0f))
            {
                carriedFood.Unpop(itemId, ref entry);
                return EatResult.NotReady;
            }
            if (!CreatureCore.FitsStomach(digestion, gain, in r))
            {
                carriedFood.Unpop(itemId, ref entry);
                return EatResult.Full;
            }
            if (ledger != null && !ledger.TryDebit(info.InventoryItemInfo, 1, quality))
            {
                carriedFood.Unpop(itemId, ref entry);
                return EatResult.NoStock;
            }

            PlayerCarriedFood.ReturnToSoil(foodIndex, energy, at, flawLost, false);
            if (energy != null)
            {
                energy.Flows.GutRelease += raw;
                energy.Flows.StoreLoss += raw;
            }

            taken = CreatureCore.Ingest(digestion, raw, yield, out _, out _);
            body.Colony?.Stats?.RecordFoodEaten(raw);
            body.NoteEaten();

            if (entry.Thing.Infected && entry.Thing.Payload.Codons != null)
                infection?.InfectFromPayload(body.Virology, in entry.Thing.Payload);
            ChunkFoodIndex.DiscardThing(foodIndex, ref entry.Thing);

            if (r.TraitsOf(info.FoodKind).Toxicity > 0f || CraftLaw.Poisons(quality, CraftLaw.FoodChannels, roll))
                damage = r.ToxicDamage * math.clamp(body.Equipment.ToxinMul, 0f, 1f);
            return EatResult.Ok;
        }
    }
}
