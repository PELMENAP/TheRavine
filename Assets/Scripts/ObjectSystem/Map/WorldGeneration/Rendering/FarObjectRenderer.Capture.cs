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
        internal string ValidateCapture() => capture != null ? capture.ValidateFrame() :
            throw new InvalidOperationException("Original capture lost its renderer.");
        internal void AcceptReference() => capture.AcceptReference(this);

        internal void BeginCapture(Camera camera, ObjectInfoRegistry registry, int ring, int maxInstances, long maxTriangles, int attempt)
        {
            if (capture != null) throw new InvalidOperationException("An Original capture is already running.");
            capture = new OriginalView(this, camera, registry, ring, maxInstances, maxTriangles, attempt);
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
            if (capture.Error != null || capture.Invalidation != null) return;
            bool previous = capture.Uploaded;
            bool hadInputs = capture.Acquired;
            try { capture.Tick(); }
            catch (Exception ex)
            {
                capture.Error = ex.Message + "\n" + capture.Report;
                capture.Dispose();
            }
            // Refresh Gameplay on the acquisition tick even after a streaming wait.
            if (previous != capture.Uploaded || hadInputs != capture.Acquired) dirty = cpuVisibilityDirty = true;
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
            private readonly OriginalCaptureSnapshot chunks = new();
            private readonly int attempt;
            private readonly int seed;
            private float water, shadowDistance;
            private int visibilityRevision, sector;
            private SunReach sunReach;
            private readonly Func<OriginalCaptureSnapshot.Entry, ChunkData, bool> equivalent;
            private readonly Func<int, bool> included;
            internal bool Acquired { get; private set; }
            private bool building;
            private TerrainHorizonOcclusion horizon;
            private string pending;
            internal string Invalidation { get; private set; }
            private readonly List<ObjectInstInfo> additions = new();
            private readonly HashSet<int> occupied = new();
            private readonly Dictionary<int, ObjectLodSet> originals = new();
            private readonly Dictionary<(int id, int variant, ShadowCastingMode mode), Batch> batches = new();
            private readonly List<(Mesh mesh, RenderParams parameters)> draws = new();
            private GraphicsBuffer positions, commands;
            private int cursor, instances, uploadedInstances;
            private IEnumerator<bool> upload;
            private long triangles;
            internal readonly int OuterRing;
            internal int DrawFrame { get; private set; } = -1;
            internal bool Uploaded { get; private set; }
            internal string Error;

            internal OriginalView(FarObjectRenderer renderer, Camera camera, ObjectInfoRegistry registry, int ring,
                int maxInstances, long maxTriangles, int attempt)
            {
                map = renderer.generator;
                this.camera = camera;
                this.registry = registry;
                this.maxInstances = maxInstances;
                this.maxTriangles = maxTriangles;
                OuterRing = ring;
                counts = new RingCounts[ring + 1];
                this.attempt = attempt;
                seed = map.Seed;
                included = Included;
                equivalent = SameScenery;
                center = map.WindowCenter;
                view = camera.worldToCameraMatrix;
                projection = camera.nonJitteredProjectionMatrix;
                frustum = Frustum6.FromViewProjection(projection * view);
            }

            internal void AcceptReference(FarObjectRenderer renderer)
            {
                if (!Acquired || building || Invalidation != null || DrawFrame != Time.frameCount)
                    throw new InvalidOperationException("Original reference was not ready.");
                // Record actual gameplay slots before switching lists, including mesh-to-quad fallback.
                var proxies = new HashSet<int>();
                foreach (var cmd in renderer.commands ?? Array.Empty<Command>())
                    if (cmd.Mesh == renderer.billboardQuad) proxies.Add(cmd.Batch);
                foreach (var cluster in renderer.activeClusters)
                {
                    if (cluster.ShadowOnly || cluster.Ring > OuterRing || cluster.Owner == null) continue;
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
                building = true;
            }

            // Called by FarObjectRenderer.Tick after commands, synchronous jobs, dirty views and terrain.
            // No jobs, streaming requests or pool references survive the copy.
            private void Acquire()
            {
                pending = null;
                int extent = Math.Max(OuterRing, map.ViewRingCount);
                // Check residency before allocating any native memory. A streaming wait is not a retry.
                foreach (var (key, r, x, z) in CaptureChunks(center, extent))
                {
                    if (!Required(x, z)) continue;
                    if (!map.TryGetChunk(key, out var chunk) || chunk.DetailLevel > r)
                    {
                        pending = $"waiting for ring {r} key {key} ({Position2Int.GetX(key)}, {Position2Int.GetY(key)})";
                        return;
                    }
                }
                for (int z = 0; z < MapGenerator.WindowSide; z++)
                for (int x = 0; x < MapGenerator.WindowSide; x++)
                {
                    long key = MapGenerator.WindowChunk(center, x, z);
                    if (!map.TryGetChunk(key, out var data) || data.DetailLevel != 0)
                    {
                        pending = $"waiting for near chunk {key}";
                        chunks.Dispose();
                        return;
                    }
                    chunks.Add(key, 0, data, false, false);
                }

                foreach (var (key, r, x, z) in CaptureChunks(center, extent))
                {
                    if (r > OuterRing && !Required(x, z)) continue;
                    bool loaded = map.TryGetChunk(key, out var data) && data.DetailLevel != ChunkData.NotGenerated;
                    bool copy = loaded && r <= OuterRing;
                    if (!loaded && r <= OuterRing) counts[r].Unloaded++;
                    bool spawn = copy && map.GeneratorAt(Position2Int.GetY(key)).NeedsCaptureSpawn(data.DetailLevel);
                    chunks.Add(key, r, data, copy, spawn, watchObjects: loaded && !copy);
                }
                if (VisibilityRuntime.Effective.TerrainHorizonOcclusion && map.TryGetTerrainHorizon(camera, out var current))
                    horizon = current.CopyForCapture();
                water = map.WaterLevel;
                shadowDistance = map.Settings.farShadowDistance;
                visibilityRevision = VisibilityRuntime.Revision;
                sector = map.Sector.Index;
                sunReach = map.SunReach;
                Acquired = true;
            }

            private bool Required(int x, int z) => ViewWedge.Contains(map.Sector, x, z) ||
                (VisibilityRuntime.Effective.ShadowPassPreserveOffCamera && map.SunReach.Contains(x, z));

            private ObjectLodSet Collection(int id, ObjectInfo info)
            {
                if (originals.TryGetValue(id, out var set)) return set;
                set = info.LodSet;
                if (info.ObjectPrefab != null && info.ObjectPrefab.TryGetComponent(out RuntimeTreePlacer placer) &&
                    placer.CaptureCollection != null) set = placer.CaptureCollection;
                originals.Add(id, set);
                return set;
            }

            private bool Included(int id)
            {
                if (id == ObjectInstInfo.PlaceholderId) return false;
                var info = registry.Get(id);
                return info == null || info.FarMode != FarMode.Hidden || Collection(id, info) != null;
            }

            private bool SameScenery(OriginalCaptureSnapshot.Entry entry, ChunkData current) =>
                chunks.SameScenery(entry, current, map.GeneratorAt(Position2Int.GetY(entry.Key)), included);

            internal string ValidateFrame()
            {
                if (Invalidation != null) return Invalidation;
                if (map == null || seed != map.Seed || center != map.WindowCenter || camera == null ||
                    camera != Camera.main || view != camera.worldToCameraMatrix || projection != camera.nonJitteredProjectionMatrix)
                    throw new InvalidOperationException("World or view changed during Original capture.");
                if (!Acquired) return null;
                string stage = !building ? "reference" : Uploaded ? "settling" : cursor < chunks.Count ? "build" : "upload";
                Invalidation = chunks.Validate(map, Time.frameCount, stage, attempt, equivalent);
                if (Invalidation != null) Invalidation += $" · cursor {cursor}/{chunks.Count}";
                if (Invalidation == null)
                {
                    string reason = water != map.WaterLevel ? "Water level" :
                        sector != map.Sector.Index ? "View sector" :
                        shadowDistance != map.Settings.farShadowDistance || !sunReach.Equals(map.SunReach) ? "Shadow reach" :
                        visibilityRevision != VisibilityRuntime.Revision ? "Visibility settings" : null;
                    if (reason != null) Invalidation = $"{reason} changed · frame {Time.frameCount} · {stage} · attempt {attempt}";
                }
                return Invalidation;
            }

            internal string Report
            {
                get
                {
                    if (pending != null) return pending;
                    var text = new StringBuilder($"Attempt {attempt} · {chunks.Bytes / 1048576f:F1} MiB inputs · Original {cursor}/{chunks.Count} chunks · uploaded {uploadedInstances}/{instances} instances · {triangles} triangles");
                    for (int r = 1; r <= OuterRing; r++)
                    {
                        var c = counts[r];
                        text.Append($"\nR{r} game candidates {c.Gameplay} (proxy {c.Proxies}) → LOD0 {c.Original}, restored {c.Restored}, shadow-only {c.Shadows}, culled {c.Culled}, skipped {c.Skipped}, at spawn cap {c.FullChunks}, unloaded side chunks {c.Unloaded}");
                    }
                    if (chunks.FirstBenign != null)
                        text.Append($"\n{chunks.BenignCount} equivalent changes · first {chunks.FirstBenign}");
                    return text.ToString();
                }
            }

            internal void Tick()
            {
                if (DrawFrame == Time.frameCount) return;
                if (ValidateFrame() != null) return;
                if (!Acquired)
                {
                    Array.Clear(counts, 0, counts.Length);
                    Acquire();
                    if (!Acquired) return;
                }
                if (!building)
                {
                    DrawFrame = Time.frameCount;
                    return;
                }

                int end = Math.Min(cursor + 24, chunks.Count);
                for (; cursor < end; cursor++)
                {
                    var chunk = chunks[cursor];
                    var objects = chunk.Inputs.Objects;
                    for (int i = 0; i < objects.Length; i++) Add(objects[i], chunk.Ring, false);
                    var generator = map.GeneratorAt(Position2Int.GetY(chunk.Key));
                    if (generator.CaptureMissing(chunk.Inputs, chunk.Key, additions, occupied))
                        counts[chunk.Ring].FullChunks++;
                    foreach (var item in additions) Add(item, chunk.Ring, true);
                }
                if (cursor < chunks.Count) return;
                if (!Uploaded)
                {
                    if (ValidateFrame() != null) return;
                    upload ??= Upload();
                    if (upload.MoveNext()) return;
                    upload.Dispose();
                    upload = null;
                    Uploaded = true;
                }
                for (int i = 0; i < draws.Count; i++)
                {
                    var draw = draws[i];
                    Graphics.RenderMeshIndirect(in draw.parameters, draw.mesh, commands, 1, i);
                }
                DrawFrame = Time.frameCount;
            }

            private void Add(ObjectInstInfo item, int ring, bool restored)
            {
                ref var stats = ref counts[ring];
                if (item.PrefabID == ObjectInstInfo.PlaceholderId) { stats.Skipped++; return; }
                ObjectInfo info = registry.Get(item.PrefabID);
                if (info == null) throw new InvalidOperationException($"Ring {ring}: missing prefab ID {item.PrefabID}.");
                var set = Collection(item.PrefabID, info);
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
                    shadowDistance * shadowDistance;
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

            private IEnumerator<bool> Upload()
            {
                if (instances > 0)
                {
                    if (!SystemInfo.supportsInstancing || !SystemInfo.supportsIndirectArgumentsBuffer)
                        throw new InvalidOperationException($"Rings 1–{OuterRing}: indirect instancing is not supported.");
                    positions = new GraphicsBuffer(GraphicsBuffer.Target.Structured, instances, sizeof(float) * 4);
                    var args = new List<GraphicsBuffer.IndirectDrawIndexedArgs>();
                    int remaining = 8192;
                    int slots = 64;
                    foreach (var batch in batches.Values)
                    {
                        var props = new MaterialPropertyBlock();
                        props.SetBuffer(InstancesId, positions);
                        props.SetFloat(InstanceOffsetId, uploadedInstances);
                        int start = 0;
                        while (start < batch.Positions.Count)
                        {
                            if (remaining == 0 || slots == 0)
                            {
                                yield return true;
                                remaining = 8192;
                                slots = 64;
                            }
                            int n = Math.Min(remaining, batch.Positions.Count - start);
                            positions.SetData(batch.Positions, start, uploadedInstances, n);
                            start += n;
                            uploadedInstances += n;
                            remaining -= n;
                        }
                        slots--;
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
            }

            public void Dispose()
            {
                upload?.Dispose();
                upload = null;
                chunks.Dispose();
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
