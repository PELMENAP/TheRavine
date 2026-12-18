using System;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.Extensions;
using TheRavine.Generator;

namespace TheRavine.EntitySystem.Biosphere
{
    public sealed class CellInstances
    {
        private const float ChunkWorld = CellTickJob.ChunkSide * MapGenerator.TerrainScale;

        public Matrix4x4[][] Matrices = new Matrix4x4[0][];
        public int[] Counts = new int[0];
        public int Total { get; private set; }
        // False until the first Rebuild: the arrays are empty and nothing may be drawn.
        public bool Built { get; private set; }

        public int CountOf(int group) => (uint)group < (uint)Counts.Length ? Counts[group] : 0;

        private int[] _fill = new int[0];

        public void Rebuild(ChunkBiosphere[] chunks, int chunkCount, float cx, float cz, CellLook look)
        {
            int groups = look.Groups;
            if (Counts.Length != groups)
            {
                Array.Resize(ref Counts, groups);
                Array.Resize(ref _fill, groups);
                Array.Resize(ref Matrices, groups);
                for (int g = 0; g < groups; g++) Matrices[g] ??= new Matrix4x4[0];
            }

            Array.Clear(Counts, 0, groups);
            Visit(chunks, chunkCount, cx, cz, look, false);

            for (int g = 0; g < groups; g++)
                if (Matrices[g].Length < Counts[g]) Matrices[g] = new Matrix4x4[math.ceilpow2(Counts[g])];

            Array.Clear(_fill, 0, groups);
            Total = Visit(chunks, chunkCount, cx, cz, look, true);
            Built = true;
        }

        private int Visit(ChunkBiosphere[] chunks, int chunkCount, float cx, float cz, CellLook look, bool write)
        {
            float radius = look.Radius;
            float reach = radius + ChunkWorld * 0.75f;
            float r2 = radius * radius;
            int typeCount = look.TypeCount;
            int total = 0;

            for (int c = 0; c < chunkCount; c++)
            {
                ChunkBiosphere chunk = chunks[c];
                float bx = Position2Int.GetX(chunk.Key) * ChunkWorld;
                float bz = Position2Int.GetY(chunk.Key) * ChunkWorld;
                float mx = bx + ChunkWorld * 0.5f - cx;
                float mz = bz + ChunkWorld * 0.5f - cz;
                if (mx * mx + mz * mz > reach * reach) continue;

                int count = chunk.CellCount;
                var pos = chunk.Pos;
                var energy = chunk.Energy;
                var species = chunk.Species;
                var type = chunk.Type;
                var height = chunk.Height;

                for (int i = 0; i < count && total < look.MaxInstances; i++)
                {
                    int p = pos[i];
                    float x = bx + ((p & (CellTickJob.ChunkSide - 1)) + 0.5f) * MapGenerator.TerrainScale;
                    float z = bz + ((p >> CellTickJob.ChunkShift) + 0.5f) * MapGenerator.TerrainScale;
                    float dx = x - cx, dz = z - cz;
                    if (dx * dx + dz * dz > r2) continue;

                    int s = math.min(species[i], look.SpeciesCount - 1);
                    int t = math.min(type[i], typeCount - 1);
                    int g = s * typeCount + t;
                    total++;

                    if (!write)
                    {
                        Counts[g]++;
                        continue;
                    }

                    float size = look.CellSize * look.TypeScale[t] * math.lerp(look.EnergyScaleMin, 1f, math.saturate(energy[i] / look.EnergyMax));
                    Matrices[g][_fill[g]++] = Matrix4x4.TRS(new Vector3(x, height[p] + size * 0.5f, z), Quaternion.identity, new Vector3(size, size, size));
                }
            }
            return total;
        }
    }
}
