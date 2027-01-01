using System.Collections.Generic;
using Unity.Mathematics;
using TheRavine.EntityControl.Virology;

namespace TheRavine.EntityControl
{
    // Server-authoritative state for food items (including meat/corpses) carried in a player's inventory.
    // Mirrors EntityModel._heldFood via FoodThing so energy, freshness/spoilage, and ViralPayload stay intact
    // without trusting client payloads. Energy held here is booked as GutHold on pickup and GutRelease on exit.
    public sealed class PlayerCarriedFood
    {
        public struct Entry
        {
            public FoodThing Thing;
            public FoodKind Kind;
            public double LastTick;
        }

        private readonly Dictionary<string, List<Entry>> _byItem = new(System.StringComparer.Ordinal);
        private readonly List<string> _keysBuffer = new();
        public int Count { get; private set; }

        public int CountOf(string itemId)
            => !string.IsNullOrEmpty(itemId) && _byItem.TryGetValue(itemId, out var list) ? list.Count : 0;

        public bool TryPeek(string itemId, out Entry entry)
        {
            entry = default;
            if (string.IsNullOrEmpty(itemId) || !_byItem.TryGetValue(itemId, out var list) || list.Count == 0) return false;
            entry = list[0];
            return true;
        }

        // Moves ownership of lifted's ViralPayload and Origin into the queue and books GutHold.
        public void Push(string itemId, ref FoodThing lifted, FoodKind kind, double now, EnergyLedger ledger)
        {
            if (string.IsNullOrEmpty(itemId))
            {
                ChunkFoodIndex.DiscardThing(null, ref lifted);
                return;
            }
            if (!_byItem.TryGetValue(itemId, out var list))
            {
                list = new List<Entry>(4);
                _byItem[itemId] = list;
            }
            float energy = math.max(lifted.Energy, 0f);
            list.Add(new Entry { Thing = lifted, Kind = kind, LastTick = now });
            Count++;
            lifted = FoodThing.Empty;
            if (ledger != null && energy > 0f) ledger.Flows.GutHold += energy;
        }

        // Pops the oldest tracked entry for itemId, applying meat spoilage up to `now` (returning spoiled matter to soil).
        public bool TryPop(string itemId, double now, float2 at, ChunkFoodIndex foodIndex, EnergyLedger ledger,
            in SimulationRules.RulesFrame r, out Entry entry)
        {
            entry = default;
            if (string.IsNullOrEmpty(itemId) || !_byItem.TryGetValue(itemId, out var list) || list.Count == 0) return false;
            entry = list[0];
            list.RemoveAt(0);
            Count--;
            if (list.Count == 0) _byItem.Remove(itemId);
            ApplySpoilage(ref entry, now, at, foodIndex, ledger, in r);
            return true;
        }

        // Restores a popped entry back to the front of the queue when an action is refused.
        public void Unpop(string itemId, ref Entry entry)
        {
            if (string.IsNullOrEmpty(itemId))
            {
                ChunkFoodIndex.DiscardThing(null, ref entry.Thing);
                return;
            }
            if (!_byItem.TryGetValue(itemId, out var list))
            {
                list = new List<Entry>(4);
                _byItem[itemId] = list;
            }
            list.Insert(0, entry);
            Count++;
            entry = default;
        }

        // Advances spoilage on every carried meat chunk; entries decaying below CorpseMinEnergy return remaining
        // matter to humus via ChunkFoodIndex.ReturnToSoil, release ViralPayload, and are appended to `spoiled`.
        public int TickSpoilage(double now, float2 at, ChunkFoodIndex foodIndex, EnergyLedger ledger,
            in SimulationRules.RulesFrame r, List<string> spoiled = null)
        {
            if (Count == 0) return 0;

            _keysBuffer.Clear();
            foreach (string key in _byItem.Keys) _keysBuffer.Add(key);

            int lost = 0;
            for (int k = 0; k < _keysBuffer.Count; k++)
            {
                string id = _keysBuffer[k];
                if (!_byItem.TryGetValue(id, out var list)) continue;
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    Entry entry = list[i];
                    if (ApplySpoilage(ref entry, now, at, foodIndex, ledger, in r))
                    {
                        list.RemoveAt(i);
                        Count--;
                        lost++;
                        spoiled?.Add(id);
                    }
                    else
                    {
                        list[i] = entry;
                    }
                }
                if (list.Count == 0) _byItem.Remove(id);
            }
            return lost;
        }

        // Returns all tracked entries to the soil and frees any rented viral payloads.
        public void DiscardAll(float2 at, ChunkFoodIndex foodIndex, EnergyLedger ledger, bool asSpoil = false)
        {
            if (Count == 0)
            {
                _byItem.Clear();
                return;
            }
            foreach (var pair in _byItem)
            {
                var list = pair.Value;
                for (int i = 0; i < list.Count; i++)
                {
                    FoodThing thing = list[i].Thing;
                    ReturnToSoil(foodIndex, ledger, at, thing.Energy, asSpoil);
                    ChunkFoodIndex.DiscardThing(foodIndex, ref thing);
                }
                list.Clear();
            }
            _byItem.Clear();
            Count = 0;
        }

        // Books energy leaving carried state into soil (SoilReturn) plus decay/death loss so EnergyLedger stays closed.
        public static float ReturnToSoil(ChunkFoodIndex foodIndex, EnergyLedger ledger, float2 at, float energy, bool isSpoil)
        {
            if (!(energy > 0f)) return 0f;
            float stored = foodIndex != null ? foodIndex.ReturnToSoil(at.x, at.y, energy) : 0f;
            if (ledger != null)
            {
                ledger.Flows.GutRelease += energy;
                ledger.Flows.SoilReturn += stored;
                float lost = energy - stored;
                if (isSpoil) ledger.Flows.CorpseSpoil += lost;
                else ledger.Flows.DeathLoss += lost;
            }
            return stored;
        }

        // Returns true when the entry spoiled completely and must be removed from inventory.
        private static bool ApplySpoilage(ref Entry entry, double now, float2 at, ChunkFoodIndex foodIndex, EnergyLedger ledger,
            in SimulationRules.RulesFrame r)
        {
            if (entry.Kind != FoodKind.Meat) return false;
            float dt = (float)math.max(now - entry.LastTick, 0.0);
            entry.LastTick = now;
            if (!(dt > 0f) || !(entry.Thing.Energy > 0f)) return !(entry.Thing.Energy >= r.CorpseMinEnergy);

            float before = entry.Thing.Energy;
            float after = before * math.exp(-dt / math.max(r.CorpseSpoilTau, 1e-3f));
            if (after >= r.CorpseMinEnergy)
            {
                entry.Thing.Energy = after;
                ReturnToSoil(foodIndex, ledger, at, before - after, true);
                return false;
            }

            ReturnToSoil(foodIndex, ledger, at, before, true);
            entry.Thing.Energy = 0f;
            entry.Thing.Infected = false;
            ChunkFoodIndex.DiscardThing(foodIndex, ref entry.Thing);
            return true;
        }
    }
}
