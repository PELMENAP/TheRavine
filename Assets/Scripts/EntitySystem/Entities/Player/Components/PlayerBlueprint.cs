using Unity.Mathematics;
using TheRavine.Generator;
using TheRavine.ObjectControl;

namespace TheRavine.EntityControl
{
    public enum BlueprintRefusal : byte
    {
        None,
        Rate,
        Argument,
        Inactive,
        OutOfReach,
        NotReady,
        Unknown,
        World,
    }

    public struct BlueprintOutcome
    {
        public BlueprintRefusal Refusal;
        public int Cells;
        public BlueprintResult Report;

        public bool Ok => Refusal == BlueprintRefusal.None;
    }

    public readonly struct LedgerStock : IBlueprintStock
    {
        private readonly PlayerItemLedger ledger;
        private readonly ObjectInfoRegistry registry;

        public LedgerStock(PlayerItemLedger ledger, ObjectInfoRegistry registry)
        {
            this.ledger = ledger;
            this.registry = registry;
        }

        public int StockOf(int objectId) => ledger.Count(registry.Get(objectId)?.InventoryItemInfo);
    }

    public static class PlayerBlueprint
    {
        public static BlueprintOutcome Try(ref RateBudget budget, double now, float rate, float burst, bool active,
            MapGenerator generator, ObjectInfoRegistry registry, PlayerItemLedger ledger,
            float2 self, float reach, long anchor, int blueprintId)
        {
            if (!budget.TryConsume(now, rate, burst)) return Refused(BlueprintRefusal.Rate, 1);
            if ((uint)blueprintId > ushort.MaxValue) return Refused(BlueprintRefusal.Argument, 1);
            if (!active) return Refused(BlueprintRefusal.Inactive, 1);
            if (!WorldEdits.InReach(self, anchor, reach)) return Refused(BlueprintRefusal.OutOfReach, 1);
            if (generator == null || registry == null) return Refused(BlueprintRefusal.NotReady, 1);

            BlueprintInfo blueprint = registry.GetBlueprint(blueprintId);
            if (blueprint == null) return Refused(BlueprintRefusal.Unknown, 1);

            int cells = blueprint.CellCount;
            if (cells > 1 && !budget.TryConsume(now, rate, burst, cells - 1)) return Refused(BlueprintRefusal.Rate, 1);

            BlueprintResult report = ledger != null
                ? WorldEdits.TryPlaceBlueprint(generator, registry, blueprint, self, reach, anchor, new LedgerStock(ledger, registry))
                : WorldEdits.TryPlaceBlueprint(generator, registry, blueprint, self, reach, anchor, new UnlimitedStock());

            if (ledger != null)
                for (int i = 0; i < report.Placed; i++)
                    ledger.TryDebit(registry.Get(blueprint.CellAt(i).ObjectId)?.InventoryItemInfo, 1);

            return new BlueprintOutcome
            {
                Refusal = report.Result == WorldEditResult.Ok ? BlueprintRefusal.None : BlueprintRefusal.World,
                Cells = cells,
                Report = report,
            };
        }

        private static BlueprintOutcome Refused(BlueprintRefusal refusal, int cells) => new BlueprintOutcome
        {
            Refusal = refusal,
            Cells = cells,
            Report = new BlueprintResult { Failed = -1, Result = WorldEditResult.Refused },
        };
    }
}
