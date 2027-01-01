using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Biosphere
{
    // Bodies of one chunk for the log: x bodies of two or more bonded cells, y the cells in them, z the largest.
    [BurstCompile]
    public unsafe struct CellBodyJob : IJobParallelFor
    {
        [NativeDisableUnsafePtrRestriction] public ChunkSlot* Slots;
        [WriteOnly] public NativeArray<int3> Bodies;

        public void Execute(int index)
        {
            ref readonly ChunkSlot slot = ref Slots[index];
            Bodies[index] = Measure(slot.Pos, slot.Bond, slot.Occupancy, slot.Counters[CellTally.Count]);
        }

        public static int3 Measure(int* pos, int* bond, short* occupancy, int count)
        {
            const int side = CellTickJob.ChunkSide;
            int3 bodies = int3.zero;
            if (count < 2) return bodies;

            var seen = new NativeArray<byte>(count, Allocator.Temp);
            var stack = new NativeArray<int>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            for (int i = 0; i < count; i++)
            {
                if (seen[i] != 0 || bond[i] == 0) continue;
                seen[i] = 1;
                stack[0] = i;
                int open = 1, size = 0;
                while (open > 0)
                {
                    int c = stack[--open];
                    size++;
                    int x = pos[c] & (side - 1), z = pos[c] >> CellTickJob.ChunkShift;
                    for (int oz = math.max(z - 1, 0); oz <= math.min(z + 1, side - 1); oz++)
                        for (int ox = math.max(x - 1, 0); ox <= math.min(x + 1, side - 1); ox++)
                        {
                            int n = occupancy[oz * side + ox] - 1;
                            if (n < 0 || seen[n] != 0 || CellBond.Between(bond[c], bond[n]) <= 0f) continue;
                            seen[n] = 1;
                            stack[open++] = n;
                        }
                }
                if (size < 2) continue;
                bodies.x++;
                bodies.y += size;
                bodies.z = math.max(bodies.z, size);
            }
            seen.Dispose();
            stack.Dispose();
            return bodies;
        }
    }
}
