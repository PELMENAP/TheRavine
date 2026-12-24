using System.Collections.Generic;
using Unity.Mathematics;

using TheRavine.Extensions;

namespace TheRavine.EntityControl
{
    // Where the player's things were picked up, on the server: taking and putting teach the player by the same rule as any creature,
    // only when the thing was moved far enough. Things in a pocket have no identity, so a kind remembers its last pick-up and a count.
    public sealed class PlayerHandling
    {
        private struct Picked
        {
            public long Origin;
            public int  Count;
        }

        private readonly Dictionary<int, Picked> _picked = new();

        public void NotePicked(int objectId, int amount, long cell)
        {
            _picked.TryGetValue(objectId, out Picked p);
            p.Origin = cell;
            p.Count += math.max(amount, 1);
            _picked[objectId] = p;
        }

        // True when the thing teaches. moved: it was picked up before, so the pick-up is taught now too; a thing that was made or bought has no origin.
        public bool TryPut(int objectId, float2 at, float minDistance, out bool moved)
        {
            moved = false;
            if (!_picked.TryGetValue(objectId, out Picked p)) return true;

            if (--p.Count > 0) _picked[objectId] = p;
            else _picked.Remove(objectId);
            moved = math.distance(new float2(Position2Int.GetX(p.Origin), Position2Int.GetY(p.Origin)), at) >= minDistance;
            return moved;
        }
    }
}
