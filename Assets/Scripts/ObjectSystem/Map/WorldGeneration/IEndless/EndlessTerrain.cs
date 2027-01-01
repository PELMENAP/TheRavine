using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

using TheRavine.Base;
using TheRavine.ViewControl;

namespace TheRavine.Generator
{
    namespace EndlessGenerators
    {
        public sealed class EndlessTerrain : IEndless, IViewDirectional, ISunCaster
        {
            private const int BlockCells = MapGenerator.WindowSide * MapGenerator.TerrainSide;
            private const float BlockWorld = MapGenerator.WindowSide * MapGenerator.chunkSize;
            private const float MinBoundsHeight = 1000f;
            private const int RowBatch = 8;
            private const MeshUpdateFlags UpdateFlags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;

            private sealed class MeshLevel
            {
                public int Step;
                public int Verts;
                public int VertexCount;
                public int IndexCount;
                public float SkirtDepth;
                public NativeArray<ushort> Indices;
            }

            private sealed class MeshTarget
            {
                public MeshLevel Level;
                public Mesh Mesh;
                public Transform Transform;
                public MeshRenderer Renderer;
                public int Bx;
                public int Bz;
                public int Lod;
                public bool Active;
                public bool Dirty;
                public bool HasContent;
                public long Stamp;
            }

            private readonly MapGenerator generator;
            private readonly MeshLevel[] levels;
            private readonly MeshTarget central;
            private readonly MeshTarget[] pool;
            private readonly ViewBlock[] wanted;
            private readonly int[] order;
            private readonly Bounds localBounds;
            private readonly float boundsHeight;
            private readonly Mesh.MeshDataArray[] pendingData;
            private readonly int[] pendingBlocks;
            private NativeArray<JobHandle> handles;

            private long center;
            private bool hasCenter;
            private bool centralDirty;
            private int orderCount;
            private long stamp;
            private ViewSector sector;
            private SunReach sunReach;
            private CameraFrustumState frustumState;

            public int BuiltBlocks { get; private set; }
            public int CandidateBlocks { get; private set; }
            public int VisibleBlocks { get; private set; }
            public int ShadowOnlyBlocks { get; private set; }
            public int FrustumRejectedBlocks { get; private set; }

#if UNITY_EDITOR
            internal bool CaptureReady
            {
                get
                {
                    if (centralDirty || !Rendering(central)) return false;
                    foreach (var block in pool)
                        if (block.Active && (block.Dirty || !block.HasContent)) return false;
                    return true;
                }
            }
#endif

            public int ActiveBlocks
            {
                get
                {
                    int count = Rendering(central) ? 1 : 0;
                    for (int i = 0; i < pool.Length; i++) if (Rendering(pool[i])) count++;
                    return count;
                }
            }

            private static bool Rendering(MeshTarget block) =>
                block.Renderer != null && block.Renderer.enabled && block.Renderer.gameObject.activeInHierarchy;

            public EndlessTerrain(MapGenerator _generator, ChunkGenerationSettings settings)
            {
                generator = _generator;
                sector = generator.Sector;
                sunReach = generator.SunReach;
                boundsHeight = math.max(MinBoundsHeight, 2.5f * generator.ReliefHeight);
                localBounds = new Bounds(
                    new Vector3(BlockWorld * 0.5f, 0f, BlockWorld * 0.5f),
                    new Vector3(BlockWorld, boundsHeight, BlockWorld));

                int ringCount = generator.LodRingCount;
                levels = new MeshLevel[ringCount + 1];
                levels[0] = CreateLevel(1, settings.skirtDepth);
                for (int r = 1; r <= ringCount; r++)
                    levels[r] = CreateLevel(ValidStep(settings.lodSteps[r - 1]), settings.skirtDepth);

                central = new MeshTarget
                {
                    Level = levels[0],
                    Mesh = CreateMesh("TerrainCentral"),
                    Renderer = generator.terrainFilter.GetComponent<MeshRenderer>(),
                    Transform = generator.terrainTransform,
                    Active = true
                };
                central.Renderer.shadowCastingMode = ShadowCastingMode.On;
                central.Renderer.receiveShadows = true;
                generator.terrainFilter.sharedMesh = central.Mesh;

                int poolSize = SunReach.BlocksInRings(ringCount);
                pool = new MeshTarget[poolSize];
                wanted = new ViewBlock[math.max(poolSize, 1)];
                order = new int[math.max(poolSize, 1)];
                pendingData = new Mesh.MeshDataArray[math.max(poolSize, 1)];
                pendingBlocks = new int[math.max(poolSize, 1)];
                handles = new NativeArray<JobHandle>(math.max(poolSize, 1), Allocator.Persistent);

                var material = central.Renderer.sharedMaterial;
                var root = generator.terrainTransform.parent;

                for (int i = 0; i < pool.Length; i++)
                    pool[i] = CreateBlock(i, material, root);
            }

            private MeshTarget CreateBlock(int index, Material material, Transform root)
            {
                var go = new GameObject($"TerrainBlock_{index}");
                if (root != null) go.transform.SetParent(root, false);

                Mesh mesh = CreateMesh(go.name);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.enabled = false;

                return new MeshTarget
                {
                    Mesh = mesh,
                    Transform = go.transform,
                    Renderer = renderer
                };
            }

            private static int ValidStep(int step)
            {
                step = math.clamp(step, 1, MapGenerator.TerrainSide);
                return math.min(math.ceilpow2(step), MapGenerator.TerrainSide);
            }

            private static MeshLevel CreateLevel(int step, float skirtDepth)
            {
                int verts = BlockCells / step + 1;
                int vertexCount = TerrainIndexBuilder.VertexCount(verts);
                if (vertexCount > ushort.MaxValue + 1)
                    throw new System.InvalidOperationException($"Terrain level step {step}: {vertexCount} vertices exceed 16-bit indices");

                NativeArray<ushort> indices = TerrainIndexBuilder.Build(verts, Allocator.Persistent);

                return new MeshLevel
                {
                    Step = step,
                    Verts = verts,
                    VertexCount = vertexCount,
                    IndexCount = indices.Length,
                    SkirtDepth = skirtDepth * step * MapGenerator.TerrainScale,
                    Indices = indices
                };
            }

            private Bounds BoundsAt(float originZ)
            {
                float2 span = generator.Ravine.ElevationRange(originZ, originZ + BlockWorld);
                return new Bounds(
                    new Vector3(BlockWorld * 0.5f, (span.x + span.y) * 0.5f, BlockWorld * 0.5f),
                    new Vector3(BlockWorld, boundsHeight + span.y - span.x, BlockWorld));
            }

            private Mesh CreateMesh(string name)
            {
                var mesh = new Mesh { name = name, bounds = localBounds };
                mesh.MarkDynamic();
                return mesh;
            }

            /// <summary>Moves the terrain window and synchronously rebuilds the LOD 0 <c>central</c> block by design (called only on chunk-center change).</summary>
            public void UpdateChunk(long newCenter)
            {
                center = newCenter;
                hasCenter = true;

                for (int i = 0; i < pool.Length; i++)
                {
                    pool[i].HasContent = false;
                    pool[i].Dirty = pool[i].Active;
                }

                ApplySector();

                if (!generator.TryBuildHeightWindow(center, out HeightWindow window))
                    return;

                Vector3 origin = MapGenerator.WindowOriginWorld(center);
                Schedule(central, window, BoundsAt(origin.z), out Mesh.MeshDataArray data).Complete();
                Apply(central, data, origin);
            }

            public void SetSector(ViewSector newSector)
            {
                if (newSector == sector) return;
                sector = newSector;

                if (hasCenter) ApplySector();
            }

            public void SetSunReach(SunReach reach)
            {
                sunReach = reach;
                if (hasCenter) ApplySector();
            }

            // Blocks after the first `visible` ones are out of the view and only cast shadows.
            private void ApplySector()
            {
                int visible = pool.Length > 0 ? ViewWedge.Collect(sector, generator.LodRingCount, wanted) : 0;
                int count = pool.Length > 0 ? sunReach.Append(sector, generator.LodRingCount, wanted, visible) : 0;

                for (int i = 0; i < pool.Length; i++)
                {
                    MeshTarget slot = pool[i];
                    if (!slot.Active) continue;

                    if (IndexOfWanted(slot.Bx, slot.Bz, count) >= 0) continue;

                    if (slot.Dirty) slot.HasContent = false;
                    slot.Active = false;
                    slot.Dirty = false;
                    slot.Renderer.enabled = false;
                    slot.Stamp = ++stamp;
                }

                orderCount = 0;
                for (int w = 0; w < count; w++)
                {
                    ViewBlock block = wanted[w];
                    int slotIndex = FindActive(block.X, block.Z);

                    if (slotIndex < 0)
                    {
                        slotIndex = TakeSlot(block.X, block.Z, block.Ring);
                        if (slotIndex < 0) continue;

                        MeshTarget slot = pool[slotIndex];
                        bool reuse = slot.HasContent && slot.Bx == block.X && slot.Bz == block.Z && slot.Lod == block.Ring;

                        slot.Bx = block.X;
                        slot.Bz = block.Z;
                        slot.Lod = block.Ring;
                        slot.Level = levels[block.Ring];
                        slot.Active = true;
                        slot.Dirty = !reuse;
                        slot.HasContent = reuse;
                        slot.Transform.position = BlockPosition(slot);
                        slot.Renderer.enabled = reuse;
                    }

                    pool[slotIndex].Renderer.shadowCastingMode = w < visible ? ShadowCastingMode.On : ShadowCastingMode.ShadowsOnly;
                    order[orderCount++] = slotIndex;
                }
            }

            private int IndexOfWanted(int bx, int bz, int count)
            {
                for (int w = 0; w < count; w++)
                    if (wanted[w].X == bx && wanted[w].Z == bz) return w;
                return -1;
            }

            private int FindActive(int bx, int bz)
            {
                for (int i = 0; i < pool.Length; i++)
                    if (pool[i].Active && pool[i].Bx == bx && pool[i].Bz == bz) return i;
                return -1;
            }

            private int TakeSlot(int bx, int bz, int lod)
            {
                int best = -1;
                for (int i = 0; i < pool.Length; i++)
                {
                    MeshTarget slot = pool[i];
                    if (slot.Active) continue;

                    if (slot.HasContent && slot.Bx == bx && slot.Bz == bz && slot.Lod == lod) return i;
                    if (best < 0 || slot.Stamp < pool[best].Stamp) best = i;
                }
                return best;
            }

            public void OnTerrainChanged(long chunkKey)
            {
                if (!hasCenter) return;

                if (MapGenerator.IsInWindow(center, chunkKey, MapGenerator.chunkScale + HeightWindow.Radius))
                    centralDirty = true;

                for (int i = 0; i < pool.Length; i++)
                {
                    MeshTarget slot = pool[i];
                    if (!slot.HasContent && !slot.Dirty) continue;
                    if (!MapGenerator.IsInWindow(BlockCenter(slot), chunkKey, MapGenerator.chunkScale + HeightWindow.Radius)) continue;

                    if (slot.Active) slot.Dirty = true;
                    else slot.HasContent = false;
                }
            }

            public void Tick(long deadline)
            {
                if (!hasCenter) return;

                int currentFrame = Time.frameCount;
                bool diag = VisibilityDiagnostics.Enabled;
                bool debugVis = VisibilityDebugOverlay.IsEnabled;
                bool useFrustum = VisibilityRuntime.Effective.HierarchicalFrustum;
                if (diag) VisibilityDiagnostics.EnsureFrame(currentFrame);
                if (debugVis) VisibilityDebugOverlay.BeginFrame(currentFrame);

                Camera camera = useFrustum || diag || debugVis ? Camera.main : null;
                frustumState.Update(camera);
                bool hasFrustum = frustumState.Valid;

                // Track per-block visibility without hiding active wedge meshes (avoids missing terrain / seams on fast turns).
                if (diag || debugVis)
                    RecordTerrainVisibility(hasFrustum);

                if (centralDirty)
                {
                    centralDirty = false;
                    if (generator.TryBuildHeightWindow(center, out HeightWindow centralWindow))
                    {
                        Vector3 centralOrigin = MapGenerator.WindowOriginWorld(center);
                        Schedule(central, centralWindow, BoundsAt(centralOrigin.z), out Mesh.MeshDataArray centralData).Complete();
                        Apply(central, centralData, centralOrigin);
                    }
                }

                int n = 0;
                // Two passes when frustum is active: build blocks intersecting the camera frustum first, then remaining wedge/shadow blocks.
                int passes = hasFrustum && useFrustum ? 2 : 1;
                for (int pass = 0; pass < passes; pass++)
                {
                    for (int k = 0; k < orderCount; k++)
                    {
                        int index = order[k];
                        MeshTarget block = pool[index];
                        if (!block.Active || !block.Dirty) continue;
                        if (FrameBudget.Expired(deadline)) break;

                        if (passes == 2)
                        {
                            bool inFrustum = IsBlockInFrustum(block, in frustumState.Frustum);
                            if (pass == 0 && !inFrustum) continue;
                            if (pass == 1 && inFrustum) continue;
                        }

                        long blockCenter = BlockCenter(block);
                        if (!generator.EnsureRegion(blockCenter, HeightWindow.Radius, block.Lod, deadline)) break;
                        if (!generator.TryBuildHeightWindow(blockCenter, out HeightWindow window)) break;

                        handles[n] = Schedule(block, window, BoundsAt(BlockPosition(block).z), out pendingData[n]);
                        pendingBlocks[n++] = index;
                        block.Dirty = false;
                    }
                }

                if (n == 0) return;

                JobHandle.CombineDependencies(handles.GetSubArray(0, n)).Complete();

                Vector3 origin = MapGenerator.WindowOriginWorld(center);
                for (int k = 0; k < n; k++)
                {
                    MeshTarget block = pool[pendingBlocks[k]];
                    Apply(block, pendingData[k], origin + BlockOffset(block));
                    pendingData[k] = default;
                    block.HasContent = true;
                    block.Renderer.enabled = true;
                    BuiltBlocks++;
                }
            }

            private bool IsBlockInFrustum(MeshTarget block, in Frustum6 frustum)
            {
                Vector3 pos = BlockPosition(block);
                Bounds b = BoundsAt(pos.z);
                float3 min = (float3)pos + (float3)b.min;
                float3 max = (float3)pos + (float3)b.max;
                return frustum.TestAabb(min, max, VisibilityRuntime.Config.BoundsMargin) != FrustumTestResult.Outside;
            }

            private void RecordTerrainVisibility(bool hasFrustum)
            {
                int candidates = 0;
                int visible = 0;
                int shadowOnly = 0;
                int rejected = 0;
                float margin = VisibilityRuntime.Config.BoundsMargin;

                Vector3 centralPos = MapGenerator.WindowOriginWorld(center);
                Bounds centralBounds = BoundsAt(centralPos.z);
                candidates++;
                if (Rendering(central))
                {
                    FrustumTestResult res = hasFrustum
                        ? frustumState.Frustum.TestAabb((float3)centralPos + (float3)centralBounds.min, (float3)centralPos + (float3)centralBounds.max, margin)
                        : FrustumTestResult.Inside;
                    if (res == FrustumTestResult.Outside) rejected++;
                    else visible++;
                    VisibilityDebugOverlay.Record(
                        (float3)centralPos + (float3)centralBounds.min,
                        (float3)centralPos + (float3)centralBounds.max,
                        res == FrustumTestResult.Outside ? VisibilityCullReason.FrustumCulled
                            : res == FrustumTestResult.Intersecting ? VisibilityCullReason.Intersecting
                            : VisibilityCullReason.Visible,
                        VisibilityCategory.Terrain);
                }

                for (int i = 0; i < pool.Length; i++)
                {
                    MeshTarget block = pool[i];
                    if (!block.Active) continue;
                    candidates++;
                    Vector3 pos = BlockPosition(block);
                    Bounds b = BoundsAt(pos.z);
                    float3 min = (float3)pos + (float3)b.min;
                    float3 max = (float3)pos + (float3)b.max;

                    if (block.Renderer != null && block.Renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly)
                    {
                        shadowOnly++;
                        VisibilityDebugOverlay.Record(min, max, VisibilityCullReason.ShadowOnly, VisibilityCategory.Terrain);
                        continue;
                    }

                    FrustumTestResult res = hasFrustum
                        ? frustumState.Frustum.TestAabb(min, max, margin)
                        : FrustumTestResult.Inside;
                    if (res == FrustumTestResult.Outside)
                    {
                        rejected++;
                        VisibilityDebugOverlay.Record(min, max, VisibilityCullReason.FrustumCulled, VisibilityCategory.Terrain);
                    }
                    else
                    {
                        visible++;
                        VisibilityDebugOverlay.Record(min, max,
                            res == FrustumTestResult.Intersecting ? VisibilityCullReason.Intersecting : VisibilityCullReason.Visible,
                            VisibilityCategory.Terrain);
                    }
                }

                CandidateBlocks = candidates;
                VisibleBlocks = visible;
                ShadowOnlyBlocks = shadowOnly;
                FrustumRejectedBlocks = rejected;

                if (VisibilityDiagnostics.Enabled)
                {
                    VisibilityDiagnostics.Current.CandidateTerrainBlocks = candidates;
                    VisibilityDiagnostics.Current.VisibleTerrainBlocks = visible;
                    VisibilityDiagnostics.Current.ShadowOnlyTerrainBlocks = shadowOnly;
                    VisibilityDiagnostics.Current.FrustumRejectedTerrainBlocks = rejected;
                }
            }

            public void OnChunkDirty(long chunkKey) { }

            private long BlockCenter(MeshTarget block) =>
                MapGenerator.BlockCenterChunk(center, block.Bx, block.Bz);

            private static Vector3 BlockOffset(MeshTarget block) =>
                new(block.Bx * BlockWorld, 0f, block.Bz * BlockWorld);

            private Vector3 BlockPosition(MeshTarget block) =>
                MapGenerator.WindowOriginWorld(center) + BlockOffset(block);

            private JobHandle Schedule(MeshTarget target, in HeightWindow window, Bounds bounds, out Mesh.MeshDataArray data)
            {
                MeshLevel level = target.Level;

                data = Mesh.AllocateWritableMeshData(1);
                Mesh.MeshData meshData = data[0];

                meshData.SetVertexBufferParams(level.VertexCount, TerrainVertexLayout.Attributes);
                meshData.SetIndexBufferParams(level.IndexCount, IndexFormat.UInt16);
                meshData.GetIndexData<ushort>().CopyFrom(level.Indices);
                meshData.subMeshCount = 1;
                meshData.SetSubMesh(0, new SubMeshDescriptor(0, level.IndexCount)
                {
                    bounds = bounds,
                    firstVertex = 0,
                    vertexCount = level.VertexCount
                }, UpdateFlags);

                JobHandle handle = new TerrainVertexJob
                {
                    Heights = window,
                    Step = level.Step,
                    Verts = level.Verts,
                    CellSize = MapGenerator.TerrainScale,
                    SkirtDepth = level.SkirtDepth,
                    Vertices = meshData.GetVertexData<TerrainVertex>()
                }.ScheduleParallel(level.Verts + 4, RowBatch, default);

                JobHandle.ScheduleBatchedJobs();
                return handle;
            }

            private void Apply(MeshTarget target, Mesh.MeshDataArray data, Vector3 position)
            {
                Mesh.ApplyAndDisposeWritableMeshData(data, target.Mesh, UpdateFlags);
                target.Mesh.bounds = BoundsAt(position.z);
                target.Transform.position = position;
            }

            public void Dispose()
            {
                for (int i = 0; i < levels.Length; i++)
                {
                    if (levels[i] != null && levels[i].Indices.IsCreated)
                        levels[i].Indices.Dispose();
                }

                if (handles.IsCreated) handles.Dispose();
            }
        }
    }
}
