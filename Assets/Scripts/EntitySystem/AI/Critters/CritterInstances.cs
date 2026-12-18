using System;
using Unity.Mathematics;
using UnityEngine;

namespace TheRavine.EntitySystem.Critters
{
    public sealed class CritterInstances
    {
        public Matrix4x4[][] Matrices = new Matrix4x4[0][];
        public int[] Counts = new int[0];
        public int Total { get; private set; }
        // False until the first Rebuild: the arrays are empty and nothing may be drawn.
        public bool Built { get; private set; }

        public int CountOf(int group) => (uint)group < (uint)Counts.Length ? Counts[group] : 0;

        private int[] _fill = new int[0];

        // Share of the way from the previous cell to the current one: 0 at the tick, 1 one tick interval later.
        public static float Factor(float now, float lastTick, float interval)
        {
            if (float.IsNaN(lastTick) || !(interval > 0f)) return 1f;
            return math.saturate((now - lastTick) / interval);
        }

        public static float2 Drawn(int2 prev, int2 cell, float f)
            => math.lerp(CritterStore.CenterOf(prev), CritterStore.CenterOf(cell), f);

        public void Rebuild(CritterSystem system, float cx, float cz, CritterLook look, float f = 1f)
        {
            int groups = look.SpeciesCount;
            if (Counts.Length != groups)
            {
                Array.Resize(ref Counts, groups);
                Array.Resize(ref _fill, groups);
                Array.Resize(ref Matrices, groups);
                for (int g = 0; g < groups; g++) Matrices[g] ??= new Matrix4x4[0];
            }

            Array.Clear(Counts, 0, groups);
            Visit(system, cx, cz, look, false, f);

            for (int g = 0; g < groups; g++)
                if (Matrices[g].Length < Counts[g]) Matrices[g] = new Matrix4x4[math.ceilpow2(Counts[g])];

            Array.Clear(_fill, 0, groups);
            Total = Visit(system, cx, cz, look, true, f);
            Built = true;
        }

        private int Visit(CritterSystem system, float cx, float cz, CritterLook look, bool write, float f)
        {
            var store = system.Store;
            var world = system.World;
            float r2 = look.Radius * look.Radius;
            int total = 0;
            int n = store.Count;

            for (int i = 0; i < n && total < look.MaxInstances; i++)
            {
                float2 p = Drawn(store.Prev[i], store.Cell[i], f);
                float dx = p.x - cx, dz = p.y - cz;
                if (dx * dx + dz * dz > r2) continue;

                int g = math.min(store.Species[i], look.SpeciesCount - 1);
                total++;
                if (!write)
                {
                    Counts[g]++;
                    continue;
                }

                float body = store.Genome[CritterStore.GenomeOffset(i) + CritterGenome.IdxSize];
                float size = look.BaseSize * look.SpeciesScale[g] * math.sqrt(math.max(body, 0.05f));
                float y = world.HeightAt(p) + size * 0.5f;
                float heading = store.Heading[i] * CritterHeading.Angle;
                Matrices[g][_fill[g]++] = Matrix4x4.TRS(new Vector3(p.x, y, p.y),
                    Quaternion.Euler(0f, -heading * Mathf.Rad2Deg, 0f), new Vector3(size, size, size * 1.5f));
            }
            return total;
        }
    }
}
