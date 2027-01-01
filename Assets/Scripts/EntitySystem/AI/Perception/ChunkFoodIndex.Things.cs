using Unity.Mathematics;

using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.EntityControl.Virology;

// The state of a food item that a body holds: all that the ground knew about it.
public struct FoodThing
{
    public float Energy;
    public byte  Maturity;
    public bool  Infected;
    public bool  Fruit;
    public int   Origin;
    public ViralPayload Payload;

    public static FoodThing Empty => new FoodThing { Origin = FruitOrigin.None };
}

public sealed partial class ChunkFoodIndex
{
    // Who put what, for the log only.
    public HandleLog Handled { get; set; }

    // The cell of the last pile TryAddCorpse made.
    public long LastCorpseCell { get; private set; }

    // The build cell a natural object of this food cell stands on.
    public static long AnchorOf(long foodCell)
        => Position2Int.Pack(Position2Int.GetX(foodCell) * MapGenerator.TerrainScale, Position2Int.GetY(foodCell) * MapGenerator.TerrainScale);

    // Reads the state of the item in a cell and takes its virus and seed over. The item itself leaves the ground through WorldEdits;
    // call SettleThing on the same cell when it could not.
    public bool TryLiftThing(long cell, out FoodThing thing)
    {
        thing = FoodThing.Empty;
        if (!TryLocate(cell, out var fc, out _, out int idx, out ObjectInfo food) || food.FoodKind == FoodKind.Large) return false;

        if (food.FoodKind == FoodKind.Meat)
        {
            thing.Energy = _meat.TryGetValue(cell, out float left) ? left : SimulationRules.Frame.CorpseFallbackEnergy;
            RemoveMeat(cell);
        }
        else
        {
            thing.Energy = NutritionOf(fc, idx, food);
        }
        thing.Maturity = fc.Maturity[idx];
        thing.Infected = (fc.Infected[idx / Size] & (1UL << (idx & ChunkMask))) != 0UL;
        if (_payloads.TryRemove(cell, out ViralPayload payload))
        {
            thing.Payload = payload;
            MarkEcology(cell);
        }
        if (_fruit.TryRemove(cell, out int origin))
        {
            thing.Fruit  = true;
            thing.Origin = origin;
        }
        return true;
    }

    // Gives the item standing in a cell the state it was held with. The state is the ground's afterwards.
    public bool SettleThing(long cell, ref FoodThing thing)
    {
        if (!TryLocate(cell, out var fc, out _, out int idx, out ObjectInfo food)) return false;

        if (food.FoodKind == FoodKind.Meat)
        {
            fc.Maturity[idx] = thing.Maturity;
            SetMeat(cell, thing.Energy);
        }
        else
        {
            double before = NutritionOf(fc, idx, food);
            fc.Maturity[idx] = thing.Maturity;
            AddFood(fc, NutritionOf(fc, idx, food) - before);
        }

        ulong bit = 1UL << (idx & ChunkMask);
        DropPayload(cell);
        DropFruit(cell);
        fc.Infected[idx / Size] = thing.Infected ? fc.Infected[idx / Size] | bit : fc.Infected[idx / Size] & ~bit;
        if (thing.Payload.Codons != null)
        {
            _payloads[cell] = thing.Payload;
            MarkEcology(cell);
        }
        if (thing.Fruit) _fruit[cell] = thing.Origin;
        thing = FoodThing.Empty;
        return true;
    }

    // Brings the food totals of a cell's chunk up to date after an edit of the world.
    public void RefreshCell(long cell)
        => Resolve(Position2Int.Pack(Position2Int.GetX(cell) >> ChunkShift, Position2Int.GetY(cell) >> ChunkShift), out _);

    // Frees what a held item carried when nobody will read it.
    public static void DiscardThing(ChunkFoodIndex index, ref FoodThing thing)
    {
        if (thing.Origin >= 0) index?.Origins.Release(thing.Origin);
        ViralPayloadPool.Release(ref thing.Payload);
        thing = FoodThing.Empty;
    }
}
