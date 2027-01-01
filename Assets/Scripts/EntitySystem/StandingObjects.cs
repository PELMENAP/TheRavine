using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;

namespace TheRavine.EntityControl
{
    // The nearest standing object of one kind, a flag of ObjectInfo. The ids of the kind are gathered again only when the catalogue changes.
    public sealed class StandingObjects
    {
        private readonly Predicate<ObjectInfo> kind;
        private readonly List<int> ids = new();
        private ObjectInfoRegistry gathered;
        private int revision = -1;

        public StandingObjects(Predicate<ObjectInfo> kind) => this.kind = kind;

        public bool TryFindNearest(MapGenerator map, ObjectInfoRegistry registry, Vector3 from, float radius, out Vector3 position)
        {
            bool found = TryFindNearest(map, registry, from, radius, out _, out ObjectInstInfo nearest);
            position = nearest.Position;
            return found;
        }

        // cell and nearest.BaseLevel name the object to MapGenerator.TryGetObject and to the server.
        public bool TryFindNearest(MapGenerator map, ObjectInfoRegistry registry, Vector3 from, float radius, out long cell, out ObjectInstInfo nearest)
        {
            cell = 0;
            nearest = default;
            if (map == null || registry == null) return false;
            Gather(registry);
            if (ids.Count == 0) return false;

            float best = radius * radius;
            bool found = false;
            Position2Int.Unpack(SoilGrid.ChunkOfWorld(from.x - radius, from.z - radius), out int x0, out int z0);
            Position2Int.Unpack(SoilGrid.ChunkOfWorld(from.x + radius, from.z + radius), out int x1, out int z1);
            for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                long key = Position2Int.Pack(x, z);
                if (!map.TryGetChunk(key, out ChunkData chunk) || chunk == null || !chunk.Objects.IsCreated) continue;
                if (!Nearest(chunk.Objects, ids, from, ref best, ref nearest)) continue;
                cell = MapGenerator.BuildIdxToWorld(key, nearest.PrimaryIdx);
                found = true;
            }
            return found;
        }

        // best is the square of the distance to beat.
        public static bool Nearest(NativeList<ObjectInstInfo> objects, List<int> ids, Vector3 from, ref float best, ref ObjectInstInfo nearest)
        {
            bool found = false;
            for (int i = 0; i < objects.Length; i++)
            {
                ref readonly ObjectInstInfo inst = ref objects.ElementAt(i);
                if (inst.Amount <= 0 || !ids.Contains(inst.PrefabID)) continue;
                float d = (inst.Position - from).sqrMagnitude;
                if (d >= best) continue;
                best = d;
                nearest = inst;
                found = true;
            }
            return found;
        }

        private void Gather(ObjectInfoRegistry registry)
        {
            if (ReferenceEquals(gathered, registry) && revision == registry.Revision) return;
            gathered = registry;
            revision = registry.Revision;
            ids.Clear();
            for (int id = 0; id < registry.IdCapacity; id++)
            {
                ObjectInfo info = registry.Get(id);
                if (info != null && kind(info)) ids.Add(id);
            }
        }
    }
}
