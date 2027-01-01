using System.Collections.Generic;
using TheRavine.Extensions;
using TheRavine.ObjectControl;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheRavine.Generator.EndlessGenerators
{
    public sealed partial class EndlessObjects
    {
        private const int UnbakedLightmapIndex = 0xfffe;
        private static readonly ProfilerMarker ConstructionMarker = new("Construction.BuildChunk");
        private readonly ConstructionAppearanceRenderer constructionVisuals = new();
        private readonly ConstructionMeshBuilder constructionMesh = new();
        private readonly List<ConstructionCoverage.Surface> surfaces = new(32);
        private readonly List<Material> blockMaterials = new(1);
        private readonly List<MeshRenderer> batchedBlocks = new(256);
        private readonly List<ConstructionFaceMerger.Face> mergeFaces = new();
        private readonly Dictionary<Mesh, bool> boxGeometry = new();
        private readonly List<Vector3> boxVertices = new(24);
        private readonly List<int> boxTriangles = new(36);
        private ChunkView buildingView;
        private int buildingCell;
        private ConstructionRenderMode constructionMode;

        private void InvalidateConstructionAround(long key)
        {
            InvalidateConstruction(key);
            InvalidateConstruction(Position2Int.Offset(key, -1, 0));
            InvalidateConstruction(Position2Int.Offset(key, 1, 0));
            InvalidateConstruction(Position2Int.Offset(key, 0, -1));
            InvalidateConstruction(Position2Int.Offset(key, 0, 1));
        }

        private void InvalidateConstruction(long key)
        {
            if (!views.TryGetValue(key, out ChunkView view)) return;
            if (buildingView == view) buildingView = null;
            if (view.ConstructionDirty) return;
            InvalidateVisibility(view);
            view.Visibility.ClearConstruction();
            if (view.ConstructionRenderer != null) view.ConstructionRenderer.enabled = false;
            view.ConstructionDirty = true;
        }

        private void UpdateConstruction(long deadline)
        {
            var mode = generator.Settings.constructionRendering;
            if (constructionMode != mode)
            {
                constructionMode = mode;
                foreach (var kv in views) InvalidateConstruction(kv.Key);
            }
            if (mode == ConstructionRenderMode.Individual) return;

            while (!FrameBudget.Expired(deadline))
            {
                if (buildingView == null)
                {
                    foreach (var kv in views)
                    {
                        if (!kv.Value.ConstructionDirty) continue;
                        if (kv.Value.Blocks.Count == 0)
                        {
                            kv.Value.ConstructionDirty = false;
                            continue;
                        }
                        buildingView = kv.Value;
                        break;
                    }
                    if (buildingView == null) return;
                    buildingCell = 0;
                    batchedBlocks.Clear();
                    constructionMesh.Clear();
                    mergeFaces.Clear();
                }

                using var scope = ConstructionMarker.Auto();
                if (!BuildConstruction(deadline)) return;
                FinishConstruction();
            }
        }

        private bool BuildConstruction(long deadline)
        {
            var view = buildingView;
            Vector3 origin = ChunkOrigin(view.Key);
            bool mesh = constructionMode != ConstructionRenderMode.Enclosed && constructionVisuals.Material != null;
            bool merge = constructionMode == ConstructionRenderMode.MergedFaces;
            while (buildingCell < view.Blocks.Count)
            {
                if (FrameBudget.Expired(deadline)) return false;
                Slot slot = view[view.Blocks[buildingCell++]];
                if (slot.BlockRenderer == null || motion.TryGetSlot(slot.Object, out _)) continue;
                if (mesh && slot.Batchable && slot.Appearance.id != 0)
                {
                    surfaces.Clear();
                    ConstructionCoverage.CollectFaces(this, in slot.Box, surfaces);
                    for (int i = 0; i < surfaces.Count; i++)
                    {
                        var face = surfaces[i];
                        if (merge) mergeFaces.Add(new ConstructionFaceMerger.Face(in face, slot.Box.Bounds, in slot.Appearance));
                        else constructionMesh.Add(in face, slot.Box.Bounds, in slot.Appearance, origin);
                    }
                    batchedBlocks.Add(slot.BlockRenderer);
                }
                else if (slot.Box.Width == 1 && slot.Box.Depth == 1 && slot.Box.Bounds.size.y == generator.Settings.levelHeight
                    && ConstructionCoverage.IsEnclosed(this, in slot.Box))
                    batchedBlocks.Add(slot.BlockRenderer);
            }
            return true;
        }

        private static bool CanBatch(MeshRenderer renderer)
        {
            // Lightmapped surfaces and nonstandard shadow or layer settings keep the individual path.
            if (!renderer.receiveShadows || renderer.shadowCastingMode != ShadowCastingMode.On
                || renderer.gameObject.layer != 0 || renderer.renderingLayerMask != 1u) return false;

            int baked = renderer.lightmapIndex;
            if (baked >= 0 && baked < UnbakedLightmapIndex) return false;

            // Unity 6.7 still exposes Enlighten bindings. Merging would discard their per-renderer UVs.
#pragma warning disable CS0618
            int realtime = renderer.realtimeLightmapIndex;
#pragma warning restore CS0618
            return realtime < 0 || realtime >= UnbakedLightmapIndex;
        }

        private void FinishConstruction()
        {
            ChunkView view = buildingView;
            if (mergeFaces.Count != 0)
            {
                ConstructionFaceMerger.Merge(mergeFaces, constructionVisuals.RepeatingTextures);
                Vector3 origin = ChunkOrigin(view.Key);
                for (int i = 0; i < mergeFaces.Count; i++)
                {
                    var face = mergeFaces[i];
                    constructionMesh.Add(in face.Surface, face.Original, in face.Appearance, origin);
                }
            }
            if (constructionMesh.FaceCount > 0)
            {
                EnsureConstruction(view);
                view.ConstructionRenderer.transform.position = ChunkOrigin(view.Key);
                constructionMesh.Publish(view.ConstructionMesh);
            }

            InvalidateVisibility(view);
            for (int i = 0; i < batchedBlocks.Count; i++) view.Visibility.HideConstruction(batchedBlocks[i]);
            if (view.ConstructionRenderer != null)
            {
                view.ConstructionRenderer.enabled = constructionMesh.FaceCount > 0;
                if (!view.ConstructionRenderer.enabled) view.ConstructionMesh.Clear(false);
            }
            view.ConstructionDirty = false;
            buildingView = null;
        }

        private void EnsureConstruction(ChunkView view)
        {
            if (view.ConstructionRenderer != null) return;
            var go = new GameObject("Near construction");
            go.transform.SetParent(generator.transform, true);
            var filter = go.AddComponent<MeshFilter>();
            view.ConstructionMesh = new Mesh { name = "Chunk construction" };
            view.ConstructionMesh.MarkDynamic();
            filter.sharedMesh = view.ConstructionMesh;
            view.ConstructionRenderer = go.AddComponent<MeshRenderer>();
            view.ConstructionRenderer.enabled = false;
            view.ConstructionRenderer.sharedMaterial = constructionVisuals.Material;
            view.ConstructionRenderer.shadowCastingMode = ShadowCastingMode.On;
            view.ConstructionRenderer.receiveShadows = true;
        }

        private static void DestroyConstruction(ChunkView view)
        {
            if (view.ConstructionRenderer != null) Object.Destroy(view.ConstructionRenderer.gameObject);
            if (view.ConstructionMesh != null) Object.Destroy(view.ConstructionMesh);
        }

        private static Vector3 ChunkOrigin(long key)
            => new(Position2Int.GetX(key) * (float)MapGenerator.chunkSize, 0f, Position2Int.GetY(key) * (float)MapGenerator.chunkSize);

        bool ConstructionCoverage.IWorld.TryGetChunk(long key, out ChunkData chunk)
        {
            chunk = null;
            return views.TryGetValue(key, out _) && generator.TryGetChunk(key, out chunk);
        }

        bool ConstructionCoverage.IWorld.TryGetBox(long key, in ObjectInstInfo info, out ConstructionCoverage.Box box)
        {
            box = default;
            if (!views.TryGetValue(key, out ChunkView view)) return false;
            Slot slot = view[(info.PrimaryIdx << ObjectInfo.LevelShift) | info.BaseLevel];
            if (slot.BlockRenderer == null || !slot.Object.IsActive || slot.Object.Owner.Id != info.PrefabID
                || !slot.Object.Position.Equals(info.Position) || motion.TryGetSlot(slot.Object, out _)) return false;
            box = slot.Box;
            return true;
        }

        private void ReadBlock(ChunkView view, PooledObject obj, in ObjectInstInfo info, ref Slot slot)
        {
            ObjectInfo type = registry.Get(info.PrefabID);
            slot.BlockRenderer = null;
            slot.BlockFilter = null;
            slot.AppearanceId = info.AppearanceId;
            slot.Appearance = default;
            var form = type.ConstructionForm;
            if (form == ConstructionAppearanceCatalog.Forms.None) return;
            int width = form == ConstructionAppearanceCatalog.Forms.Unit ? 1 : 2;
            int depth = form == ConstructionAppearanceCatalog.Forms.Large ? 2 : 1;
            float height = type.Levels * generator.Settings.levelHeight;
            long at = MapGenerator.BuildIdxToWorld(view.Key, info.PrimaryIdx);
            int x = Position2Int.GetX(at) >> MapGenerator.BuildShift;
            int z = Position2Int.GetY(at) >> MapGenerator.BuildShift;
            var size = new Vector3(width * MapGenerator.BuildScale, height, depth * MapGenerator.BuildScale);
            var offset = new Vector3(0.5f * (width - 1) * MapGenerator.BuildScale, height * 0.5f, 0.5f * (depth - 1) * MapGenerator.BuildScale);
            var box = new ConstructionCoverage.Box(x, z, width, depth, new Bounds(info.Position + offset, size));
            if (!BlockMatches(view.Key, in info, in box)) return;

            obj.GameObject.GetComponentsInChildren(false, meshes);
            MeshRenderer renderer = meshes.Count == 1 ? meshes[0] : null;
            meshes.Clear();
            if (renderer == null || !renderer.enabled || renderer.transform.rotation != Quaternion.identity
                || obj.GameObject.TryGetComponent<Animator>(out _) || obj.GameObject.TryGetComponent<Rigidbody>(out _)
                || !renderer.TryGetComponent(out MeshFilter filter) || !IsBoxMesh(filter.sharedMesh)) return;
            renderer.GetSharedMaterials(blockMaterials);
            Material material = blockMaterials.Count == 1 ? blockMaterials[0] : null;
            blockMaterials.Clear();
            if (material == null || material.renderQueue > (int)RenderQueue.GeometryLast || material.GetTag("RenderType", true) != "Opaque"
                || material.IsKeywordEnabled("_ALPHATEST_ON") || !renderer.bounds.center.Equals(box.Bounds.center)
                || !renderer.bounds.size.Equals(box.Bounds.size)) return;

            slot.BlockRenderer = renderer;
            slot.BlockFilter = filter;
            slot.Batchable = CanBatch(renderer);
            slot.Box = box;
            ApplyAppearance(in info, ref slot);
        }

        private unsafe bool BlockMatches(long key, in ObjectInstInfo info, in ConstructionCoverage.Box box)
        {
            if (info.Levels != registry.Get(info.PrefabID).Levels || info.SecondaryCount != box.Width * box.Depth - 1
                || info.Position.x != box.X * MapGenerator.BuildScale || info.Position.z != box.Z * MapGenerator.BuildScale) return false;

            int seen = 1;
            ObjectInstInfo local = info;
            for (int i = 0; i < info.SecondaryCount; i++)
            {
                int cell = local.SecondaryIdxs[i];
                long world = MapGenerator.BuildIdxToWorld(key, cell);
                int dx = (Position2Int.GetX(world) >> MapGenerator.BuildShift) - box.X;
                int dz = (Position2Int.GetY(world) >> MapGenerator.BuildShift) - box.Z;
                if ((uint)dx >= (uint)box.Width || (uint)dz >= (uint)box.Depth) return false;
                int bit = 1 << (dz * box.Width + dx);
                if ((seen & bit) != 0) return false;
                seen |= bit;
            }
            return true;
        }

        private bool IsBoxMesh(Mesh mesh)
        {
            if (mesh == null) return false;
            if (boxGeometry.TryGetValue(mesh, out bool cached)) return cached;
            bool valid = CheckBoxMesh(mesh);
            boxGeometry.Add(mesh, valid);
            return valid;
        }

        private bool CheckBoxMesh(Mesh mesh)
        {
            if (mesh.subMeshCount != 1 || mesh.GetTopology(0) != MeshTopology.Triangles || mesh.GetIndexCount(0) != 36u) return false;
            if (!mesh.isReadable) return false;
            if (mesh.bounds.center != Vector3.zero || mesh.bounds.size != Vector3.one) return false;
            mesh.GetVertices(boxVertices);
            mesh.GetTriangles(boxTriangles, 0);
            System.Span<int> firstCorners = stackalloc int[6];
            firstCorners.Clear();
            int seen = 0;
            for (int i = 0; i < boxTriangles.Count; i += 3)
            {
                Vector3 a = boxVertices[boxTriangles[i]];
                Vector3 b = boxVertices[boxTriangles[i + 1]];
                Vector3 c = boxVertices[boxTriangles[i + 2]];
                if (!Corner(a) || !Corner(b) || !Corner(c)) return false;
                Vector3 cross = Vector3.Cross(b - a, c - a);
                int face = cross.x < 0f ? 0 : cross.x > 0f ? 1 : cross.y < 0f ? 2 : cross.y > 0f ? 3 : cross.z < 0f ? 4 : 5;
                int axis = face >> 1;
                float plane = (face & 1) == 0 ? -0.5f : 0.5f;
                if (a[axis] != plane || b[axis] != plane || c[axis] != plane || cross.sqrMagnitude != 1f) return false;
                int corners = (1 << CornerIndex(a)) | (1 << CornerIndex(b)) | (1 << CornerIndex(c));
                int shift = 2 * face;
                seen += 1 << shift;
                int triangles = (seen >> shift) & 3;
                if (triangles == 1) firstCorners[face] = corners;
                else if (triangles != 2 || !Complementary(firstCorners[face], corners, axis)) return false;
            }
            return seen == 0b10_10_10_10_10_10;
        }

        private static bool Complementary(int a, int b, int axis)
        {
            int different = a ^ b;
            if (Unity.Mathematics.math.countbits((uint)different) != 2) return false;
            int first = Unity.Mathematics.math.tzcnt((uint)different);
            int second = Unity.Mathematics.math.tzcnt((uint)(different & (different - 1)));
            return (first ^ second) == (7 ^ (1 << axis));
        }

        private static int CornerIndex(Vector3 p) => (p.x > 0f ? 1 : 0) | (p.y > 0f ? 2 : 0) | (p.z > 0f ? 4 : 0);

        private static bool Corner(Vector3 p) => Mathf.Abs(p.x) == 0.5f && Mathf.Abs(p.y) == 0.5f && Mathf.Abs(p.z) == 0.5f;

        private void ApplyAppearance(in ObjectInstInfo info, ref Slot slot)
        {
            slot.AppearanceId = info.AppearanceId;
            if (ConstructionAppearanceCatalog.TryResolve(registry.Get(info.PrefabID), info.AppearanceId, out var appearance)
                && constructionVisuals.Apply(slot.Object, slot.BlockRenderer, slot.BlockFilter, in appearance))
                slot.Appearance = appearance;
            else
            {
                constructionVisuals.Restore(slot.Object);
                slot.Appearance = default;
            }
        }

        public void OnPopFinished(long viewKey, int cell)
        {
            if (!views.TryGetValue(viewKey, out ChunkView view)) return;
            Slot slot = view[cell];
            if (slot.BlockRenderer == null) return;
            InvalidateConstructionAround(viewKey);
            if (generator.TryGetChunk(viewKey, out ChunkData chunk)
                && chunk.TryGetObject(cell >> ObjectInfo.LevelShift, cell & LevelMask, out var info))
            {
                ReadBlock(view, slot.Object, in info, ref slot);
                view[cell] = slot;
            }
        }

        public void OnShrinkFinished(PooledObject obj) => constructionVisuals.Restore(obj);
    }
}
