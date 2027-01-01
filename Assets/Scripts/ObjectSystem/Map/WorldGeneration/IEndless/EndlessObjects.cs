using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using TheRavine.Base;

using TheRavine.ObjectControl;

namespace TheRavine.Generator.EndlessGenerators
{
    public sealed partial class EndlessObjects : IEndless, IObjectViewMotionHost, ConstructionCoverage.IWorld
    {
        private const int ViewCapacity = MapGenerator.WindowSide * MapGenerator.WindowSide;
        private const int LevelMask = ObjectInfo.MaxLevels - 1;

        private struct Slot
        {
            public PooledObject Object;
            public int Stamp;
            public MeshRenderer BlockRenderer;
            public MeshFilter BlockFilter;
            public ushort AppearanceId;
            public bool Batchable;
            public ConstructionAppearanceCatalog.Appearance Appearance;
            public ConstructionCoverage.Box Box;
        }

        // The ground has a slot for every cell, a level above it only where something stands.
        private sealed class ChunkView
        {
            public long Key;
            public int Version;
            public readonly NearObjectVisibility Visibility = new();
            public readonly List<int> Pending = new();
            public bool RebuildVisibility = true;
            public bool ConstructionDirty = true;
            public readonly List<int> Blocks = new();
            public Mesh ConstructionMesh;
            public MeshRenderer ConstructionRenderer;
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
        private bool hasCenter;
        private long center;

        public EndlessObjects(MapGenerator generator, ObjectSystem objectSystem, ObjectViewMotionSettings motionSettings = null)
        {
            this.generator = generator;
            registry = objectSystem.infoRegistry;
            motion = new ObjectViewMotion(motionSettings, this);
            generator.ChunkLoaded += OnChunkLoaded;
            generator.ChunkUnloaded += OnChunkUnloaded;

            int count = registry.Count;
            poolByDense = new PoolManager.Pool[count];

            for (int i = 0; i < count; i++)
            {
                ObjectInfo info = registry.GetDense(i);
                if (objectSystem.TryGetPool(info.Id, out poolByDense[i]))
                    poolByDense[i].Released += motion.Cancel;
            }
        }

        public void UpdateChunk(long center)
        {
            this.center = center;
            hasCenter = true;
            int stale = 0;
            foreach (var kv in views)
            {
                if (!MapGenerator.IsInWindow(center, kv.Key, MapGenerator.chunkScale))
                    staleKeys[stale++] = kv.Key;
            }

            for (int i = 0; i < stale; i++)
            {
                RemoveView(staleKeys[i]);
            }

            for (int gz = 0; gz < MapGenerator.WindowSide; gz++)
            for (int gx = 0; gx < MapGenerator.WindowSide; gx++)
            {
                long key = MapGenerator.WindowChunk(center, gx, gz);
                ChunkData cd = generator.GetMapData(key);

                if (views.TryGetValue(key, out ChunkView view))
                {
                    if (view.Version != cd.SceneryVersion) Refresh(view, cd, true);
                    continue;
                }

                AddView(key, cd);
            }
        }

        public void OnChunkDirty(long chunkKey)
        {
            if (!views.TryGetValue(chunkKey, out ChunkView view)) return;
            if (!generator.TryGetChunk(chunkKey, out ChunkData cd)) return;
            if (view.Version != cd.SceneryVersion) Refresh(view, cd, true);
        }

        private void AddView(long key, ChunkData chunk)
        {
            var view = freeViews.Count > 0 ? freeViews.Pop() : new ChunkView();
            view.Key = key;
            views[key] = view;
            Refresh(view, chunk, false);
        }

        private void RemoveView(long key)
        {
            if (!views.TryRemove(key, out ChunkView view)) return;
            ReleaseView(view);
            freeViews.Push(view);
            InvalidateConstructionAround(key);
        }

        private void OnChunkLoaded(long key)
        {
            if (hasCenter && MapGenerator.IsInWindow(center, key, MapGenerator.chunkScale)
                && !views.TryGetValue(key, out _) && generator.TryGetChunk(key, out ChunkData chunk))
                AddView(key, chunk);
        }

        private void OnChunkUnloaded(long key) => RemoveView(key);

        private CameraFrustumState cameraState;
        private int lastConfig = -1;
        private int lastHorizon = -1;
        private readonly List<MeshRenderer> meshes = new(8);

        public void Tick(long deadline)
        {
            UpdateConstruction(deadline);
            using var marker = VisibilityDiagnostics.NearCullMarker.Auto();
            ref readonly var eff = ref VisibilityRuntime.Effective;
            bool enabled = eff.Active && eff.SpatialGrouping &&
                (eff.HierarchicalFrustum || eff.TerrainHorizonOcclusion);
            Camera cam = enabled ? Camera.main : null;
            bool changed = cameraState.Update(cam);
            TerrainHorizonOcclusion horizon = null;
            if (cam != null && eff.TerrainHorizonOcclusion)
                generator.TryGetTerrainHorizon(cam, out horizon);

            int revision = horizon?.Revision ?? -1;
            changed |= lastConfig != VisibilityRuntime.Revision || lastHorizon != revision;
            lastConfig = VisibilityRuntime.Revision;
            lastHorizon = revision;
            ref readonly var cfg = ref VisibilityRuntime.Config;
            bool diag = VisibilityDiagnostics.Enabled;
            if (diag) VisibilityDiagnostics.EnsureFrame(Time.frameCount);
            foreach (var kv in views)
            {
                ChunkView view = kv.Value;
                if (cam == null || !cameraState.Valid)
                {
                    if (!view.RebuildVisibility) InvalidateVisibility(view);
                    continue;
                }

                bool update = changed || view.RebuildVisibility;
                if (view.RebuildVisibility)
                {
                    for (int i = 0; i < view.Cells.Count; i++)
                    {
                        int cell = view.Cells[i];
                        if (!RegisterMeshes(view, cell)) view.Pending.Add(cell);
                    }
                    if (view.ConstructionRenderer != null && view.ConstructionRenderer.enabled)
                        view.Visibility.AddChunkMesh(view.ConstructionRenderer);
                    view.RebuildVisibility = false;
                }
                else
                {
                    // Capture final bounds once pop/growth animations settle.
                    for (int i = view.Pending.Count - 1; i >= 0; i--)
                    {
                        if (!RegisterMeshes(view, view.Pending[i])) continue;
                        update = true;
                        view.Pending[i] = view.Pending[view.Pending.Count - 1];
                        view.Pending.RemoveAt(view.Pending.Count - 1);
                    }
                }

                if (update)
                    view.Visibility.Apply(in cameraState.Frustum, cameraState.Valid && eff.HierarchicalFrustum, horizon,
                        cfg.BoundsMargin + cfg.AnimationMargin, eff.ShadowPassPreserveOffCamera);
                if (diag)
                {
                    VisibilityDiagnostics.Current.NearMeshes += view.Visibility.Count;
                    VisibilityDiagnostics.Current.HiddenNearMeshes += view.Visibility.HiddenCount;
                }
            }
        }

        private bool RegisterMeshes(ChunkView view, int cell)
        {
            PooledObject obj = view[cell].Object;
            if (obj == null || !obj.IsActive) return true;
            if (motion.TryGetSlot(obj, out _)) return false;
            // Moving renderers cannot use cached world bounds.
            if (obj.GameObject.TryGetComponent<Animator>(out _) ||
                obj.GameObject.TryGetComponent<Rigidbody>(out _)) return true;
            obj.GameObject.GetComponentsInChildren(false, meshes);
            int primary = cell >> ObjectInfo.LevelShift;
            for (int i = 0; i < meshes.Count; i++)
                view.Visibility.Add(primary, meshes[i]);
            meshes.Clear();
            return true;
        }

        private static void InvalidateVisibility(ChunkView view)
        {
            if (view.RebuildVisibility) return;
            view.Visibility.Clear();
            view.Pending.Clear();
            view.RebuildVisibility = true;
        }

        public void OnGrowthFinished(long viewKey, int cell, PooledObject grown, PoolManager.Pool next, Vector3 nextPosition)
        {
            if (!views.TryGetValue(viewKey, out ChunkView view)) return;
            Slot slot = view[cell];
            if (slot.Object != grown || !grown.IsActive) return;
            InvalidateVisibility(view);
            InvalidateConstructionAround(viewKey);
            constructionVisuals.Restore(grown);
            grown.Owner.Release(grown);
            slot.Object = next.Get(nextPosition);
            view[cell] = slot;
        }

        private void Refresh(ChunkView view, ChunkData cd, bool animate)
        {
            int s = ++stamp;
            view.Blocks.Clear();

            for (int i = 0; i < cd.Objects.Length; i++)
            {
                ObjectInstInfo info = cd.Objects[i];
                int dense = registry.DenseIndexOf(info.PrefabID);
                if (dense < 0) continue;

                PoolManager.Pool pool = poolByDense[dense];
                if (pool == null || (uint)info.PrimaryIdx >= ChunkData.BuildCells || info.BaseLevel >= ObjectInfo.MaxLevels) continue;

                int cell = (info.PrimaryIdx << ObjectInfo.LevelShift) | info.BaseLevel;
                Vector3 position = info.Position;

                Slot entry = view[cell];
                PooledObject current = entry.Object;
                if (current != null)
                {
                    if (current.Owner == pool)
                    {
                        if (motion.TryGetSlot(current, out ObjectViewMotion.Slot running) && running.Kind == ObjectViewMotion.Kind.Grow)
                            motion.Cancel(current);
                        if (current.Position != position || (entry.BlockRenderer != null && !current.Position.Equals(position)))
                        {
                            InvalidateVisibility(view);
                            if (entry.BlockRenderer != null) InvalidateConstructionAround(view.Key);
                            pool.Move(current, position);
                            if (!motion.TryGetSlot(current, out _)) ReadBlock(view, current, in info, ref entry);
                            if (entry.BlockRenderer != null) InvalidateConstructionAround(view.Key);
                        }
                        else if (entry.BlockRenderer != null && !BlockMatches(view.Key, in info, in entry.Box))
                        {
                            InvalidateConstructionAround(view.Key);
                            constructionVisuals.Restore(current);
                            entry.BlockRenderer = null;
                            entry.BlockFilter = null;
                        }
                        if (entry.BlockRenderer != null && info.AppearanceId != entry.AppearanceId)
                        {
                            InvalidateConstruction(view.Key);
                            ApplyAppearance(in info, ref entry);
                        }
                        entry.Stamp = s;
                        view[cell] = entry;
                        if (entry.BlockRenderer != null) view.Blocks.Add(cell);
                        continue;
                    }

                    if (animate && motion.TryGetSlot(current, out var active) &&
                        active.Kind == ObjectViewMotion.Kind.Grow && active.NextPool == pool)
                    {
                        active.NextPosition = position;
                        entry.Stamp = s;
                        view[cell] = entry;
                        continue;
                    }
                    InvalidateVisibility(view);
                    if (animate && TryGrow(view, cell, current, pool, info.PrefabID, position))
                    {
                        view[cell] = new Slot { Object = current, Stamp = s };
                        continue;
                    }
                    if (entry.BlockRenderer != null) InvalidateConstructionAround(view.Key);
                    Dismiss(view, current, animate);
                }
                else
                {
                    InvalidateVisibility(view);
                    view.Cells.Add(cell);
                }

                PooledObject created = pool.Get(position);
                entry = new Slot { Object = created, Stamp = s };
                ReadBlock(view, created, in info, ref entry);
                view[cell] = entry;
                if (entry.BlockRenderer != null)
                {
                    view.Blocks.Add(cell);
                    InvalidateConstructionAround(view.Key);
                }
                if (animate) motion.PopIn(created, view.Key, cell);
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

                InvalidateVisibility(view);
                if (slot.BlockRenderer != null) InvalidateConstructionAround(view.Key);
                if (slot.Object != null) Dismiss(view, slot.Object, animate);
                view[cell] = default;
            }

            view.Cells.RemoveRange(write, view.Cells.Count - write);
            view.Version = cd.SceneryVersion;
        }

        private void Dismiss(ChunkView view, PooledObject obj, bool animate)
        {
            if (animate && motion.ShrinkOut(obj, view.Key)) return;
            motion.Cancel(obj);
            constructionVisuals.Restore(obj);
            obj.Owner.Release(obj);
        }

        private bool TryGrow(ChunkView view, int cell, PooledObject current, PoolManager.Pool next, int nextId, Vector3 position)
        {
            ObjectInfo from = registry.Get(current.Owner.Id);
            ObjectInfo to = registry.Get(nextId);
            if (from == null || to == null || from.BehaviourType != BehaviourType.GROW || !ReferenceEquals(from.EvolutionStep, to))
                return false;

            return motion.Grow(current, view.Key, cell, next, position, GrowthRatioOf(current, next, from, to, position));
        }

        private Vector3 GrowthRatioOf(PooledObject from, PoolManager.Pool next, ObjectInfo infoFrom, ObjectInfo infoNext, Vector3 position)
        {
            RuntimeTreePlacer nextTree = null;
            if (infoNext.ObjectPrefab != null) infoNext.ObjectPrefab.TryGetComponent(out nextTree);
            if (from.GameObject.TryGetComponent(out RuntimeTreePlacer tree) || nextTree != null)
            {
                Vector3 source = tree != null ? tree.SizeAtBase(from.BaseScale, 0, true) : default;
                Vector3 target = nextTree != null
                    ? nextTree.SizeAtBase(nextTree.transform.localScale, PooledObject.SeedOf(position), false) : default;
                return ObjectGrowthMath.Resolve(source, target, CollisionHeight(infoFrom.Id), CollisionHeight(infoNext.Id));
            }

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
            InvalidateVisibility(view);
            view.Visibility.ClearConstruction();
            if (buildingView == view) buildingView = null;
            if (view.ConstructionRenderer != null) view.ConstructionRenderer.enabled = false;
            if (view.ConstructionMesh != null) view.ConstructionMesh.Clear(false);
            view.ConstructionDirty = true;
            view.Blocks.Clear();
            motion.CancelView(view.Key);
            for (int k = 0; k < view.Cells.Count; k++)
            {
                int cell = view.Cells[k];
                PooledObject obj = view[cell].Object;
                constructionVisuals.Restore(obj);
                obj?.Owner.Release(obj);
                view[cell] = default;
            }

            view.Cells.Clear();
        }

        public void Dispose()
        {
            for (int i = 0; i < poolByDense.Length; i++)
                if (poolByDense[i] != null) poolByDense[i].Released -= motion.Cancel;
            generator.ChunkLoaded -= OnChunkLoaded;
            generator.ChunkUnloaded -= OnChunkUnloaded;
            foreach (var kv in views)
            {
                ReleaseView(kv.Value);
                DestroyConstruction(kv.Value);
            }
            foreach (var free in freeViews) DestroyConstruction(free);
            motion.CancelAll();
            constructionVisuals.Dispose();
            views.Clear();
            freeViews.Clear();
        }
    }

    // One fixed grid per near chunk. Only visibility transitions touch Unity renderers.
    public sealed class NearObjectVisibility
    {
        private const int Across = 8;
        private struct Group
        {
            public Bounds Bounds;
            public int Head;
            public int Count;
            public bool Hidden;
            public bool Preserve;
        }

        private struct Entry
        {
            public MeshRenderer Mesh;
            public ShadowCastingMode Shadows;
            public int Next;
        }

        private readonly Group[] groups = new Group[Across * Across + 1];
        private readonly List<Entry> entries = new(256);
        private readonly List<MeshRenderer> hiddenConstruction = new();

        internal void HideConstruction(MeshRenderer mesh)
        {
            if (mesh == null || mesh.forceRenderingOff) return;
            mesh.forceRenderingOff = true;
            hiddenConstruction.Add(mesh);
        }

        internal void ClearConstruction()
        {
            for (int i = 0; i < hiddenConstruction.Count; i++)
                if (hiddenConstruction[i] != null) hiddenConstruction[i].forceRenderingOff = false;
            hiddenConstruction.Clear();
        }
        public int Count => entries.Count;
        public int HiddenCount { get; private set; }

        public void Add(int primary, MeshRenderer mesh)
        {
            if ((uint)primary >= MapGenerator.BuildCells) return;
            const int side = MapGenerator.BuildSide / Across;
            int x = (primary & MapGenerator.BuildRowMask) / side;
            int z = (primary >> MapGenerator.BuildRowShift) / side;
            AddToGroup(z * Across + x, mesh);
        }

        internal void AddChunkMesh(MeshRenderer mesh) => AddToGroup(Across * Across, mesh);

        private void AddToGroup(int index, MeshRenderer mesh)
        {
            if (mesh == null || !mesh.enabled || mesh.forceRenderingOff || mesh.shadowCastingMode == ShadowCastingMode.ShadowsOnly) return;
            Bounds bounds = mesh.bounds;
            if (!math.all(math.isfinite((float3)bounds.min)) || !math.all(math.isfinite((float3)bounds.max))) return;
            ref Group group = ref groups[index];
            if (group.Hidden)
            {
                HiddenCount -= group.Count;
                SetHidden(ref group, false, false);
            }
            if (group.Count == 0) group.Bounds = bounds;
            else group.Bounds.Encapsulate(bounds);
            entries.Add(new Entry { Mesh = mesh, Shadows = mesh.shadowCastingMode, Next = group.Head });
            group.Head = entries.Count;
            group.Count++;
        }

        public void Apply(in Frustum6 frustum, bool useFrustum, TerrainHorizonOcclusion horizon,
            float margin, bool preserve)
        {
            HiddenCount = 0;
            for (int i = 0; i < groups.Length; i++)
            {
                ref Group group = ref groups[i];
                if (group.Count == 0) continue;
                float3 min = (float3)group.Bounds.min - margin;
                float3 max = (float3)group.Bounds.max + margin;
                bool hidden = (useFrustum && frustum.TestAabb(min, max, 0f) == FrustumTestResult.Outside) ||
                    (horizon != null && horizon.IsOccluded(min, max));
                if (hidden != group.Hidden || (hidden && preserve != group.Preserve))
                    SetHidden(ref group, hidden, preserve);
                if (hidden) HiddenCount += group.Count;
            }
        }

        private void SetHidden(ref Group group, bool hidden, bool preserve)
        {
            for (int i = group.Head; i != 0;)
            {
                Entry entry = entries[i - 1];
                i = entry.Next;
                MeshRenderer mesh = entry.Mesh;
                if (mesh == null) continue;
                if (group.Hidden && group.Preserve && entry.Shadows != ShadowCastingMode.Off)
                    mesh.shadowCastingMode = entry.Shadows;
                else if (group.Hidden)
                    mesh.forceRenderingOff = false;

                if (!hidden) continue;
                if (preserve && entry.Shadows != ShadowCastingMode.Off)
                    mesh.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                else
                    mesh.forceRenderingOff = true;
            }
            group.Hidden = hidden;
            group.Preserve = preserve;
        }

        public void Clear()
        {
            for (int i = 0; i < groups.Length; i++)
            {
                if (groups[i].Hidden) SetHidden(ref groups[i], false, false);
                groups[i] = default;
            }
            entries.Clear();
            HiddenCount = 0;
        }
    }
}
