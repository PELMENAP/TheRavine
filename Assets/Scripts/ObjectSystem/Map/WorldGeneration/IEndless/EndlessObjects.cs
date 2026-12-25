using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.ObjectControl;

namespace TheRavine.Generator.EndlessGenerators
{
    public sealed class EndlessObjects : IEndless, IObjectViewMotionHost
    {
        private const int ViewCapacity = MapGenerator.WindowSide * MapGenerator.WindowSide;
        private const int LevelMask = ObjectInfo.MaxLevels - 1;

        private struct Slot
        {
            public PooledObject Object;
            public int Stamp;
        }

        // The ground has a slot for every cell, a level above it only where something stands.
        private sealed class ChunkView
        {
            public long Key;
            public int Version;
            public readonly List<int> Cells = new(256);
            private readonly Slot[] ground = new Slot[ChunkData.BuildCells];
            private readonly Dictionary<int, Slot> upper = new();

            public Slot this[int cell]
            {
                get
                {
                    if ((cell & LevelMask) == 0) return ground[cell >> ObjectInfo.LevelShift];
                    return upper.TryGetValue(cell, out Slot slot) ? slot : default;
                }
                set
                {
                    if ((cell & LevelMask) == 0) ground[cell >> ObjectInfo.LevelShift] = value;
                    else if (value.Object == null) upper.Remove(cell);
                    else upper[cell] = value;
                }
            }
        }

        private readonly MapGenerator generator;
        private readonly ObjectInfoRegistry registry;
        private readonly PoolManager.Pool[] poolByDense;
        private readonly LongDictionary<ChunkView> views = new(ViewCapacity * 2);
        private readonly Stack<ChunkView> freeViews = new(ViewCapacity);
        private readonly long[] staleKeys = new long[ViewCapacity * 2];
        private readonly ObjectViewMotion motion;
        private readonly Dictionary<long, Vector3> growthRatios = new(16);
        private readonly List<Renderer> measured = new(8);
        private int stamp;

        public EndlessObjects(MapGenerator generator, ObjectSystem objectSystem, ObjectViewMotionSettings motionSettings = null)
        {
            this.generator = generator;
            registry = objectSystem.infoRegistry;
            motion = new ObjectViewMotion(motionSettings, this);

            int count = registry.Count;
            poolByDense = new PoolManager.Pool[count];

            for (int i = 0; i < count; i++)
            {
                ObjectInfo info = registry.GetDense(i);
                objectSystem.TryGetPool(info.Id, out poolByDense[i]);
            }
        }

        public void UpdateChunk(long center)
        {
            int stale = 0;
            foreach (var kv in views)
            {
                if (!MapGenerator.IsInWindow(center, kv.Key, MapGenerator.chunkScale))
                    staleKeys[stale++] = kv.Key;
            }

            for (int i = 0; i < stale; i++)
            {
                if (!views.TryRemove(staleKeys[i], out ChunkView view)) continue;
                ReleaseView(view);
                freeViews.Push(view);
            }

            for (int gz = 0; gz < MapGenerator.WindowSide; gz++)
            for (int gx = 0; gx < MapGenerator.WindowSide; gx++)
            {
                long key = MapGenerator.WindowChunk(center, gx, gz);
                ChunkData cd = generator.GetMapData(key);

                if (views.TryGetValue(key, out ChunkView view))
                {
                    if (view.Version != cd.Version) Refresh(view, cd, true);
                    continue;
                }

                view = freeViews.Count > 0 ? freeViews.Pop() : new ChunkView();
                view.Key = key;
                views[key] = view;

                Refresh(view, cd, false);
            }
        }

        public void OnChunkDirty(long chunkKey)
        {
            if (!views.TryGetValue(chunkKey, out ChunkView view)) return;
            if (!generator.TryGetChunk(chunkKey, out ChunkData cd)) return;
            if (view.Version != cd.Version) Refresh(view, cd, true);
        }

        public void Tick(long deadline) { }

        public void OnGrowthFinished(long viewKey, int cell, PooledObject grown, PoolManager.Pool next, Vector3 nextPosition)
        {
            grown.Owner.Release(grown);
            if (!views.TryGetValue(viewKey, out ChunkView view)) return;
            Slot slot = view[cell];
            if (slot.Object != grown) return;
            slot.Object = next.Get(nextPosition);
            view[cell] = slot;
        }

        private void Refresh(ChunkView view, ChunkData cd, bool animate)
        {
            int s = ++stamp;

            for (int i = 0; i < cd.Objects.Length; i++)
            {
                ObjectInstInfo info = cd.Objects[i];
                int dense = registry.DenseIndexOf(info.PrefabID);
                if (dense < 0) continue;

                PoolManager.Pool pool = poolByDense[dense];
                if (pool == null || (uint)info.PrimaryIdx >= ChunkData.BuildCells || info.BaseLevel >= ObjectInfo.MaxLevels) continue;

                int cell = (info.PrimaryIdx << ObjectInfo.LevelShift) | info.BaseLevel;
                Vector3 position = info.Position;

                PooledObject current = view[cell].Object;
                if (current != null)
                {
                    if (current.Owner == pool)
                    {
                        if (motion.TryGetSlot(current, out ObjectViewMotion.Slot running) && running.Kind == ObjectViewMotion.Kind.Grow)
                            motion.Cancel(current);
                        if (current.Position != position) pool.Move(current, position);
                        view[cell] = new Slot { Object = current, Stamp = s };
                        continue;
                    }

                    if (animate && TryGrow(view, cell, current, pool, info.PrefabID, position))
                    {
                        view[cell] = new Slot { Object = current, Stamp = s };
                        continue;
                    }
                    Dismiss(view, current, animate);
                }
                else
                {
                    view.Cells.Add(cell);
                }

                PooledObject created = pool.Get(position);
                view[cell] = new Slot { Object = created, Stamp = s };
                if (animate) motion.PopIn(created, view.Key);
            }

            int write = 0;
            for (int k = 0; k < view.Cells.Count; k++)
            {
                int cell = view.Cells[k];
                Slot slot = view[cell];
                if (slot.Stamp == s)
                {
                    view.Cells[write++] = cell;
                    continue;
                }

                if (slot.Object != null) Dismiss(view, slot.Object, animate);
                view[cell] = default;
            }

            view.Cells.RemoveRange(write, view.Cells.Count - write);
            view.Version = cd.Version;
        }

        private void Dismiss(ChunkView view, PooledObject obj, bool animate)
        {
            if (animate && motion.ShrinkOut(obj, view.Key)) return;
            motion.Cancel(obj);
            obj.Owner.Release(obj);
        }

        private bool TryGrow(ChunkView view, int cell, PooledObject current, PoolManager.Pool next, int nextId, Vector3 position)
        {
            if (motion.TryGetSlot(current, out ObjectViewMotion.Slot running)
                && running.Kind == ObjectViewMotion.Kind.Grow
                && running.NextPool == next)
            {
                running.NextPosition = position;
                return true;
            }

            ObjectInfo from = registry.Get(current.Owner.Id);
            ObjectInfo to = registry.Get(nextId);
            if (from == null || to == null || from.BehaviourType != BehaviourType.GROW || !ReferenceEquals(from.EvolutionStep, to))
                return false;

            return motion.Grow(current, view.Key, cell, next, position, GrowthRatioOf(current, next, from, to));
        }

        private Vector3 GrowthRatioOf(PooledObject from, PoolManager.Pool next, ObjectInfo infoFrom, ObjectInfo infoNext)
        {
            long key = ((long)from.Owner.Id << 32) | (uint)next.Id;
            if (growthRatios.TryGetValue(key, out Vector3 cached)) return cached;

            Vector3 fromSize = default, toSize = default;
            bool known = TryMeasure(from, out fromSize)
                && next.TryGetFirstActive(out PooledObject sample)
                && TryMeasure(sample, out toSize);

            Vector3 ratio = ObjectGrowthMath.Resolve(fromSize, toSize, CollisionHeight(infoFrom.Id), CollisionHeight(infoNext.Id));
            if (known) growthRatios[key] = ratio;
            return ratio;
        }

        private float CollisionHeight(int id)
        {
            CollisionTable table = generator.Collision;
            if (table == null) return 0f;

            NativeArray<CollisionShape> shapes = table.Set.Shapes;
            return shapes.IsCreated && (uint)id < (uint)shapes.Length ? shapes[id].Height : 0f;
        }

        private bool TryMeasure(PooledObject obj, out Vector3 size)
        {
            size = default;
            measured.Clear();
            obj.GameObject.GetComponentsInChildren(false, measured);

            bool any = false;
            Bounds total = default;
            for (int i = 0; i < measured.Count; i++)
            {
                Renderer renderer = measured[i];
                if (!renderer.enabled || !(renderer is MeshRenderer || renderer is SpriteRenderer || renderer is SkinnedMeshRenderer)) continue;
                if (any) total.Encapsulate(renderer.bounds);
                else total = renderer.bounds;
                any = true;
            }
            measured.Clear();

            if (!any) return false;
            size = ObjectGrowthMath.SizeAtBase(total.size, obj.Transform.localScale, obj.BaseScale);
            return true;
        }

        private void ReleaseView(ChunkView view)
        {
            motion.CancelView(view.Key);
            for (int k = 0; k < view.Cells.Count; k++)
            {
                int cell = view.Cells[k];
                PooledObject obj = view[cell].Object;
                obj?.Owner.Release(obj);
                view[cell] = default;
            }

            view.Cells.Clear();
        }

        public void Dispose()
        {
            motion.CancelAll();
            views.Clear();
            freeViews.Clear();
        }
    }
}
