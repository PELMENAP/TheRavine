using System;
using System.Collections.Generic;
using TheRavine.Generator;
using TheRavine.ObjectControl;

namespace TheRavine.EntityControl
{
    // The units a plan would take, rolled before anything is placed: the most flawed first, each whole or in pieces (CraftLaw.Settle).
    public sealed class BlueprintUnits
    {
        private struct Unit
        {
            public int ObjectId;
            public ItemQuality Quality;
            public bool Whole;
        }

        private readonly ObjectInfoRegistry registry;
        private readonly List<Unit> units = new();

        public BlueprintUnits(IItemStock stock, ObjectInfoRegistry registry, BlueprintInfo blueprint, Func<float> roll)
        {
            this.registry = registry;
            Span<int> ids = stackalloc int[BlueprintInfo.CellCap];
            Span<int> counts = stackalloc int[BlueprintInfo.CellCap];
            int kinds = blueprint.Tally(blueprint.CellCount, ids, counts);
            for (int i = 0; i < kinds; i++) Take(stock, ids[i], counts[i], roll);
        }

        public bool AnyBroken { get; private set; }

        private void Take(IItemStock stock, int objectId, int needed, Func<float> roll)
        {
            string id = registry.Get(objectId)?.InventoryItemInfo?.id;
            int whole = 0;
            for (int below = int.MaxValue; whole < needed;)
            {
                below = stock.NextWorst(id, below, out int held);
                if (below < 0) return;

                ItemQuality quality = ItemQuality.FromKey(below);
                for (int n = 0; n < held && whole < needed; n++)
                {
                    bool survives = quality.IsSound || roll == null || CraftLaw.Settle(quality, roll());
                    units.Add(new Unit { ObjectId = objectId, Quality = quality, Whole = survives });
                    if (survives) whole++;
                    else AnyBroken = true;
                }
            }
        }

        public int WholeOf(int objectId)
        {
            int whole = 0;
            for (int i = 0; i < units.Count; i++)
                if (units[i].ObjectId == objectId && units[i].Whole) whole++;
            return whole;
        }

        // Takes what was used out of the ledger and names it in threes: object id, quality key, units. Refused by the world before the first
        // cell, a plan costs nothing; refused because too much fell apart, it costs the pieces.
        public int[] Spend(BlueprintInfo blueprint, in BlueprintResult report, PlayerItemLedger ledger)
        {
            bool pieces = report.Result == WorldEditResult.FellApart;
            if (report.Placed == 0 && !pieces) return null;

            var spent = new List<int>();
            Span<int> ids = stackalloc int[BlueprintInfo.CellCap];
            Span<int> counts = stackalloc int[BlueprintInfo.CellCap];
            int kinds = blueprint.Tally(report.Placed, ids, counts);
            for (int i = 0; i < units.Count; i++)
            {
                Unit unit = units[i];
                int kind = ids[..kinds].IndexOf(unit.ObjectId);
                bool open = kind >= 0 && counts[kind] > 0;
                if (unit.Whole ? !open : !open && !pieces) continue;
                if (unit.Whole) counts[kind]--;

                ledger?.TryDebit(registry.Get(unit.ObjectId)?.InventoryItemInfo, 1, unit.Quality);
                int last = spent.Count - 3;
                if (last >= 0 && spent[last] == unit.ObjectId && spent[last + 1] == unit.Quality.Key) spent[last + 2]++;
                else
                {
                    spent.Add(unit.ObjectId);
                    spent.Add(unit.Quality.Key);
                    spent.Add(1);
                }
            }
            return spent.ToArray();
        }
    }

    public readonly struct WholeStock : IBlueprintStock
    {
        private readonly BlueprintUnits units;

        public WholeStock(BlueprintUnits units) => this.units = units;

        public int StockOf(int objectId) => units.WholeOf(objectId);
    }
}
