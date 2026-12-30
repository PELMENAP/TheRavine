#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.ObjectControl;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheRavine.Generator.EndlessGenerators
{
    public sealed partial class FarObjectRenderer
    {
        internal static IEnumerable<(long key, int ring, int x, int z)> CaptureChunks(long center, int outerRing)
        {
            for (int r = 1; r <= outerRing; r++)
            for (int z = -r; z <= r; z++)
            for (int x = -r; x <= r; x++)
            {
                if (ViewWedge.Ring(x, z) != r) continue;
                long block = MapGenerator.BlockCenterChunk(center, x, z);
                for (int gz = 0; gz < MapGenerator.WindowSide; gz++)
                for (int gx = 0; gx < MapGenerator.WindowSide; gx++)
                    yield return (MapGenerator.WindowChunk(block, gx, gz), r, x, z);
            }
        }

        private OriginalView capture;
        internal string CaptureError => capture?.Error;
        internal string CaptureReport => capture?.Report;

        internal void BeginCapture(Camera camera, ObjectInfoRegistry registry, int ring, int maxInstances, long maxTriangles)
        {
            if (capture != null) throw new InvalidOperationException("An Original capture is already running.");
            capture = new OriginalView(this, camera, registry, ring, maxInstances, maxTriangles);
        }

        internal void EndCapture()
        {
            if (capture == null) return;
            capture.Dispose();
            capture = null;
            // Recollect gameplay sources, including the GPU source and shadow lists.
            dirty = cpuVisibilityDirty = true;
        }

        private void TickCapture()
        {
            if (capture.Error != null) return;
            bool previous = capture.Uploaded;
            try { capture.Tick(); }
            catch (Exception ex)
            {
                capture.Error = ex.Message + "\n" + capture.Report;
                capture.Dispose();
            }
            if (previous != capture.Uploaded) dirty = cpuVisibilityDirty = true;
        }

        // Separate indirect lists use the same float4 layout and absolute index ranges as gameplay.
        // No pooled objects, changes to registry assets, or writes to live chunks.
        private sealed class OriginalView : IDisposable
        {
            private sealed class Batch
            {
                internal Mesh Mesh;
                internal Material[] Materials;
                internal GraphicsBuffer.IndirectDrawIndexedArgs[] Args;
                internal readonly List<Vector4> Positions = new();
                internal Bounds Bounds;
                internal ShadowCastingMode Shadows;
                internal long Triangles;
            }

            private struct RingCounts
            {
                internal int Gameplay, Proxies, Original, Restored, Skipped, Culled, Shadows, FullChunks, Unloaded;
            }

            private readonly MapGenerator map;
            private readonly Camera camera;
            private readonly ObjectInfoRegistry registry;
            private readonly long center;
            private readonly Matrix4x4 view, projection;
            private readonly Frustum6 frustum;
            private readonly int maxInstances;
            private readonly long maxTriangles;
            private readonly RingCounts[] counts;
            private readonly List<(long key, int ring, ChunkData data, int version, byte detail)> chunks = new();
            private readonly List<ObjectInstInfo> additions = new();
            private readonly HashSet<int> occupied = new();
            private readonly Dictionary<int, ObjectLodSet> originals = new();
            private readonly Dictionary<(int id, int variant, ShadowCastingMode mode), Batch> batches = new();
            private readonly List<(Mesh mesh, RenderParams parameters)> draws = new();
            private GraphicsBuffer positions, commands;
            private int cursor, instances;
            private long triangles;
            internal readonly int OuterRing;
            internal int DrawFrame { get; private set; } = -1;
            internal bool Uploaded { get; private set; }
            internal string Error;

            internal OriginalView(FarObjectRenderer renderer, Camera camera, ObjectInfoRegistry registry, int ring,
                int maxInstances, long maxTriangles)
            {
                map = renderer.generator;
                this.camera = camera;
                this.registry = registry;
                this.maxInstances = maxInstances;
                this.maxTriangles = maxTriangles;
                OuterRing = ring;
                counts = new RingCounts[ring + 1];
                // Record actual gameplay slots before switching lists, including mesh-to-quad fallback.
                var proxies = new HashSet<int>();
                foreach (var cmd in renderer.commands ?? Array.Empty<Command>())
                    if (cmd.Mesh == renderer.billboardQuad) proxies.Add(cmd.Batch);
                foreach (var cluster in renderer.activeClusters)
                {
                    if (cluster.ShadowOnly || cluster.Ring > ring || cluster.Owner == null) continue;
                    ref var stats = ref counts[cluster.Ring];
                    stats.Gameplay += cluster.CandidateCount;
                    var items = cluster.Owner.Objects;
                    for (int i = 0; i < items.Length; i++)
                    {
                        var item = items[i];
                        if ((uint)item.PrefabID >= (uint)renderer.denseById.Length) continue;
                        int d = renderer.denseById[item.PrefabID];
                        if (d < 0) continue;
                        int slot = renderer.slots[d * RingStride + cluster.Ring];
                        if (slot < 0) continue;
                        var type = renderer.types[d];
                        int variant = PooledObject.SeedOf(item.Position) % type.VariantCount;
                        int batch = type.BatchBase + (variant * type.SlotsPerVariant + slot) * type.Stride;
                        if (proxies.Contains(batch)) stats.Proxies++;
                    }
                }
                center = map.WindowCenter;
                view = camera.worldToCameraMatrix;
                projection = camera.nonJitteredProjectionMatrix;
                frustum = Frustum6.FromViewProjection(projection * view);
                // Enumerate a fixed lattice, not dictionary order. Include loaded side blocks
                // beyond the gameplay wedge for overscan, plus the sun's off-screen casters.
                foreach (var (key, r, x, z) in CaptureChunks(center, ring))
                {
                    bool required = ViewWedge.Contains(map.Sector, x, z) ||
                        (VisibilityRuntime.Effective.ShadowPassPreserveOffCamera && map.SunReach.Contains(x, z));
                    if (!map.TryGetChunk(key, out var data) || data.DetailLevel == ChunkData.NotGenerated)
                    {
                        if (required) throw new InvalidOperationException($"Ring {r}: missing loaded chunk {key}. Wait for streaming or reduce range.");
                        counts[r].Unloaded++;
                        continue;
                    }
                    chunks.Add((key, r, data, data.Version, data.DetailLevel));
                }
            }

            internal string Report
            {
                get
                {
                    var text = new StringBuilder($"Original {cursor}/{chunks.Count} chunks · {instances} instances · {triangles} triangles");
                    for (int r = 1; r <= OuterRing; r++)
                    {
                        var c = counts[r];
                        text.Append($"\nR{r} game candidates {c.Gameplay} (proxy {c.Proxies}) → LOD0 {c.Original}, restored {c.Restored}, shadow-only {c.Shadows}, culled {c.Culled}, skipped {c.Skipped}, at spawn cap {c.FullChunks}, unloaded side chunks {c.Unloaded}");
                    }
                    return text.ToString();
                }
            }

            internal void Tick()
            {
                if (DrawFrame == Time.frameCount) return;
                if (center != map.WindowCenter || camera == null || camera != Camera.main ||
                    view != camera.worldToCameraMatrix || projection != camera.nonJitteredProjectionMatrix)
                    throw new InvalidOperationException("View changed during Original capture. Reframe and retry.");

                int end = Math.Min(cursor + 24, chunks.Count);
                TerrainHorizonOcclusion horizon = null;
                if (cursor < end && VisibilityRuntime.Effective.TerrainHorizonOcclusion)
                    map.TryGetTerrainHorizon(camera, out horizon);
                for (; cursor < end; cursor++)
                {
                    var chunk = chunks[cursor];
                    CheckChunk(cursor);
                    var objects = chunk.data.Objects;
                    for (int i = 0; i < objects.Length; i++) Add(objects[i], chunk.ring, false, horizon);
                    var generator = map.GeneratorAt(Position2Int.GetY(chunk.key));
                    if (generator.CaptureMissing(chunk.data, chunk.key, additions, occupied))
                        counts[chunk.ring].FullChunks++;
                    foreach (var item in additions) Add(item, chunk.ring, true, horizon);
                }
                if (cursor < chunks.Count) return;
                for (int i = 0; i < chunks.Count; i++) CheckChunk(i);
                if (!Uploaded) Upload();
                for (int i = 0; i < draws.Count; i++)
                {
                    var draw = draws[i];
                    Graphics.RenderMeshIndirect(in draw.parameters, draw.mesh, commands, 1, i);
                }
                DrawFrame = Time.frameCount;
            }

            private void CheckChunk(int index)
            {
                var chunk = chunks[index];
                if (!map.TryGetChunk(chunk.key, out var data) || data != chunk.data ||
                    data.DetailLevel != chunk.detail || data.Version != chunk.version)
                    throw new InvalidOperationException($"Ring {chunk.ring}: chunk changed during capture. Retry with a stable view or a smaller range.");
            }

            private void Add(ObjectInstInfo item, int ring, bool restored, TerrainHorizonOcclusion horizon)
            {
                ref var stats = ref counts[ring];
                if (item.PrefabID == ObjectInstInfo.PlaceholderId) { stats.Skipped++; return; }
                ObjectInfo info = registry.Get(item.PrefabID);
                if (info == null) throw new InvalidOperationException($"Ring {ring}: missing prefab ID {item.PrefabID}.");
                if (!originals.TryGetValue(item.PrefabID, out var set))
                {
                    set = info.LodSet;
                    if (info.ObjectPrefab != null && info.ObjectPrefab.TryGetComponent(out RuntimeTreePlacer placer) &&
                        placer.CaptureCollection != null) set = placer.CaptureCollection;
                    originals.Add(item.PrefabID, set);
                }
                if (set == null && info.FarMode == FarMode.Hidden)
                {
                    stats.Skipped++;
                    return;
                }
                if (set == null || set.VariantCount == 0)
                    throw new InvalidOperationException($"Ring {ring}: missing original collection for {info.name}.");
                int variant = PooledObject.SeedOf(item.Position) % set.VariantCount;
                Mesh mesh = set.OriginalMesh(variant);
                if (mesh == null) throw new InvalidOperationException($"Ring {ring}: missing {info.name} variant {variant}.");
                Bounds bounds = mesh.bounds;
                bounds.center += item.Position;
                float margin = VisibilityRuntime.Config.AnimationMargin + VisibilityRuntime.Config.BoundsMargin;
                bounds.Expand(2f * margin);
                bool visible = frustum.TestAabb(bounds.min, bounds.max) != FrustumTestResult.Outside &&
                    (horizon == null || !horizon.IsOccluded(bounds.min, bounds.max, margin));
                bool caster = info.CastShadowsFar && bounds.SqrDistance(camera.transform.position) <=
                    map.Settings.farShadowDistance * map.Settings.farShadowDistance;
                if (!visible && !caster) { stats.Culled++; return; }
                var mode = !visible ? ShadowCastingMode.ShadowsOnly : caster ? ShadowCastingMode.On : ShadowCastingMode.Off;
                var key = (item.PrefabID, variant, mode);
                if (!batches.TryGetValue(key, out var batch))
                {
                    batch = MakeBatch(set, mesh, variant, mode, ring);
                    batches.Add(key, batch);
                    batch.Bounds = bounds;
                }
                if (instances >= maxInstances || triangles + batch.Triangles > maxTriangles)
                    throw new InvalidOperationException($"Ring {ring}: limit {maxInstances} instances / {maxTriangles} triangles. Reduce outer ring or increase budget.");
                instances++;
                triangles += batch.Triangles;
                batch.Bounds.Encapsulate(bounds);
                batch.Positions.Add(new Vector4(item.Position.x, item.Position.y, item.Position.z, 1f));
                stats.Original++;
                if (restored || info.VisibleRings < ring || info.FarMode == FarMode.Hidden) stats.Restored++;
                if (!visible) stats.Shadows++;
            }

            private static Batch MakeBatch(ObjectLodSet set, Mesh mesh, int variant, ShadowCastingMode mode, int ring)
            {
                int n = set.SubmeshCount;
                if (n <= 0 || mesh.subMeshCount != n)
                    throw new InvalidOperationException($"Ring {ring}: incomplete submeshes on {mesh.name}.");
                var batch = new Batch
                {
                    Mesh = mesh, Shadows = mode, Materials = new Material[n],
                    Args = new GraphicsBuffer.IndirectDrawIndexedArgs[n]
                };
                for (int sub = 0; sub < n; sub++)
                {
                    var mat = set.OriginalMaterial(variant, sub);
                    if (!Supported(mat) || !FarBatchMath.TryMeshRange(set, mesh, variant, 0, sub, out uint start, out uint count))
                        throw new InvalidOperationException($"Ring {ring}: missing LOD0 range/material on {mesh.name}, variant {variant}, submesh {sub}.");
                    batch.Materials[sub] = mat;
                    batch.Args[sub] = new GraphicsBuffer.IndirectDrawIndexedArgs
                    {
                        startIndex = start, indexCountPerInstance = count,
                        baseVertexIndex = (uint)mesh.GetBaseVertex(sub)
                    };
                    batch.Triangles += count / 3;
                }
                return batch;
            }

            private void Upload()
            {
                if (instances > 0)
                {
                    if (!SystemInfo.supportsInstancing || !SystemInfo.supportsIndirectArgumentsBuffer)
                        throw new InvalidOperationException($"Rings 1–{OuterRing}: indirect instancing is not supported.");
                    positions = new GraphicsBuffer(GraphicsBuffer.Target.Structured, instances, sizeof(float) * 4);
                    var args = new List<GraphicsBuffer.IndirectDrawIndexedArgs>();
                    int offset = 0;
                    foreach (var batch in batches.Values)
                    {
                        var props = new MaterialPropertyBlock();
                        props.SetBuffer(InstancesId, positions);
                        props.SetFloat(InstanceOffsetId, offset);
                        positions.SetData(batch.Positions, 0, offset, batch.Positions.Count);
                        offset += batch.Positions.Count;
                        for (int i = 0; i < batch.Args.Length; i++)
                        {
                            var arg = batch.Args[i];
                            arg.instanceCount = (uint)batch.Positions.Count;
                            args.Add(arg);
                            var rp = CreateParams(batch.Materials[i], props, batch.Shadows);
                            rp.worldBounds = batch.Bounds;
                            rp.camera = camera;
                            draws.Add((batch.Mesh, rp));
                        }
                    }
                    commands = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, args.Count, GraphicsBuffer.IndirectDrawIndexedArgs.size);
                    commands.SetData(args);
                }
                Uploaded = true;
            }

            public void Dispose()
            {
                positions?.Release();
                commands?.Release();
                positions = commands = null;
                Uploaded = false;
                draws.Clear();
                batches.Clear();
            }
        }
    }
}
#endif
