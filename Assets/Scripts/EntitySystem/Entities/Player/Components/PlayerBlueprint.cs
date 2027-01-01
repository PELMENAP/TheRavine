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
        // What left the stock, in threes: object id, quality key, units (BlueprintUnits).
        public int[] Spent;

        public bool Ok => Refusal == BlueprintRefusal.None;
    }

    // Sound units only: a colony builds with nothing that may fall apart.
    public readonly struct LedgerStock : IBlueprintStock
    {
        private readonly PlayerItemLedger ledger;
        private readonly ObjectInfoRegistry registry;

        public LedgerStock(PlayerItemLedger ledger, ObjectInfoRegistry registry)
        {
            this.ledger = ledger;
            this.registry = registry;
        }

        public int StockOf(int objectId) => ledger.Count(registry.Get(objectId)?.InventoryItemInfo, ItemQuality.Sound);
    }

    // own is the inventory of a host, whose things are not in a ledger; without either the stock has no end.
    public static class PlayerBlueprint
    {
        public static BlueprintOutcome Try(ref RateBudget budget, double now, float rate, float burst, bool active,
            MapGenerator generator, ObjectInfoRegistry registry, PlayerItemLedger ledger,
            float2 self, float reach, long anchor, int blueprintId, IItemStock own = null, System.Func<float> roll = null,
            float feet = 0f, float verticalReach = float.PositiveInfinity)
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

            if (verticalReach != float.PositiveInfinity)
                for (int i = 0; i < cells; i++)
                {
                    var cell = blueprint.CellAt(i);
                    long position = WorldEdits.BlueprintCellPos(anchor, cell.Offset);
                    if (!WorldEdits.InReach(self, position, reach)) return Refused(BlueprintRefusal.OutOfReach, cells);
                    ObjectInfo info = registry.Get(cell.ObjectId);
                    if (info == null) return Refused(BlueprintRefusal.Unknown, cells);
                    if (!AimStand.WithinBuildHeight(feet, generator.PlacementY(position, info, cell.Level), verticalReach))
                        return Refused(BlueprintRefusal.OutOfReach, cells);
                }

            BlueprintResult report;
            int[] spent = null;
            IItemStock stock = ledger ?? own;
            if (stock == null) report = WorldEdits.TryPlaceBlueprint(generator, registry, blueprint, self, reach, anchor, new UnlimitedStock());
            else
            {
                var units = new BlueprintUnits(stock, registry, blueprint, roll);
                report = WorldEdits.TryPlaceBlueprint(generator, registry, blueprint, self, reach, anchor, new WholeStock(units));
                if (report.Result == WorldEditResult.NotOwned && units.AnyBroken) report.Result = WorldEditResult.FellApart;
                spent = units.Spend(blueprint, in report, ledger);
            }

            return new BlueprintOutcome
            {
                Refusal = report.Result == WorldEditResult.Ok ? BlueprintRefusal.None : BlueprintRefusal.World,
                Cells = cells,
                Report = report,
                Spent = spent,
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
