using System;
using Unity.Mathematics;
using TheRavine.ObjectControl;

namespace TheRavine.EntityControl
{
    // Where the body works: what it chose, and what the server reads at its place.
    public struct CraftPlace
    {
        public CraftAmbient Ambient;
        public float Warmth;
        public float Winter;
    }

    // One attempt of a player body by CraftLaw. A refusal changes nothing.
    public static class PlayerCraft
    {
        // stock is what the body owns; ledger, when there is one, is what the server takes from and gives to: a host changes its own inventory
        // by the answer. roll gives numbers in 0..1. returned holds what came back of each part, lostFood the nutrition that did not.
        public static CraftOutcome Try(PlayerBody body, IItemStock stock, PlayerItemLedger ledger, ObjectInfoRegistry registry, CraftCatalog catalog,
            in CraftMix request, in CraftPlace place, double now, float timeTolerance, ref double readyTime, Func<float> roll,
            in SimulationRules.RulesFrame r, out CraftMix returned, out float lostFood)
        {
            returned = default;
            lostFood = 0f;
            if (!r.CraftEnabled) return CraftOutcome.Refuse(CraftRefusal.Off);
            if (body == null || !body.IsAvailable) return CraftOutcome.Refuse(CraftRefusal.Dead);
            if (stock == null || registry == null || catalog == null) return CraftOutcome.Refuse(CraftRefusal.NotReady);
            if (place.Ambient > CraftAmbient.Frost || !request.TryNormalise(r.CraftMinUnits, r.CraftMaxUnitsPerPart, out CraftMix mix))
                return CraftOutcome.Refuse(CraftRefusal.BadMix);

            for (int i = 0; i < mix.Count; i++)
                if (!catalog.IsMaterial(mix.IdAt(i))) return CraftOutcome.Refuse(CraftRefusal.NotMaterial);
            for (int i = 0; i < mix.Count; i++)
                if (stock.CountOf(ItemOf(registry, mix.IdAt(i)).id, ItemQuality.Sound) < mix.UnitsAt(i)) return CraftOutcome.Refuse(CraftRefusal.NoStock);
            // Asked before the result is known, so the refusal gives nothing away: whatever comes out fits an empty slot.
            if (!stock.HasFreeSlot) return CraftOutcome.Refuse(CraftRefusal.NoRoom);

            float strength = CraftLaw.AmbientStrength(place.Ambient, place.Warmth, place.Winter, in r);
            if (place.Ambient != CraftAmbient.None && !(strength > 0f)) return CraftOutcome.Refuse(CraftRefusal.NoAmbient);
            float cost = CraftLaw.CostOf(mix.TotalUnits, in r);
            if (!(body.Stats.En > cost)) return CraftOutcome.Refuse(CraftRefusal.Tired);
            if (now < readyTime) return CraftOutcome.Refuse(CraftRefusal.Busy);

            MaterialVector shift = CraftLaw.ShiftOf(place.Ambient, strength, in r);
            CraftOutcome outcome = CraftLaw.Evaluate(in mix, in shift, catalog, in r);
            if (outcome.Refused) return outcome;

            readyTime = now + CraftLaw.SecondsOf(mix.TotalUnits, in r) * timeTolerance;
            // The bodies of players are in no tracked stock, so what one spends is no flow of EnergyLedger.
            body.Stats.En -= cost;

            returned = mix;
            for (int i = 0; i < mix.Count; i++)
            {
                int id = mix.IdAt(i), units = mix.UnitsAt(i), back = 0;
                if (!outcome.Made)
                    for (int n = 0; n < units; n++)
                        if (CraftLaw.Salvage(roll(), in r)) back++;
                returned.SetUnits(i, back);
                if (!outcome.Made) lostFood += (units - back) * catalog.NutritionOf(id);
                if (back < units) ledger?.TryDebit(ItemOf(registry, id), units - back, ItemQuality.Sound);
            }
            if (outcome.Made) ledger?.Credit(ItemOf(registry, outcome.ResultId), outcome.Units, outcome.Quality);
            return outcome;
        }

        // Takes one made thing apart. It costs nothing but the thing: what does not come back is the price. ledger as in Try.
        public static CraftRefusal TakeApart(PlayerBody body, IItemStock stock, PlayerItemLedger ledger, ObjectInfoRegistry registry, CraftCatalog catalog,
            int objectId, ItemQuality quality, Func<float> roll, in SimulationRules.RulesFrame r, out CraftMix returned, out int number, out float lostFood)
        {
            returned = default;
            number = -1;
            lostFood = 0f;
            if (!r.CraftEnabled) return CraftRefusal.Off;
            if (body == null || !body.IsAvailable) return CraftRefusal.Dead;
            if (stock == null || registry == null || catalog == null) return CraftRefusal.NotReady;
            if (!catalog.TryByResult(objectId, out int index)) return CraftRefusal.NotProduct;
            IInventoryItemInfo item = ItemOf(registry, objectId);
            if (stock.CountOf(item.id, quality) < 1) return CraftRefusal.NoStock;
            ref readonly CraftCatalog.Attractor a = ref catalog.At(index);
            if (stock.FreeSlots < a.Salvage.Count) return CraftRefusal.NoRoom;

            number = a.Number;
            returned = CraftLaw.TakeApart(in a.Salvage, quality, roll);
            lostFood = a.Nutrition;
            ledger?.TryDebit(item, 1, quality);
            for (int i = 0; i < returned.Count; i++)
            {
                int units = returned.UnitsAt(i);
                if (units == 0) continue;
                ObjectInfo part = registry.Get(returned.IdAt(i));
                lostFood -= ObjectTraitsTable.Of(registry, part.Id).Nutrition * units;
                ledger?.Credit(part.InventoryItemInfo, units);
            }
            lostFood = math.max(lostFood, 0f);
            return CraftRefusal.None;
        }

        private static IInventoryItemInfo ItemOf(ObjectInfoRegistry registry, int id) => registry.Get(id).InventoryItemInfo;

        // Things in an inventory are in no tracked stock: what the soil keeps of them enters here.
        public static void ReturnFood(ChunkFoodIndex index, EnergyLedger energy, float2 at, float nutrition)
        {
            float stored = index.ReturnToSoil(at.x, at.y, nutrition);
            if (energy == null) return;
            energy.Flows.SoilReturn += stored;
            energy.Flows.CraftReturn += stored;
        }
    }
}
