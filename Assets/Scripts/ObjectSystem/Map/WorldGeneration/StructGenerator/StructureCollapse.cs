using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Mathematics;

namespace TheRavine.Generator
{
    // Greedy wave function collapse on a grid of at most StructureTable.MaxCells cells and 64 tiles per preset.
    // No backtracking and no restarts: a cell left without options becomes empty. The direct neighbours of every
    // collapsed cell are always constrained, so any two adjacent placed tiles allow each other; deeper propagation
    // only lowers the number of empty cells and is capped by the preset's budget.
    public struct StructureCollapse
    {
        public const int Undecided = -2;
        public const int Empty = -1;

        public NativeArray<ulong> Domain;
        public NativeArray<int> Result;
        private NativeArray<int> open;
        private NativeArray<int> openSlot;
        private NativeArray<int> queue;
        private NativeArray<byte> queued;
        private int openCount;
        private int width;
        private int height;
        public int Contradictions;

        public bool IsCreated => Domain.IsCreated;

        public static StructureCollapse Create(Allocator allocator) => new()
        {
            Domain = new NativeArray<ulong>(StructureTable.MaxCells, allocator),
            Result = new NativeArray<int>(StructureTable.MaxCells, allocator),
            open = new NativeArray<int>(StructureTable.MaxCells, allocator),
            openSlot = new NativeArray<int>(StructureTable.MaxCells, allocator),
            queue = new NativeArray<int>(StructureTable.MaxCells, allocator),
            queued = new NativeArray<byte>(StructureTable.MaxCells, allocator)
        };

        public void Dispose()
        {
            if (Domain.IsCreated) Domain.Dispose();
            if (Result.IsCreated) Result.Dispose();
            if (open.IsCreated) open.Dispose();
            if (openSlot.IsCreated) openSlot.Dispose();
            if (queue.IsCreated) queue.Dispose();
            if (queued.IsCreated) queued.Dispose();
        }

        // Fills Result[0 .. Size.x * Size.y) row by row with a local tile index or Empty; returns the cell count.
        public int Run(in StructurePreset preset, in NativeArray<ulong> allow, in NativeArray<float> weights,
            in NativeArray<StructureSeed> seeds, ref FastRandom rng)
        {
            width = math.clamp(preset.Size.x, 1, StructureTable.MaxSide);
            height = math.clamp(preset.Size.y, 1, StructureTable.MaxSide);
            int cells = width * height;
            ulong full = preset.TileCount >= 64 ? ulong.MaxValue : (1UL << preset.TileCount) - 1UL;

            openCount = cells;
            Contradictions = 0;
            for (int i = 0; i < cells; i++)
            {
                Domain[i] = full;
                Result[i] = Undecided;
                open[i] = i;
                openSlot[i] = i;
                queued[i] = 0;
            }

            bool seeded = false;
            int2 centre = new(width >> 1, height >> 1);
            for (int s = 0; s < preset.SeedCount; s++)
            {
                StructureSeed seed = seeds[preset.SeedStart + s];
                int2 at = centre + seed.Offset;
                if (at.x < 0 || at.y < 0 || at.x >= width || at.y >= height) continue;

                int cell = at.y * width + at.x;
                if (Result[cell] != Undecided || (Domain[cell] & (1UL << seed.Tile)) == 0) continue;
                Collapse(cell, seed.Tile, preset, allow);
                seeded = true;
            }

            if (!seeded)
            {
                int first = rng.Next(cells);
                Collapse(first, Pick(Domain[first], preset.TileStart, weights, ref rng), preset, allow);
            }

            for (int step = 0; openCount > 0 && step < preset.StepBudget; step++)
            {
                int cell = preset.Order == (byte)GenerationSettingsSO.CollapseOrder.LeastOptions
                    ? LeastOptions(ref rng)
                    : open[rng.Next(openCount)];
                Collapse(cell, Pick(Domain[cell], preset.TileStart, weights, ref rng), preset, allow);
            }

            StructurePreset fill = preset;
            fill.PropagationBudget = 0;
            while (openCount > 0)
            {
                int cell = open[rng.Next(openCount)];
                if (preset.GreedyFill) Collapse(cell, Pick(Domain[cell], preset.TileStart, weights, ref rng), fill, allow);
                else MarkEmpty(cell, false);
            }

            return cells;
        }

        private void Collapse(int cell, int tile, in StructurePreset preset, in NativeArray<ulong> allow)
        {
            if (tile < 0)
            {
                MarkEmpty(cell, true);
                return;
            }

            Result[cell] = tile;
            Domain[cell] = 1UL << tile;
            RemoveOpen(cell);
            Propagate(cell, preset, allow);
        }

        private void Propagate(int start, in StructurePreset preset, in NativeArray<ulong> allow)
        {
            int head = 0, count = 1, processed = 0;
            queue[0] = start;
            queued[start] = 1;

            while (count > 0)
            {
                int cur = queue[head];
                head = head + 1 == StructureTable.MaxCells ? 0 : head + 1;
                count--;
                queued[cur] = 0;

                if (cur != start)
                {
                    if (processed >= preset.PropagationBudget) continue;
                    processed++;
                }

                int state = Result[cur];
                if (state == Empty) continue;
                ulong source = state >= 0 ? 1UL << state : Domain[cur];

                int x = cur % width, y = cur / width;
                for (int d = 0; d < 4; d++)
                {
                    int n = Neighbour(x, y, d);
                    if (n < 0 || Result[n] != Undecided) continue;

                    ulong before = Domain[n];
                    ulong after = before & Union(source, d, preset.TileStart, allow);
                    if (after == before) continue;

                    Domain[n] = after;
                    if (after == 0UL)
                    {
                        MarkEmpty(n, true);
                        continue;
                    }

                    if (queued[n] == 0 && count < StructureTable.MaxCells)
                    {
                        int tail = head + count;
                        if (tail >= StructureTable.MaxCells) tail -= StructureTable.MaxCells;
                        queue[tail] = n;
                        queued[n] = 1;
                        count++;
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ulong Union(ulong source, int direction, int tileStart, in NativeArray<ulong> allow)
        {
            ulong union = 0UL;
            while (source != 0UL)
            {
                int t = math.tzcnt(source);
                union |= allow[(tileStart + t) * 4 + direction];
                source &= source - 1UL;
            }
            return union;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int Neighbour(int x, int y, int direction)
        {
            switch (direction)
            {
                case (int)Direction.Up: return y + 1 < height ? (y + 1) * width + x : -1;
                case (int)Direction.Right: return x + 1 < width ? y * width + x + 1 : -1;
                case (int)Direction.Down: return y > 0 ? (y - 1) * width + x : -1;
                default: return x > 0 ? y * width + x - 1 : -1;
            }
        }

        private static int Pick(ulong domain, int tileStart, in NativeArray<float> weights, ref FastRandom rng)
        {
            if (domain == 0UL) return -1;

            float total = 0f;
            for (ulong m = domain; m != 0UL; m &= m - 1UL)
                total += weights[tileStart + math.tzcnt(m)];

            if (total <= 0f)
            {
                int skip = rng.Next(math.countbits(domain));
                ulong m = domain;
                for (int i = 0; i < skip; i++) m &= m - 1UL;
                return math.tzcnt(m);
            }

            float r = rng.GetFloat() * total;
            int last = -1;
            for (ulong m = domain; m != 0UL; m &= m - 1UL)
            {
                int tile = math.tzcnt(m);
                float weight = weights[tileStart + tile];
                if (weight <= 0f) continue;

                last = tile;
                r -= weight;
                if (r < 0f) return tile;
            }
            return last;
        }

        private int LeastOptions(ref FastRandom rng)
        {
            int best = open[0], bestCount = int.MaxValue, ties = 0;
            for (int i = 0; i < openCount; i++)
            {
                int cell = open[i];
                int options = math.countbits(Domain[cell]);
                if (options < bestCount)
                {
                    best = cell;
                    bestCount = options;
                    ties = 1;
                }
                else if (options == bestCount && rng.Next(++ties) == 0)
                {
                    best = cell;
                }
            }
            return best;
        }

        private void MarkEmpty(int cell, bool contradiction)
        {
            Result[cell] = Empty;
            Domain[cell] = 0UL;
            RemoveOpen(cell);
            if (contradiction) Contradictions++;
        }

        private void RemoveOpen(int cell)
        {
            int slot = openSlot[cell];
            if (slot < 0) return;

            int last = open[--openCount];
            open[slot] = last;
            openSlot[last] = slot;
            openSlot[cell] = -1;
        }
    }
}
