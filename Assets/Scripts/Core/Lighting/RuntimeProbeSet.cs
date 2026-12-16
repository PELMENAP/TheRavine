using System;
using System.Collections.Generic;

namespace TheRavine.Base
{
    // Which chunks own runtime light probes. Pure bookkeeping: events may repeat or arrive out of order.
    // A chunk is added inside Radius and dropped only outside Radius + Hysteresis, so a camera standing
    // on a chunk boundary does not churn the probe topology.
    public sealed class RuntimeProbeSet
    {
        public const int MaxRadius = 4;

        private readonly HashSet<long> loaded = new();
        private readonly HashSet<long> owned = new();
        private readonly HashSet<long> invalidated = new();
        private readonly HashSet<long> rejected = new();
        private readonly List<long> scratch = new(32);
        private readonly int radius;
        private readonly int hysteresis;
        private int focusX, focusZ;
        private bool hasFocus, dirty;

        public RuntimeProbeSet(int radius, int hysteresis = 1)
        {
            this.radius = Math.Clamp(radius, 0, MaxRadius);
            this.hysteresis = Math.Max(0, hysteresis);
        }

        public int OwnedCount => owned.Count;
        public int LoadedCount => loaded.Count;
        // Hard bound on OwnedCount for a given radius, independent of how many chunks are loaded.
        public int MaxOwned => (2 * (radius + hysteresis) + 1) * (2 * (radius + hysteresis) + 1);
        public bool Owns(long chunk) => owned.Contains(chunk);

        public void ChunkLoaded(long chunk) => dirty |= loaded.Add(chunk);
        public void ChunkUnloaded(long chunk)
        {
            if (!loaded.Remove(chunk)) return;
            dirty = true;
            rejected.Remove(chunk);
            if (owned.Contains(chunk)) invalidated.Add(chunk);
        }

        public void Reject(long chunk)
        {
            if (owned.Remove(chunk)) rejected.Add(chunk);
        }

        public void Retry()
        {
            rejected.Clear();
            dirty = true;
        }

        public void SetFocus(int chunkX, int chunkZ)
        {
            if (hasFocus && focusX == chunkX && focusZ == chunkZ) return;
            dirty = true;
            focusX = chunkX;
            focusZ = chunkZ;
            hasFocus = true;
        }

        public void ClearFocus()
        {
            if (!hasFocus) return;
            hasFocus = false;
            dirty = true;
        }

        // Fills the chunks to register and to remove since the previous call. Returns true when either is non-empty.
        public bool Plan(List<long> add, List<long> remove)
        {
            add.Clear();
            remove.Clear();
            if (!dirty) return false;
            dirty = false;
            scratch.Clear();
            foreach (long chunk in owned)
                if (!hasFocus || invalidated.Contains(chunk) || !loaded.Contains(chunk) || Distance(chunk) > radius + hysteresis) scratch.Add(chunk);
            invalidated.Clear();
            for (int i = 0; i < scratch.Count; i++)
            {
                owned.Remove(scratch[i]);
                remove.Add(scratch[i]);
            }
            if (hasFocus)
                for (int x = -radius; x <= radius; x++)
                    for (int z = -radius; z <= radius; z++)
                    {
                        long chunk = ((long)(focusX + x) << 32) | (uint)(focusZ + z);
                        if (loaded.Contains(chunk) && !rejected.Contains(chunk) && owned.Add(chunk)) add.Add(chunk);
                    }
            return add.Count > 0 || remove.Count > 0;
        }

        // Teardown: every owned chunk is returned for removal and the set forgets all chunks.
        public void Release(List<long> remove)
        {
            remove.Clear();
            foreach (long chunk in owned) remove.Add(chunk);
            owned.Clear();
            loaded.Clear();
            invalidated.Clear();
            rejected.Clear();
            hasFocus = false;
        }

        private int Distance(long chunk) =>
            Math.Max(Math.Abs((int)(chunk >> 32) - focusX), Math.Abs((int)chunk - focusZ));
    }
}
