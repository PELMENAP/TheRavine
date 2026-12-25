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
            && (info.FoodKind == FoodKind.Plant || info.FoodKind == FoodKind.Toxic);

        public static float Nutrition(FoodKind kind, in SimulationRules.RulesFrame r)
            => kind == FoodKind.Toxic ? r.EatEnergyFood * r.ToxicNutritionMul : r.EatEnergyFood;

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

            const CraftChannel Channels = CraftChannel.Yield | CraftChannel.Poison;
            float raw = Nutrition(info.FoodKind, in r) * info.YieldMul * CraftLaw.YieldOf(quality, Channels);
            float yield = body.EatYield(info.FoodKind, in r);
            float gain = raw * yield;
            if (!(gain > 0f)) return EatResult.NotReady;
            if (!CreatureCore.FitsStomach(digestion, gain, in r)) return EatResult.Full;
            if (ledger != null && !ledger.TryDebit(info.InventoryItemInfo, 1, quality)) return EatResult.NoStock;

            taken = CreatureCore.Ingest(digestion, raw, yield, out _, out _);
            body.NoteEaten();
            if (r.TraitsOf(info.FoodKind).Toxicity > 0f || CraftLaw.Poisons(quality, Channels, roll)) damage = r.ToxicDamage;
            return EatResult.Ok;
        }
    }
}
