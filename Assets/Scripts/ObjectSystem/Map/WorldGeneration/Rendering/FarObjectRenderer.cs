using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.ObjectControl;
using TheRavine.ViewControl;

namespace TheRavine.Generator.EndlessGenerators
{
    public sealed partial class FarObjectRenderer : IEndless, IViewDirectional, ISunCaster
    {
        private const int RingStride = ObjectInfo.MaxVisibleRings + 1;
        private const int BillboardSlot = int.MinValue;
        private const int CullThreads = 64;
        private const string CullShaderResource = "Rendering/FarCull";

        private const uint ClusterCulled = 0u;
        private const uint ClusterIntersecting = 1u;
        private const uint ClusterInside = 2u;
        private const uint ClusterShadowOnly = 3u;

        private static readonly int InstancesId = Shader.PropertyToID("_FarInstances");
        private static readonly int InstanceOffsetId = Shader.PropertyToID("_InstanceOffset");
        private static readonly int BillboardBoxId = Shader.PropertyToID("_BillboardBox");
        private static readonly int BillboardCenterXId = Shader.PropertyToID("_BillboardCenterX");
        private static readonly int BillboardCellId = Shader.PropertyToID("_BillboardCell");

        private static readonly int SourceInstancesId = Shader.PropertyToID("_SourceInstances");
        private static readonly int InstanceBatchIdsId = Shader.PropertyToID("_InstanceBatchIds");
        private static readonly int InstanceClusterIdsId = Shader.PropertyToID("_InstanceClusterIds");
        private static readonly int ClusterStatesId = Shader.PropertyToID("_ClusterStates");
        private static readonly int BatchMetaId = Shader.PropertyToID("_BatchMeta");
        private static readonly int CommandBatchIdsId = Shader.PropertyToID("_CommandBatchIds");
        private static readonly int VisibleInstancesId = Shader.PropertyToID("_VisibleInstances");
        private static readonly int BatchCountsId = Shader.PropertyToID("_BatchCounts");
        private static readonly int IndirectArgsId = Shader.PropertyToID("_IndirectArgs");
        private static readonly int TotalInstancesId = Shader.PropertyToID("_TotalInstances");
        private static readonly int BatchCountId = Shader.PropertyToID("_BatchCount");
        private static readonly int CommandCountId = Shader.PropertyToID("_CommandCount");
        private static readonly int CullPlanesId = Shader.PropertyToID("_CullPlanes");
        private static readonly int CamPosId = Shader.PropertyToID("_CamPos");
        private static readonly int PixelsPerMeterId = Shader.PropertyToID("_PixelsPerMeter");
        private static readonly int CamForwardId = Shader.PropertyToID("_CamForward");
        private static readonly int NearClipId = Shader.PropertyToID("_NearClip");
        private static readonly int IsOrthoId = Shader.PropertyToID("_IsOrtho");
        private static readonly int ProjHysteresisId = Shader.PropertyToID("_ProjHysteresis");

        private struct ChunkSource
        {
            [NativeDisableUnsafePtrRestriction] public unsafe ObjectInstInfo* Objects;
            public int Count;
            public int Ring;
            public int ClusterIndex;
            public bool ShadowOnly;
        }

        private struct TypeInfo
        {
            public int BatchBase;
            public int VariantCount;
            public int SlotsPerVariant;
            public int Stride;
            public float3 LocalMin;
            public float3 LocalMax;
            public float3 LocalCenter;
            public float BoundingRadius;
            public float ProjectedSize;
            public VisibilityCategory Category;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BatchCullMeta
        {
            public float4 Sphere;
            public float ProjectedSize;
            public float MinPixels;
            public uint DstOffset;
            public uint MaxCount;
        }

        private sealed class Command
        {
            public Mesh Mesh;
            public int Batch;
            public int PassKind;
            public bool IsShadowCompanion;
            public RenderParams Params;
            public RenderParams ShadowParams;
            public MaterialPropertyBlock VisualProps;
            public MaterialPropertyBlock ShadowProps;
            public uint IndexStart;
            public uint IndexCount;
            public int BaseVertex;
            public int VertexEstimate;
            public int GpuCommandIndex;
            public int ShadowCommandIndex;
        }

        private sealed class CachedChunk
        {
            public long Key;
            public bool Active;
            public ChunkData Owner;
            public int Version = -1;
            public float Margin;
            public byte DetailLevel = ChunkData.NotGenerated;
            public int Ring;
            public int BlockIndex;
            public bool ShadowOnly;
            public bool HasObjects;
            public bool WasProjCulled;
            public bool LastVisible;
            public float3 Min;
            public float3 Max;
            public float MaxObjectSize;
            public VisibilityCategory DominantCategory;
            public int CandidateCount;
        }

        private readonly MapGenerator generator;
        private readonly ChunkGenerationSettings settings;
        private readonly Command[] commands;
        private readonly MaterialPropertyBlock[] batchProps;
        private readonly MaterialPropertyBlock[] shadowBatchProps;
        private readonly int batchCount;
        private readonly int capacity;
        private readonly Mesh billboardQuad;
        private readonly int visualCommandCount;
        private readonly int shadowCommandCount;
        private readonly int[] commandBatchIds;

        private NativeArray<int> denseById;
        private NativeArray<TypeInfo> types;
        private NativeArray<int> slots;
        private NativeArray<int> counts;
        private NativeArray<int> offsets;
        private NativeArray<int> cursors;
        private NativeArray<float4> instances;
        private NativeArray<uint> unusedBatchId, unusedClusterId;
        private NativeArray<uint> instanceBatchIds;
        private NativeArray<uint> instanceClusterIds;
        private NativeArray<uint> clusterStates;
        private NativeArray<BatchCullMeta> batchMeta;
        private NativeArray<ChunkSource> sources;
        private NativeArray<ChunkSource> filteredSources;
        private NativeReference<int> total;
        private NativeArray<GraphicsBuffer.IndirectDrawIndexedArgs> args;
        private NativeArray<GraphicsBuffer.IndirectDrawIndexedArgs> gpuArgs;
        private NativeArray<GraphicsBuffer.IndirectDrawIndexedArgs> shadowArgs;

        private GraphicsBuffer instanceBuffer;
        private GraphicsBuffer commandBuffer;
        private GraphicsBuffer visibleInstanceBuffer;
        private GraphicsBuffer instanceBatchBuffer;
        private GraphicsBuffer instanceClusterBuffer;
        private GraphicsBuffer clusterStateBuffer;
        private GraphicsBuffer batchMetaBuffer;
        private GraphicsBuffer batchCountBuffer;
        private GraphicsBuffer commandBatchBuffer;
        private GraphicsBuffer gpuCommandBuffer;
        private GraphicsBuffer gpuCommandWords;
        private GraphicsBuffer shadowCommandBuffer;

        private ComputeShader cullShader;
        private int kernelClearArgs = -1;
        private int kernelCullInstances = -1;
        private int kernelCommitArgs = -1;
        private bool gpuResourcesReady;
        private bool cullShaderMissing;
        private bool lastGpuMode;
        private bool batchMetaDirty = true;

        private readonly Dictionary<long, CachedChunk> chunkCache = new();
        private readonly Stack<CachedChunk> chunkPool = new();
        private readonly List<CachedChunk> activeClusters = new();
        private readonly List<long> staleKeys = new();
        private readonly Vector4[] planeVectors = new Vector4[6];

        private long center;
        private ViewSector sector;
        private SunReach sunReach;
        private readonly ViewBlock[] wanted;
        private readonly float3[] blockMin;
        private readonly float3[] blockMax;
        private readonly bool[] blockHasData;
        private bool hasCenter;
        private bool dirty;
        private bool contentChanged;
        private bool cpuVisibilityDirty;
        private static readonly Unity.Profiling.ProfilerMarker FarBuildMarker = new("Spatial.FarBuild");
        private int framesSinceBuild;
        private int lastBlockCount;
        private bool waitingForChunks;
        private bool overBudget;
        private int meshFallbacks;
        private int lastUploadedInstances;
        private int lastCandidateInstances;
        private int lastShadowCastingInstances;
        private int lastShadowOnlyInstances;
        private int lastCpuVisibleClusters;
        private int lastProjectedRejected;
        private int lastFrustumRejected;
        private int lastOccluded;
        private int lastIntersecting;
        private int lastUncertain;
        private int seenVisRevision = -1;
        private int seenCameraRevision = -1;
        private int seenHorizonRevision = -1;
        private Camera cachedCamera;
        private GlobalSettingsController cachedSettings;
        private CameraFrustumState frustumState;
        private Bounds uploadedBounds;
        private Bounds uploadedVisualBounds;
        private Bounds uploadedShadowBounds;
        private bool hasVisibleGpuClusters;

        public FarObjectRenderer(MapGenerator generator, ObjectSystem objectSystem, ChunkGenerationSettings settings)
        {
            this.generator = generator;
            this.settings = settings;
            sector = generator.Sector;
            sunReach = generator.SunReach;

            ObjectInfoRegistry registry = objectSystem.infoRegistry;
            int typeCount = registry.Count;
            int rings = math.min(generator.LodRingCount, ObjectInfo.MaxVisibleRings);

            int wedgeBlocks = rings > 0 ? ViewWedge.MaxBlocks(rings) : 0;
            int firBlocks = 2;
            for (int r = 1; r <= rings; r++) firBlocks += 2 * r + 1;
            int casterRings = math.min(rings, (int)math.ceil(settings.farShadowDistance / SunReach.BlockWorld));
            int drawnBlocks = math.max(wedgeBlocks, firBlocks) + SunReach.BlocksInRings(casterRings);
            long scaledCapacity = (long)settings.farMaxInstances * drawnBlocks / firBlocks;
            capacity = (int)System.Math.Min(System.Math.Max(1L, scaledCapacity), int.MaxValue / 16);

            denseById = new NativeArray<int>(math.max(registry.IdCapacity, 1), Allocator.Persistent);
            for (int id = 0; id < denseById.Length; id++)
                denseById[id] = registry.DenseIndexOf(id);

            types = new NativeArray<TypeInfo>(math.max(typeCount, 1), Allocator.Persistent);
            slots = new NativeArray<int>(math.max(typeCount, 1) * RingStride, Allocator.Persistent);
            for (int i = 0; i < slots.Length; i++) slots[i] = -1;

            billboardQuad = CreateQuad();

            var commandList = new List<Command>();
            var propList = new List<MaterialPropertyBlock>();
            var shadowPropList = new List<MaterialPropertyBlock>();
            var slotKeys = new List<int>();
            var slotRings = new List<int>();
            int batch = 0;
            int visCmds = 0;
            int shCmds = 0;

            for (int d = 0; d < typeCount; d++)
            {
                ObjectInfo info = registry.GetDense(d);
                ObjectLodSet set = info.LodSet;
                int visible = math.min(info.VisibleRings, rings);
                if (set == null || info.FarMode == FarMode.Hidden || visible <= 0 || set.VariantCount <= 0) continue;

                slotKeys.Clear();
                slotRings.Clear();

                for (int r = 1; r <= visible; r++)
                {
                    bool billboard = info.FarMode == FarMode.MeshThenBillboard && set.UsesBillboard(r);
                    int key = billboard ? BillboardSlot : set.GetMeshLod(0, r);
                    int slot = slotKeys.IndexOf(key);
                    if (slot < 0)
                    {
                        slot = slotKeys.Count;
                        slotKeys.Add(key);
                        slotRings.Add(r);
                    }
                    slots[d * RingStride + r] = slot;
                }

                ComputeTypeBounds(info, set, slotKeys, slotRings, out float3 localMin, out float3 localMax, out float maxDim);
                float3 localCenter = 0.5f * (localMin + localMax);
                float boundingRadius = math.length(0.5f * (localMax - localMin));
                VisibilityCategory category = ClassifyCategory(info);

                int stride = info.CastShadowsFar ? FarBatchMath.CasterStride : 1;

                types[d] = new TypeInfo
                {
                    BatchBase = batch,
                    VariantCount = set.VariantCount,
                    SlotsPerVariant = slotKeys.Count,
                    Stride = stride,
                    LocalMin = localMin,
                    LocalMax = localMax,
                    LocalCenter = localCenter,
                    BoundingRadius = math.max(boundingRadius, 0.5f),
                    ProjectedSize = math.max(maxDim, 0.5f),
                    Category = category
                };

                for (int v = 0; v < set.VariantCount; v++)
                {
                    for (int s = 0; s < slotKeys.Count; s++)
                    {
                        int ring = slotRings[s];
                        bool canBillboard = info.FarMode == FarMode.MeshThenBillboard && ValidBillboard(set, v);
                        bool billboard = slotKeys[s] == BillboardSlot && canBillboard;
                        Mesh mesh = set.GetMesh(v, ring);
                        int lod = set.GetMeshLod(v, ring);
                        if (!billboard && !CompleteMesh(set, mesh, v, ring, lod))
                        {
                            if (canBillboard)
                            {
                                billboard = true;
                                meshFallbacks++;
                            }
                            else if (mesh != null && mesh.lodCount > 1)
                            {
                                for (int candidate = math.min(lod - 1, mesh.lodCount - 1); candidate >= 0; candidate--)
                                {
                                    if (!CompleteMesh(set, mesh, v, ring, candidate)) continue;
                                    lod = candidate;
                                    meshFallbacks++;
                                    break;
                                }
                            }
                        }

                        for (int pass = 0; pass < stride; pass++, batch++)
                        {
                            ShadowCastingMode shadows = !info.CastShadowsFar ? ShadowCastingMode.Off : pass switch
                            {
                                0 => ShadowCastingMode.On,
                                FarBatchMath.ShadowOnlyPass => ShadowCastingMode.ShadowsOnly,
                                _ => ShadowCastingMode.Off
                            };
                            var props = new MaterialPropertyBlock();
                            var shadowProps = new MaterialPropertyBlock();
                            propList.Add(props);
                            shadowPropList.Add(shadowProps);

                            if (billboard)
                            {
                                Vector4 bbBox = set.GetBillboardBox(v);
                                float bbCenterX = set.GetBillboardCenterX(v);
                                float bbCell = set.GetBillboardCell(v);
                                props.SetVector(BillboardBoxId, bbBox);
                                props.SetFloat(BillboardCenterXId, bbCenterX);
                                props.SetFloat(BillboardCellId, bbCell);
                                shadowProps.SetVector(BillboardBoxId, bbBox);
                                shadowProps.SetFloat(BillboardCenterXId, bbCenterX);
                                shadowProps.SetFloat(BillboardCellId, bbCell);

                                commandList.Add(new Command
                                {
                                    Mesh = billboardQuad,
                                    Batch = batch,
                                    PassKind = pass,
                                    IsShadowCompanion = info.CastShadowsFar && pass == 0,
                                    Params = CreateParams(set.BillboardMaterial, props, shadows),
                                    ShadowParams = CreateParams(set.BillboardMaterial, shadowProps, ShadowCastingMode.ShadowsOnly),
                                    VisualProps = props,
                                    ShadowProps = shadowProps,
                                    IndexStart = billboardQuad.GetIndexStart(0),
                                    IndexCount = billboardQuad.GetIndexCount(0),
                                    BaseVertex = (int)billboardQuad.GetBaseVertex(0),
                                    VertexEstimate = 4,
                                    GpuCommandIndex = pass == FarBatchMath.ShadowOnlyPass ? -1 : visCmds++,
                                    ShadowCommandIndex = info.CastShadowsFar && (pass == 0 || pass == FarBatchMath.ShadowOnlyPass) ? shCmds++ : -1
                                });
                                continue;
                            }

                            if (mesh == null) continue;

                            int vertEst = mesh.vertexCount;
                            for (int sub = 0; sub < set.SubmeshCount && sub < mesh.subMeshCount; sub++)
                            {
                                Material material = set.GetMaterial(ring, sub);
                                if (!Supported(material) || !FarBatchMath.TryMeshRange(set, mesh, v, lod, sub,
                                    out uint start, out uint count)) continue;
                                commandList.Add(new Command
                                {
                                    Mesh = mesh,
                                    Batch = batch,
                                    PassKind = pass,
                                    IsShadowCompanion = info.CastShadowsFar && pass == 0,
                                    Params = CreateParams(material, props, shadows),
                                    ShadowParams = CreateParams(material, shadowProps, ShadowCastingMode.ShadowsOnly),
                                    VisualProps = props,
                                    ShadowProps = shadowProps,
                                    IndexStart = start,
                                    IndexCount = count,
                                    BaseVertex = (int)mesh.GetBaseVertex(sub),
                                    VertexEstimate = vertEst,
                                    GpuCommandIndex = pass == FarBatchMath.ShadowOnlyPass ? -1 : visCmds++,
                                    ShadowCommandIndex = info.CastShadowsFar && (pass == 0 || pass == FarBatchMath.ShadowOnlyPass) ? shCmds++ : -1
                                });
                            }
                        }
                    }
                }
            }

            batchCount = batch;
            commands = commandList.ToArray();
            batchProps = propList.ToArray();
            shadowBatchProps = shadowPropList.ToArray();
            visualCommandCount = visCmds;
            shadowCommandCount = shCmds;
            commandBatchIds = new int[math.max(visualCommandCount, 1)];

            counts = new NativeArray<int>(math.max(batchCount, 1), Allocator.Persistent);
            offsets = new NativeArray<int>(math.max(batchCount, 1), Allocator.Persistent);
            cursors = new NativeArray<int>(math.max(batchCount, 1), Allocator.Persistent);
            // Job safety validation requires created containers even when WriteIds is zero.
            unusedBatchId = new NativeArray<uint>(1, Allocator.Persistent);
            unusedClusterId = new NativeArray<uint>(1, Allocator.Persistent);
            instances = new NativeArray<float4>(capacity, Allocator.Persistent);
            batchMeta = new NativeArray<BatchCullMeta>(math.max(batchCount, 1), Allocator.Persistent);
            total = new NativeReference<int>(0, Allocator.Persistent);

            int maxBlocks = math.max(SunReach.BlocksInRings(rings), 1);
            wanted = new ViewBlock[maxBlocks];
            blockMin = new float3[maxBlocks];
            blockMax = new float3[maxBlocks];
            blockHasData = new bool[maxBlocks];
            int sourceCapacity = maxBlocks * MapGenerator.WindowSide * MapGenerator.WindowSide;
            sources = new NativeArray<ChunkSource>(math.max(sourceCapacity, 1), Allocator.Persistent);
            filteredSources = new NativeArray<ChunkSource>(math.max(sourceCapacity, 1), Allocator.Persistent);
            clusterStates = new NativeArray<uint>(math.max(sourceCapacity, 1), Allocator.Persistent);

            args = new NativeArray<GraphicsBuffer.IndirectDrawIndexedArgs>(math.max(commands.Length, 1), Allocator.Persistent);
            gpuArgs = new NativeArray<GraphicsBuffer.IndirectDrawIndexedArgs>(math.max(visualCommandCount, 1), Allocator.Persistent);
            shadowArgs = new NativeArray<GraphicsBuffer.IndirectDrawIndexedArgs>(math.max(shadowCommandCount, 1), Allocator.Persistent);

            for (int i = 0; i < commands.Length; i++)
            {
                Command c = commands[i];
                var init = new GraphicsBuffer.IndirectDrawIndexedArgs
                {
                    indexCountPerInstance = c.IndexCount,
                    startIndex = c.IndexStart,
                    baseVertexIndex = (uint)c.BaseVertex
                };
                args[i] = init;
                if (c.GpuCommandIndex >= 0)
                {
                    gpuArgs[c.GpuCommandIndex] = init;
                    commandBatchIds[c.GpuCommandIndex] = c.Batch;
                }
                if (c.ShadowCommandIndex >= 0)
                    shadowArgs[c.ShadowCommandIndex] = init;
            }

            instanceBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(float) * 4);
            commandBuffer = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, args.Length, GraphicsBuffer.IndirectDrawIndexedArgs.size);
            commandBuffer.SetData(args);
            Shader.SetGlobalBuffer(InstancesId, instanceBuffer);

            BindBufferToProps(instanceBuffer);
        }

        private static VisibilityCategory ClassifyCategory(ObjectInfo info)
        {
            if (info.Levels > 1 || info.CollisionKind == CollisionKind.Box) return VisibilityCategory.Building;
            if (info.WoodKind != WoodKind.None) return VisibilityCategory.Foliage;
            if (info.StoneSize > 0f) return VisibilityCategory.Rock;
            return VisibilityCategory.DistantObject;
        }

        private static bool Supported(Material material) =>
            material != null && material.shader != null && material.shader.isSupported && material.passCount > 0;

        private static bool ValidBillboard(ObjectLodSet set, int variant)
        {
            Vector4 box = set.GetBillboardBox(variant);
            return Supported(set.BillboardMaterial) && box.x > 0f && box.y > 0f;
        }

        private static bool CompleteMesh(ObjectLodSet set, Mesh mesh, int variant, int ring, int lod)
        {
            if (mesh == null || mesh.subMeshCount < set.SubmeshCount) return false;
            for (int sub = 0; sub < set.SubmeshCount; sub++)
                if (!Supported(set.GetMaterial(ring, sub)) ||
                    !FarBatchMath.TryMeshRange(set, mesh, variant, lod, sub, out _, out _)) return false;
            return true;
        }

        private static void ComputeTypeBounds(ObjectInfo info, ObjectLodSet set, List<int> slotKeys, List<int> slotRings,
            out float3 localMin, out float3 localMax, out float maxDim)
        {
            float3 min = new(float.PositiveInfinity);
            float3 max = new(float.NegativeInfinity);
            bool any = false;

            for (int v = 0; v < set.VariantCount; v++)
            {
                for (int s = 0; s < slotKeys.Count; s++)
                {
                    if (info.FarMode == FarMode.MeshThenBillboard && ValidBillboard(set, v))
                    {
                        Vector4 box = set.GetBillboardBox(v);
                        float cx = set.GetBillboardCenterX(v);
                        float half = 0.5f * math.length(new float2(box.x, box.y));
                        float3 bbCenter = new(cx, box.z, box.w);
                        min = math.min(min, bbCenter - new float3(half, math.abs(box.y) * 0.5f, half));
                        max = math.max(max, bbCenter + new float3(half, math.abs(box.y) * 0.5f, half));
                        any = true;
                    }
                    Mesh mesh = set.GetMesh(v, slotRings[s]);
                    if (mesh == null) continue;
                    Bounds b = mesh.bounds;
                    min = math.min(min, (float3)b.min);
                    max = math.max(max, (float3)b.max);
                    any = true;
                }
            }

            if (!any)
            {
                min = new float3(-1f, 0f, -1f);
                max = new float3(1f, 4f, 1f);
            }

            float minHeight = info.Levels > 1 ? info.Levels : 0f;
            if (max.y < minHeight) max.y = minHeight;

            localMin = min;
            localMax = max;
            float3 size = max - min;
            maxDim = math.max(size.x, math.max(size.y, size.z));
        }

        private void RefreshBatchMetaThresholds(in VisibilityConfig cfg, bool projEnabled)
        {
            float pad = cfg.BoundsMargin + cfg.AnimationMargin;
            for (int d = 0; d < types.Length; d++)
            {
                TypeInfo t = types[d];
                if (t.VariantCount <= 0 || t.SlotsPerVariant <= 0) continue;
                float minPx = projEnabled ? cfg.MinPixelsFor(t.Category) : 0f;
                for (int v = 0; v < t.VariantCount; v++)
                for (int s = 0; s < t.SlotsPerVariant; s++)
                for (int pass = 0; pass < t.Stride; pass++)
                {
                    int b = t.BatchBase + (v * t.SlotsPerVariant + s) * t.Stride + pass;
                    if ((uint)b >= (uint)batchMeta.Length) continue;
                    batchMeta[b] = new BatchCullMeta
                    {
                        Sphere = new float4(t.LocalCenter, t.BoundingRadius + pad),
                        ProjectedSize = t.ProjectedSize,
                        MinPixels = pass == FarBatchMath.ShadowOnlyPass ? 0f : minPx,
                        DstOffset = (uint)offsets[b],
                        MaxCount = (uint)counts[b]
                    };
                }
            }
            batchMetaDirty = false;
        }

        private void BindBufferToProps(GraphicsBuffer visualBuf)
        {
            for (int b = 0; b < batchProps.Length; b++)
            {
                batchProps[b].SetBuffer(InstancesId, visualBuf);
                shadowBatchProps[b].SetBuffer(InstancesId, instanceBuffer);
            }
        }

        private bool EnsureGpuResources()
        {
            if (gpuResourcesReady) return true;
            if (cullShaderMissing || !GraphicsDeviceAvailability.CanCompute ||
                GraphicsBuffer.IndirectDrawIndexedArgs.size != 5 * sizeof(uint)) return false;

            // Unity can expose platform-specific command layouts. Check the word the kernel writes.
            var probe = gpuArgs[0];
            probe.instanceCount = uint.MaxValue;
            gpuArgs[0] = probe;
            bool countAtWordOne = gpuArgs.Reinterpret<uint>(GraphicsBuffer.IndirectDrawIndexedArgs.size)[1] == uint.MaxValue;
            probe.instanceCount = 0;
            gpuArgs[0] = probe;
            if (!countAtWordOne) return false;

            if (cullShader == null)
            {
                cullShader = Resources.Load<ComputeShader>(CullShaderResource);
                if (cullShader == null)
                {
                    cullShaderMissing = true;
                    return false;
                }
                if (!cullShader.HasKernel("ClearArgs") || !cullShader.HasKernel("CullInstances") ||
                    !cullShader.HasKernel("CommitArgs"))
                {
                    cullShaderMissing = true;
                    return false;
                }
                kernelClearArgs = cullShader.FindKernel("ClearArgs");
                kernelCullInstances = cullShader.FindKernel("CullInstances");
                kernelCommitArgs = cullShader.FindKernel("CommitArgs");
                if (kernelClearArgs < 0 || kernelCullInstances < 0 || kernelCommitArgs < 0 ||
                    !cullShader.IsSupported(kernelClearArgs) || !cullShader.IsSupported(kernelCullInstances) ||
                    !cullShader.IsSupported(kernelCommitArgs))
                {
                    cullShaderMissing = true;
                    return false;
                }
            }

            if (!instanceBatchIds.IsCreated)
                instanceBatchIds = new NativeArray<uint>(capacity, Allocator.Persistent);
            if (!instanceClusterIds.IsCreated)
                instanceClusterIds = new NativeArray<uint>(capacity, Allocator.Persistent);

            visibleInstanceBuffer ??= new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(float) * 4);
            instanceBatchBuffer ??= new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(uint));
            instanceClusterBuffer ??= new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(uint));
            clusterStateBuffer ??= new GraphicsBuffer(GraphicsBuffer.Target.Structured, clusterStates.Length, sizeof(uint));
            batchMetaBuffer ??= new GraphicsBuffer(GraphicsBuffer.Target.Structured, math.max(batchCount, 1), Marshal.SizeOf<BatchCullMeta>());
            batchCountBuffer ??= new GraphicsBuffer(GraphicsBuffer.Target.Structured, math.max(batchCount, 1), sizeof(uint));
            commandBatchBuffer ??= new GraphicsBuffer(GraphicsBuffer.Target.Structured, math.max(visualCommandCount, 1), sizeof(uint));
            commandBatchBuffer.SetData(commandBatchIds);

            gpuCommandBuffer ??= new GraphicsBuffer(
                GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.CopyDestination,
                math.max(visualCommandCount, 1),
                GraphicsBuffer.IndirectDrawIndexedArgs.size);
            // Never bind the indirect draw buffer as a structured UAV. Only the count word
            // in each five-word indexed command may change during compaction.
            gpuCommandWords ??= new GraphicsBuffer(GraphicsBuffer.Target.Raw | GraphicsBuffer.Target.CopySource,
                gpuArgs.Length * 5, sizeof(uint));
            gpuCommandWords.SetData(gpuArgs.Reinterpret<uint>(GraphicsBuffer.IndirectDrawIndexedArgs.size));

            shadowCommandBuffer ??= new GraphicsBuffer(
                GraphicsBuffer.Target.IndirectArguments,
                math.max(shadowCommandCount, 1),
                GraphicsBuffer.IndirectDrawIndexedArgs.size);
            shadowCommandBuffer.SetData(shadowArgs);

            batchMetaDirty = true;
            gpuResourcesReady = true;
            return true;
        }

        private void ReleaseGpuResources()
        {
            visibleInstanceBuffer?.Release();
            instanceBatchBuffer?.Release();
            instanceClusterBuffer?.Release();
            clusterStateBuffer?.Release();
            batchMetaBuffer?.Release();
            batchCountBuffer?.Release();
            commandBatchBuffer?.Release();
            gpuCommandBuffer?.Release();
            gpuCommandWords?.Release();
            shadowCommandBuffer?.Release();
            visibleInstanceBuffer = null;
            instanceBatchBuffer = null;
            instanceClusterBuffer = null;
            clusterStateBuffer = null;
            batchMetaBuffer = null;
            batchCountBuffer = null;
            commandBatchBuffer = null;
            gpuCommandBuffer = null;
            gpuCommandWords = null;
            shadowCommandBuffer = null;

            if (instanceBatchIds.IsCreated) instanceBatchIds.Dispose();
            if (instanceClusterIds.IsCreated) instanceClusterIds.Dispose();
            gpuResourcesReady = false;
        }

        private static RenderParams CreateParams(Material material, MaterialPropertyBlock props, ShadowCastingMode shadows) =>
            new(material)
            {
                matProps = props,
                shadowCastingMode = shadows,
                receiveShadows = true
            };

        private static Mesh CreateQuad()
        {
            var mesh = new Mesh { name = "FarBillboardQuad" };
            mesh.SetVertices(new[]
            {
                new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f),
                new Vector3(0f, 1f, 0f), new Vector3(1f, 1f, 0f)
            });
            mesh.SetIndices(new[] { 0, 2, 1, 1, 2, 3 }, MeshTopology.Triangles, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
            return mesh;
        }

        public void UpdateChunk(long newCenter)
        {
            center = newCenter;
            hasCenter = true;
            dirty = true;
            cpuVisibilityDirty = true;
        }

        public void SetSector(ViewSector newSector)
        {
            if (newSector == sector) return;
            sector = newSector;
            dirty = true;
            cpuVisibilityDirty = true;
        }

        public void SetSunReach(SunReach reach)
        {
            sunReach = reach;
            dirty = true;
            cpuVisibilityDirty = true;
        }

        public void OnChunkDirty(long chunkKey)
        {
            if (chunkCache.TryGetValue(chunkKey, out CachedChunk cached))
            {
                if (generator.TryGetChunk(chunkKey, out ChunkData data) && cached.Owner == data &&
                    cached.Version == data.SceneryVersion && cached.DetailLevel == data.DetailLevel) return;
                cached.Version = -1;
            }

            if (generator.ViewRingOfChunk(chunkKey) > 0 || generator.CastsIntoView(chunkKey))
                contentChanged = true;
        }

#if UNITY_EDITOR
        internal bool CaptureReady => (capture == null || capture.DrawFrame == Time.frameCount) &&
            (batchCount == 0 || (hasCenter && !dirty && !waitingForChunks));
#endif

        public void Tick(long deadline)
        {
#if UNITY_EDITOR
            if (capture != null) TickCapture();
#endif
            if (!hasCenter || batchCount == 0) return;

            int frame = Time.frameCount;
            bool diag = VisibilityDiagnostics.Enabled;
            bool debugVis = VisibilityDebugOverlay.IsEnabled;
            if (diag) VisibilityDiagnostics.EnsureFrame(frame);
            if (debugVis) VisibilityDebugOverlay.BeginFrame(frame);

            long prepStart = diag ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;

            ref readonly var eff = ref VisibilityRuntime.Effective;
            ref readonly var cfg = ref VisibilityRuntime.Config;

            if (seenVisRevision != VisibilityRuntime.Revision)
            {
                seenVisRevision = VisibilityRuntime.Revision;
                batchMetaDirty = true;
                dirty = true;
                cpuVisibilityDirty = true;
            }

            bool wantGpu = eff.GpuInstanceCulling && visualCommandCount > 0;
            bool useGpu = lastGpuMode;

            Camera main = Camera.main;
            bool cameraChanged = !ReferenceEquals(cachedCamera, main);
            if (cameraChanged)
            {
                cachedCamera = main;
                for (int i = 0; i < activeClusters.Count; i++) activeClusters[i].WasProjCulled = false;
            }
            float renderScale = 1f;
            if (cachedSettings == null) ServiceLocator.Services.TryGet(out cachedSettings);
            if (cachedSettings != null && cachedSettings.Graphics != null)
                renderScale = cachedSettings.Graphics.Current;

            bool camChanged = frustumState.Update(cachedCamera, renderScale);
            int horizonRevision = eff.TerrainHorizonOcclusion && cachedCamera != null &&
                generator.TryGetTerrainHorizon(cachedCamera, out var currentHorizon) ? currentHorizon.Revision : -1;
            if (cameraChanged || camChanged || frustumState.Revision != seenCameraRevision || horizonRevision != seenHorizonRevision)
            {
                seenCameraRevision = frustumState.Revision;
                seenHorizonRevision = horizonRevision;
                cpuVisibilityDirty = true;
            }

            framesSinceBuild++;
            if ((contentChanged && framesSinceBuild >= settings.farContentRebuildIntervalFrames) ||
                (waitingForChunks && framesSinceBuild >= settings.farRebuildIntervalFrames))
                dirty = true;

            using (VisibilityDiagnostics.FarCullMarker.Auto())
            {
                // Raw NativeList pointers are valid only for this synchronous collection and job.
                // A camera-only CPU rebuild also refreshes the source snapshot.
                if (dirty || (!useGpu && (eff.SpatialGrouping || overBudget) && cpuVisibilityDirty))
                {
                    using var profileFarBuild = FarBuildMarker.Auto();
                    waitingForChunks = CollectSources(out int sourceCount, out int blockCount) > 0;
                    framesSinceBuild = 0;
                    dirty = contentChanged = false;

                    long candidates = 0;
                    for (int i = 0; i < activeClusters.Count; i++)
                        candidates += activeClusters[i].CandidateCount;
                    overBudget = candidates > capacity;
                    useGpu = wantGpu && !overBudget && EnsureGpuResources();
                    if (useGpu != lastGpuMode)
                    {
                        lastGpuMode = useGpu;
                        UpdateCommandShadowModes(useGpu);
                        BindBufferToProps(useGpu ? visibleInstanceBuffer : instanceBuffer);
                    }
                    if (!wantGpu && gpuResourcesReady) ReleaseGpuResources();

                    if (useGpu)
                    {
                        RebuildGpuSource(sourceCount, in cfg, eff.ProjectedSizeCulling);
                        EvaluateClustersAndDispatchGpu(blockCount, in cfg, in eff);
                    }
                    else if (eff.SpatialGrouping || overBudget)
                        RebuildSpatialCpu(sourceCount, blockCount, in cfg, in eff);
                    else
                        RebuildBaseline(sourceCount);
                    cpuVisibilityDirty = false;
                }
                else if (useGpu && (cpuVisibilityDirty || debugVis))
                {
                    EvaluateClustersAndDispatchGpu(lastBlockCount, in cfg, in eff);
                    cpuVisibilityDirty = false;
                }
                else if (debugVis && activeClusters.Count > 0)
                {
                    RecordDebugEntriesOnly();
                }
            }

            Render(useGpu, diag);

            if (diag)
            {
                double elapsedMs = (System.Diagnostics.Stopwatch.GetTimestamp() - prepStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                ref var stats = ref VisibilityDiagnostics.Current;
                stats.CpuFarPrepMs += elapsedMs;
                stats.MeshFallbacks = meshFallbacks;
                for (int i = 0; i < activeClusters.Count; i++)
                {
                    CachedChunk c = activeClusters[i];
                    if (c.ShadowOnly || (uint)(c.Ring - 1) >= 4u) continue;
                    stats.FarRingCandidates[c.Ring - 1] += c.CandidateCount;
                    if (c.LastVisible || (!useGpu && !eff.SpatialGrouping && !overBudget))
                        stats.FarRingRetained[c.Ring - 1] += c.CandidateCount;
                }
                stats.CandidateClusters += activeClusters.Count;
                stats.VisibleClusters += lastCpuVisibleClusters;
                stats.IntersectingClusters += lastIntersecting;
                stats.FrustumRejectedClusters += lastFrustumRejected;
                stats.OccludedClusters += lastOccluded;
                stats.ProjectedRejectedClusters += lastProjectedRejected;
                stats.UncertainRetainedClusters += lastUncertain;
                stats.CandidateFarInstances = lastCandidateInstances;
                stats.SubmittedFarInstances = lastUploadedInstances;
                stats.ShadowCastingFarInstances = lastShadowCastingInstances;
                stats.ShadowOnlyFarInstances = lastShadowOnlyInstances;
                stats.FarBufferCapacity = capacity;
                stats.FarBufferUsed = lastUploadedInstances;
                stats.FarGpuCullingActive = useGpu;
                stats.CountsAreEstimated = useGpu;
            }
        }

        private void UpdateCommandShadowModes(bool gpuActive)
        {
            for (int i = 0; i < commands.Length; i++)
            {
                Command c = commands[i];
                if (c.IsShadowCompanion)
                    c.Params.shadowCastingMode = gpuActive ? ShadowCastingMode.Off : ShadowCastingMode.On;
            }
        }

        private int CollectSources(out int sourceCount, out int blockCount)
        {
            int n = 0;
            int missing = 0;
            int rings = math.min(generator.LodRingCount, ObjectInfo.MaxVisibleRings);
            int visible = rings > 0 ? ViewWedge.Collect(sector, rings, wanted) : 0;
            int blocks = VisibilityRuntime.Effective.ShadowPassPreserveOffCamera
                ? sunReach.Append(sector, rings, wanted, visible) : visible;

            staleKeys.Clear();
            activeClusters.Clear();

            ref readonly var cfg = ref VisibilityRuntime.Config;
            float margin = cfg.BoundsMargin + cfg.AnimationMargin;

            for (int i = 0; i < blocks; i++)
            {
                ViewBlock block = wanted[i];
#if UNITY_EDITOR
                if (capture != null && capture.Uploaded && block.Ring <= capture.OuterRing)
                {
                    blockHasData[i] = false;
                    continue;
                }
#endif
                bool shadowOnly = i >= visible;
                float3 bMin = new(float.PositiveInfinity);
                float3 bMax = new(float.NegativeInfinity);
                bool anyInBlock = false;
                CollectBlock(MapGenerator.BlockCenterChunk(center, block.X, block.Z), block.Ring, i, shadowOnly, margin,
                    ref n, ref missing, ref bMin, ref bMax, ref anyInBlock);
                blockMin[i] = bMin;
                blockMax[i] = bMax;
                blockHasData[i] = anyInBlock;
            }

            foreach (var kv in chunkCache)
            {
                if (!kv.Value.Active) staleKeys.Add(kv.Key);
                kv.Value.Active = false;
            }

            for (int i = 0; i < staleKeys.Count; i++)
            {
                long k = staleKeys[i];
                if (chunkCache.TryGetValue(k, out CachedChunk old))
                {
                    chunkCache.Remove(k);
                    old.Owner = null;
                    old.Version = -1;
                    old.DetailLevel = ChunkData.NotGenerated;
                    old.HasObjects = false;
                    old.WasProjCulled = false;
                    chunkPool.Push(old);
                }
            }

            sourceCount = n;
            blockCount = blocks;
            lastBlockCount = blocks;
            return missing;
        }

        private unsafe void CollectBlock(long block, int ring, int blockIndex, bool shadowOnly, float margin,
            ref int n, ref int missing, ref float3 bMin, ref float3 bMax, ref bool anyInBlock)
        {
            for (int gz = 0; gz < MapGenerator.WindowSide; gz++)
            for (int gx = 0; gx < MapGenerator.WindowSide; gx++)
            {
                long key = MapGenerator.WindowChunk(block, gx, gz);
                if (!generator.TryGetChunk(key, out ChunkData cd) || cd.DetailLevel > ring)
                {
                    missing++;
                    continue;
                }

                if (!chunkCache.TryGetValue(key, out CachedChunk cached))
                {
                    cached = chunkPool.Count > 0 ? chunkPool.Pop() : new CachedChunk();
                    cached.Key = key;
                    cached.Version = -1;
                    chunkCache[key] = cached;
                }

                if (cached.Owner != cd || cached.Version != cd.SceneryVersion || cached.DetailLevel != cd.DetailLevel ||
                    cached.Ring != ring || cached.Margin != margin)
                    RebuildChunkCache(cached, cd, ring, margin);

                cached.Active = true;
                if (!cached.HasObjects) continue;
                cached.BlockIndex = blockIndex;
                cached.ShadowOnly = shadowOnly;
                int clusterIdx = activeClusters.Count;
                activeClusters.Add(cached);

                bMin = math.min(bMin, cached.Min);
                bMax = math.max(bMax, cached.Max);
                anyInBlock = true;

                sources[n++] = new ChunkSource
                {
                    Objects = (ObjectInstInfo*)cd.Objects.GetUnsafeReadOnlyPtr(),
                    Count = cd.Objects.Length,
                    Ring = ring,
                    ClusterIndex = clusterIdx,
                    ShadowOnly = shadowOnly
                };
            }
        }

        private void RebuildChunkCache(CachedChunk cached, ChunkData cd, int ring, float margin)
        {
            cached.Owner = cd;
            cached.Margin = margin;
            cached.WasProjCulled = false;
            cached.Version = cd.SceneryVersion;
            cached.DetailLevel = cd.DetailLevel;
            cached.Ring = ring;

            float3 min = new(float.PositiveInfinity);
            float3 max = new(float.NegativeInfinity);
            float maxObjSize = 0f;
            int count = 0;
            VisibilityCategory dominant = VisibilityCategory.DistantObject;
            float bestPriority = -1f;

            var objs = cd.Objects;
            int denseLen = denseById.Length;
            for (int i = 0; i < objs.Length; i++)
            {
                ObjectInstInfo info = objs[i];
                int id = info.PrefabID;
                if ((uint)id >= (uint)denseLen) continue;
                int dense = denseById[id];
                if (dense < 0) continue;
                if (slots[dense * RingStride + ring] < 0) continue;

                TypeInfo t = types[dense];
                float3 p = info.Position;
                min = math.min(min, p + t.LocalMin);
                max = math.max(max, p + t.LocalMax);
                if (t.ProjectedSize > maxObjSize) maxObjSize = t.ProjectedSize;
                float priority = t.Category == VisibilityCategory.Building ? 1000f + t.ProjectedSize : t.ProjectedSize;
                if (priority > bestPriority)
                {
                    bestPriority = priority;
                    dominant = t.Category;
                }
                count++;
            }

            cached.CandidateCount = count;
            cached.HasObjects = count > 0;
            cached.MaxObjectSize = maxObjSize;
            cached.DominantCategory = dominant;
            if (count > 0)
            {
                cached.Min = min - margin;
                cached.Max = max + margin;
            }
            else
            {
                cached.Min = float3.zero;
                cached.Max = float3.zero;
            }
        }

        private Bounds DefaultWorldBounds()
        {
            Vector3 origin = MapGenerator.WindowOriginWorld(center);
            Vector3 mid = origin + new Vector3(MapGenerator.generationSize * 0.5f, 0f, MapGenerator.generationSize * 0.5f);
            float reach = (generator.LodRingCount * MapGenerator.WindowSide + 2) * MapGenerator.chunkSize;
            float2 span = generator.Ravine.ElevationRange(mid.z - reach, mid.z + reach);
            return new Bounds(
                mid + new Vector3(0f, (generator.ReliefHeight + span.x + span.y) * 0.5f, 0f),
                new Vector3(reach * 2f, generator.ReliefHeight * 4f + span.y - span.x, reach * 2f));
        }

        private void RebuildBaseline(int sourceCount)
        {
            Vector3 origin = MapGenerator.WindowOriginWorld(center);
            Vector3 mid = origin + new Vector3(MapGenerator.generationSize * 0.5f, 0f, MapGenerator.generationSize * 0.5f);

            new CollectJob
            {
                ShadowCenter = new float2(mid.x, mid.z),
                ShadowDistanceSq = settings.farShadowDistance * settings.farShadowDistance,
                Sources = sources,
                SourceCount = sourceCount,
                DenseById = denseById,
                Types = types,
                Slots = slots,
                Counts = counts,
                Offsets = offsets,
                Cursors = cursors,
                Instances = instances,
                BatchIds = unusedBatchId,
                ClusterIds = unusedClusterId,
                WriteIds = 0,
                Total = total,
                BatchCount = batchCount
            }.Run();

            int written = total.Value;
            lastUploadedInstances = written;
            lastCandidateInstances = written;
            CountShadowTotals(out lastShadowCastingInstances, out lastShadowOnlyInstances);
            lastCpuVisibleClusters = activeClusters.Count;
            lastIntersecting = 0;
            lastFrustumRejected = 0;
            lastOccluded = 0;
            lastProjectedRejected = 0;
            lastUncertain = 0;

            if (written > 0)
                instanceBuffer.SetData(instances, 0, 0, written);

            for (int b = 0; b < batchCount; b++)
                batchProps[b].SetFloat(InstanceOffsetId, offsets[b]);

            uploadedBounds = DefaultWorldBounds();
            for (int i = 0; i < commands.Length; i++)
            {
                Command c = commands[i];
                c.Params.worldBounds = uploadedBounds;

                var a = args[i];
                a.instanceCount = (uint)counts[c.Batch];
                a.startInstance = 0;
                args[i] = a;
            }

            commandBuffer.SetData(args);
        }

        private void RebuildSpatialCpu(int sourceCount, int blockCount, in VisibilityConfig cfg, in VisibilityEffective eff)
        {
            bool hasFrustum = eff.HierarchicalFrustum && frustumState.Valid;
            TerrainHorizonOcclusion horizon = null;
            bool hasHorizon = eff.TerrainHorizonOcclusion && cachedCamera != null && generator.TryGetTerrainHorizon(cachedCamera, out horizon);
            float ppm = frustumState.Valid
                ? ProjectedSizeMath.PixelsPerMeterAtUnitDepth(frustumState.IsOrthographic, frustumState.FovDegrees, frustumState.OrthoSize, frustumState.EffectivePixelHeight)
                : 0f;

            int visibleClusters = 0;
            int intersecting = 0;
            int frustumRej = 0;
            int occluded = 0;
            int projRej = 0;
            int uncertain = 0;
            int candidateInstances = 0;
            int filteredCount = 0;
            int shadowStart = sourceCount;

            float3 visMin = new(float.PositiveInfinity);
            float3 visMax = new(float.NegativeInfinity);
            float3 shMin = new(float.PositiveInfinity);
            float3 shMax = new(float.NegativeInfinity);

            for (int i = 0; i < sourceCount; i++)
            {
                ChunkSource src = sources[i];
                CachedChunk c = activeClusters[src.ClusterIndex];
                if (!c.HasObjects) continue;

                candidateInstances += c.CandidateCount;

                uint state = c.ShadowOnly ? ClusterShadowOnly :
                    ClassifyCluster(c, blockMin[c.BlockIndex], blockMax[c.BlockIndex], blockHasData[c.BlockIndex],
                        hasFrustum, in cfg, in eff, horizon, hasHorizon, ppm,
                        ref visibleClusters, ref intersecting, ref frustumRej, ref occluded, ref projRej, ref uncertain);

                if (state == ClusterShadowOnly || state == ClusterCulled)
                {
                    if (!eff.ShadowPassPreserveOffCamera) continue;
                    src.ShadowOnly = true;
                    filteredSources[--shadowStart] = src;
                    shMin = math.min(shMin, c.Min);
                    shMax = math.max(shMax, c.Max);
                    VisibilityDebugOverlay.Record(c.Min, c.Max, VisibilityCullReason.ShadowOnly, c.DominantCategory, c.CandidateCount);
                    continue;
                }

                filteredSources[filteredCount++] = src;
                visMin = math.min(visMin, c.Min);
                visMax = math.max(visMax, c.Max);
            }

            // Spend the instance budget on visual sources before off-camera casters.
            for (int i = shadowStart; i < sourceCount; i++)
                filteredSources[filteredCount++] = filteredSources[i];

            Vector3 origin = MapGenerator.WindowOriginWorld(center);
            Vector3 mid = origin + new Vector3(MapGenerator.generationSize * 0.5f, 0f, MapGenerator.generationSize * 0.5f);

            new CollectJob
            {
                ShadowCenter = new float2(mid.x, mid.z),
                ShadowDistanceSq = settings.farShadowDistance * settings.farShadowDistance,
                CullIndividual = overBudget && hasFrustum,
                Frustum = frustumState.Frustum,
                Padding = cfg.BoundsMargin + cfg.AnimationMargin,
                Sources = filteredSources,
                SourceCount = filteredCount,
                DenseById = denseById,
                Types = types,
                Slots = slots,
                Counts = counts,
                Offsets = offsets,
                Cursors = cursors,
                Instances = instances,
                BatchIds = unusedBatchId,
                ClusterIds = unusedClusterId,
                WriteIds = 0,
                Total = total,
                BatchCount = batchCount
            }.Run();

            int written = total.Value;
            lastUploadedInstances = written;
            lastCandidateInstances = candidateInstances;
            CountShadowTotals(out lastShadowCastingInstances, out lastShadowOnlyInstances);
            lastCpuVisibleClusters = visibleClusters;
            lastIntersecting = intersecting;
            lastFrustumRejected = frustumRej;
            lastOccluded = occluded;
            lastProjectedRejected = projRej;
            lastUncertain = uncertain;

            if (written > 0)
                instanceBuffer.SetData(instances, 0, 0, written);

            for (int b = 0; b < batchCount; b++)
                batchProps[b].SetFloat(InstanceOffsetId, offsets[b]);

            uploadedVisualBounds = math.all(visMax >= visMin)
                ? new Bounds(0.5f * (visMin + visMax), math.max(visMax - visMin, new float3(1f)))
                : DefaultWorldBounds();
            uploadedShadowBounds = math.all(shMax >= shMin)
                ? new Bounds(0.5f * (shMin + shMax), math.max(shMax - shMin, new float3(1f)))
                : uploadedVisualBounds;

            for (int i = 0; i < commands.Length; i++)
            {
                Command c = commands[i];
                c.Params.worldBounds = c.PassKind == FarBatchMath.ShadowOnlyPass ? uploadedShadowBounds : uploadedVisualBounds;

                var a = args[i];
                a.instanceCount = (uint)counts[c.Batch];
                a.startInstance = 0;
                args[i] = a;
            }

            commandBuffer.SetData(args);
        }

        private void RebuildGpuSource(int sourceCount, in VisibilityConfig cfg, bool projEnabled)
        {
            Vector3 origin = MapGenerator.WindowOriginWorld(center);
            Vector3 mid = origin + new Vector3(MapGenerator.generationSize * 0.5f, 0f, MapGenerator.generationSize * 0.5f);

            new CollectJob
            {
                ShadowCenter = new float2(mid.x, mid.z),
                ShadowDistanceSq = settings.farShadowDistance * settings.farShadowDistance,
                Sources = sources,
                SourceCount = sourceCount,
                DenseById = denseById,
                Types = types,
                Slots = slots,
                Counts = counts,
                Offsets = offsets,
                Cursors = cursors,
                Instances = instances,
                BatchIds = instanceBatchIds,
                ClusterIds = instanceClusterIds,
                WriteIds = 1,
                Total = total,
                BatchCount = batchCount
            }.Run();

            int written = total.Value;
            lastUploadedInstances = written;
            lastCandidateInstances = written;
            CountShadowTotals(out lastShadowCastingInstances, out lastShadowOnlyInstances);

            if (written > 0)
            {
                instanceBuffer.SetData(instances, 0, 0, written);
                instanceBatchBuffer.SetData(instanceBatchIds, 0, 0, written);
                instanceClusterBuffer.SetData(instanceClusterIds, 0, 0, written);
            }

            for (int b = 0; b < batchCount; b++)
            {
                float off = offsets[b];
                batchProps[b].SetFloat(InstanceOffsetId, off);
                shadowBatchProps[b].SetFloat(InstanceOffsetId, off);
            }

            batchMetaDirty = true;
            RefreshBatchMetaThresholds(in cfg, projEnabled);
            batchMetaBuffer.SetData(batchMeta);

            for (int i = 0; i < commands.Length; i++)
            {
                Command c = commands[i];
                if (c.ShadowCommandIndex >= 0)
                {
                    var sa = shadowArgs[c.ShadowCommandIndex];
                    sa.instanceCount = (uint)counts[c.Batch];
                    sa.startInstance = 0;
                    shadowArgs[c.ShadowCommandIndex] = sa;
                }
            }
            shadowCommandBuffer.SetData(shadowArgs);
        }

        private void EvaluateClustersAndDispatchGpu(int blockCount, in VisibilityConfig cfg, in VisibilityEffective eff)
        {
            bool hasFrustum = eff.HierarchicalFrustum && frustumState.Valid;
            TerrainHorizonOcclusion horizon = null;
            bool hasHorizon = eff.TerrainHorizonOcclusion && cachedCamera != null && generator.TryGetTerrainHorizon(cachedCamera, out horizon);
            float ppm = frustumState.Valid
                ? ProjectedSizeMath.PixelsPerMeterAtUnitDepth(frustumState.IsOrthographic, frustumState.FovDegrees, frustumState.OrthoSize, frustumState.EffectivePixelHeight)
                : 0f;

            int visibleClusters = 0;
            int intersecting = 0;
            int frustumRej = 0;
            int occluded = 0;
            int projRej = 0;
            int uncertain = 0;
            float3 visMin = new(float.PositiveInfinity);
            float3 visMax = new(float.NegativeInfinity);
            float3 shMin = new(float.PositiveInfinity);
            float3 shMax = new(float.NegativeInfinity);

            int clusterCount = math.min(activeClusters.Count, clusterStates.Length);
            bool anyVisible = false;
            for (int i = 0; i < clusterCount; i++)
            {
                CachedChunk c = activeClusters[i];
                if (!c.HasObjects)
                {
                    clusterStates[i] = ClusterCulled;
                    continue;
                }

                if (c.ShadowOnly)
                {
                    clusterStates[i] = ClusterShadowOnly;
                    shMin = math.min(shMin, c.Min);
                    shMax = math.max(shMax, c.Max);
                    VisibilityDebugOverlay.Record(c.Min, c.Max, VisibilityCullReason.ShadowOnly, c.DominantCategory, c.CandidateCount);
                    continue;
                }

                uint state = ClassifyCluster(c, blockMin[c.BlockIndex], blockMax[c.BlockIndex], blockHasData[c.BlockIndex],
                    hasFrustum, in cfg, in eff, horizon, hasHorizon, ppm,
                    ref visibleClusters, ref intersecting, ref frustumRej, ref occluded, ref projRej, ref uncertain);
                clusterStates[i] = state;
                if (state != ClusterCulled)
                {
                    anyVisible = true;
                    visMin = math.min(visMin, c.Min);
                    visMax = math.max(visMax, c.Max);
                }
            }

            hasVisibleGpuClusters = anyVisible && lastUploadedInstances > 0;
            lastCpuVisibleClusters = visibleClusters;
            lastIntersecting = intersecting;
            lastFrustumRejected = frustumRej;
            lastOccluded = occluded;
            lastProjectedRejected = projRej;
            lastUncertain = uncertain;

            uploadedVisualBounds = math.all(visMax >= visMin)
                ? new Bounds(0.5f * (visMin + visMax), math.max(visMax - visMin, new float3(1f)))
                : DefaultWorldBounds();
            uploadedShadowBounds = math.all(shMax >= shMin)
                ? new Bounds(0.5f * (shMin + shMax), math.max(shMax - shMin, new float3(1f)))
                : DefaultWorldBounds();

            Bounds casterBounds = DefaultWorldBounds();
            for (int i = 0; i < commands.Length; i++)
            {
                Command c = commands[i];
                c.Params.worldBounds = uploadedVisualBounds;
                c.ShadowParams.worldBounds = c.PassKind == FarBatchMath.ShadowOnlyPass ? uploadedShadowBounds : casterBounds;
            }

            if (clusterCount > 0)
                clusterStateBuffer.SetData(clusterStates, 0, 0, clusterCount);

            if (batchMetaDirty)
            {
                RefreshBatchMetaThresholds(in cfg, eff.ProjectedSizeCulling);
                batchMetaBuffer.SetData(batchMeta);
            }

            using (VisibilityDiagnostics.FarGpuCullMarker.Auto())
            {
                int clearCount = batchCount;
                int clearGroups = (clearCount + CullThreads - 1) / CullThreads;

                cullShader.SetInt(TotalInstancesId, lastUploadedInstances);
                cullShader.SetInt(BatchCountId, batchCount);
                cullShader.SetInt(CommandCountId, visualCommandCount);

                cullShader.SetBuffer(kernelClearArgs, BatchCountsId, batchCountBuffer);
                if (clearGroups > 0)
                    cullShader.Dispatch(kernelClearArgs, clearGroups, 1, 1);

                if (!anyVisible || lastUploadedInstances == 0) return;

                frustumState.Frustum.WriteTo(planeVectors);
                cullShader.SetVectorArray(CullPlanesId, planeVectors);
                cullShader.SetVector(CamPosId, frustumState.Valid ? (Vector3)frustumState.Position : Vector3.zero);
                cullShader.SetVector(CamForwardId, (Vector3)frustumState.Forward);
                cullShader.SetFloat(PixelsPerMeterId, ppm);
                cullShader.SetFloat(NearClipId, frustumState.Valid ? math.max(frustumState.NearClip, 1e-4f) : 0.1f);
                cullShader.SetFloat(IsOrthoId, frustumState.Valid && frustumState.IsOrthographic ? 1f : 0f);
                cullShader.SetFloat(ProjHysteresisId, cfg.Hysteresis);

                cullShader.SetBuffer(kernelCullInstances, SourceInstancesId, instanceBuffer);
                cullShader.SetBuffer(kernelCullInstances, InstanceBatchIdsId, instanceBatchBuffer);
                cullShader.SetBuffer(kernelCullInstances, InstanceClusterIdsId, instanceClusterBuffer);
                cullShader.SetBuffer(kernelCullInstances, ClusterStatesId, clusterStateBuffer);
                cullShader.SetBuffer(kernelCullInstances, BatchMetaId, batchMetaBuffer);
                cullShader.SetBuffer(kernelCullInstances, VisibleInstancesId, visibleInstanceBuffer);
                cullShader.SetBuffer(kernelCullInstances, BatchCountsId, batchCountBuffer);

                int cullGroups = (lastUploadedInstances + CullThreads - 1) / CullThreads;
                cullShader.Dispatch(kernelCullInstances, cullGroups, 1, 1);

                cullShader.SetBuffer(kernelCommitArgs, CommandBatchIdsId, commandBatchBuffer);
                cullShader.SetBuffer(kernelCommitArgs, BatchCountsId, batchCountBuffer);
                cullShader.SetBuffer(kernelCommitArgs, BatchMetaId, batchMetaBuffer);
                cullShader.SetBuffer(kernelCommitArgs, IndirectArgsId, gpuCommandWords);

                int commitGroups = (visualCommandCount + CullThreads - 1) / CullThreads;
                if (commitGroups > 0)
                {
                    cullShader.Dispatch(kernelCommitArgs, commitGroups, 1, 1);
                    Graphics.CopyBuffer(gpuCommandWords, gpuCommandBuffer);
                }
            }
        }

        private uint ClassifyCluster(CachedChunk c, float3 parentMin, float3 parentMax, bool parentValid,
            bool hasFrustum, in VisibilityConfig cfg, in VisibilityEffective eff,
            TerrainHorizonOcclusion horizon, bool hasHorizon, float ppm,
            ref int visibleClusters, ref int intersecting, ref int frustumRej, ref int occluded, ref int projRej, ref int uncertain)
        {
            FrustumTestResult res = FrustumTestResult.Inside;
            if (hasFrustum)
            {
                FrustumTestResult parentRes = parentValid
                    ? frustumState.Frustum.TestAabb(parentMin, parentMax, 0f)
                    : FrustumTestResult.Intersecting;
                if (parentRes == FrustumTestResult.Outside)
                {
                    frustumRej++;
                    c.LastVisible = false;
                    VisibilityDebugOverlay.Record(c.Min, c.Max, VisibilityCullReason.FrustumCulled, c.DominantCategory, c.CandidateCount);
                    return ClusterCulled;
                }

                // Fully visible parent bypasses redundant child frustum tests.
                res = parentRes == FrustumTestResult.Inside
                    ? FrustumTestResult.Inside
                    : frustumState.Frustum.TestAabb(c.Min, c.Max, 0f);
                if (res == FrustumTestResult.Outside)
                {
                    frustumRej++;
                    c.LastVisible = false;
                    VisibilityDebugOverlay.Record(c.Min, c.Max, VisibilityCullReason.FrustumCulled, c.DominantCategory, c.CandidateCount);
                    return ClusterCulled;
                }
            }

            if (hasHorizon && horizon.IsOccluded(c.Min, c.Max, cfg.AnimationMargin))
            {
                occluded++;
                c.LastVisible = false;
                VisibilityDebugOverlay.Record(c.Min, c.Max, VisibilityCullReason.TerrainOccluded, c.DominantCategory, c.CandidateCount);
                return ClusterCulled;
            }

            if (eff.ProjectedSizeCulling && frustumState.Valid)
            {
                float minPx = cfg.MinPixelsFor(c.DominantCategory);
                float nearDist = ProjectedSizeMath.NearestDepth(in frustumState, c.Min, c.Max);
                float boost = c.DominantCategory == VisibilityCategory.Foliage ? 1.5f : 1.0f;
                if (ProjectedSizeMath.ShouldCullGroup(c.MaxObjectSize, nearDist, ppm, frustumState.IsOrthographic,
                    frustumState.NearClip, minPx, cfg.Hysteresis, c.WasProjCulled, boost))
                {
                    c.WasProjCulled = true;
                    c.LastVisible = false;
                    projRej++;
                    VisibilityDebugOverlay.Record(c.Min, c.Max, VisibilityCullReason.ProjectedSizeCulled, c.DominantCategory, c.CandidateCount);
                    return ClusterCulled;
                }
                c.WasProjCulled = false;
            }

            c.LastVisible = true;
            if (res == FrustumTestResult.Intersecting) intersecting++;
            else visibleClusters++;

            if (eff.TerrainHorizonOcclusion && !hasHorizon)
            {
                uncertain++;
                VisibilityDebugOverlay.Record(c.Min, c.Max, VisibilityCullReason.UncertainRetained, c.DominantCategory, c.CandidateCount);
            }
            else
            {
                VisibilityDebugOverlay.Record(c.Min, c.Max,
                    res == FrustumTestResult.Intersecting ? VisibilityCullReason.Intersecting : VisibilityCullReason.Visible,
                    c.DominantCategory, c.CandidateCount);
            }

            return res == FrustumTestResult.Inside ? ClusterInside : ClusterIntersecting;
        }

        private void RecordDebugEntriesOnly()
        {
            for (int i = 0; i < activeClusters.Count; i++)
            {
                CachedChunk c = activeClusters[i];
                if (!c.HasObjects) continue;
                VisibilityCullReason reason = c.ShadowOnly
                    ? VisibilityCullReason.ShadowOnly
                    : c.LastVisible ? VisibilityCullReason.Visible : VisibilityCullReason.FrustumCulled;
                VisibilityDebugOverlay.Record(c.Min, c.Max, reason, c.DominantCategory, c.CandidateCount);
            }
        }

        private void CountShadowTotals(out int casting, out int shadowOnly)
        {
            casting = 0;
            shadowOnly = 0;
            for (int d = 0; d < types.Length; d++)
            {
                TypeInfo t = types[d];
                if (t.Stride != FarBatchMath.CasterStride) continue;
                for (int v = 0; v < t.VariantCount; v++)
                for (int s = 0; s < t.SlotsPerVariant; s++)
                {
                    int b0 = t.BatchBase + (v * t.SlotsPerVariant + s) * t.Stride;
                    int b2 = b0 + FarBatchMath.ShadowOnlyPass;
                    if ((uint)b0 < (uint)counts.Length) casting += counts[b0];
                    if ((uint)b2 < (uint)counts.Length) shadowOnly += counts[b2];
                }
            }
        }

        private void Render(bool useGpu, bool diag)
        {
            int drawCalls = 0;
            long estTris = 0;
            long estVerts = 0;

            if (useGpu)
            {
                for (int i = 0; i < commands.Length; i++)
                {
                    Command c = commands[i];
                    if (counts[c.Batch] == 0) continue;

                    if (hasVisibleGpuClusters && c.GpuCommandIndex >= 0)
                    {
                        Graphics.RenderMeshIndirect(in c.Params, c.Mesh, gpuCommandBuffer, 1, c.GpuCommandIndex);
                        drawCalls++;
                        if (diag)
                        {
                            long inst = counts[c.Batch];
                            estTris += (c.IndexCount / 3) * inst;
                            estVerts += c.VertexEstimate * inst;
                        }
                    }

                    if (c.ShadowCommandIndex >= 0 && shadowArgs[c.ShadowCommandIndex].instanceCount > 0)
                    {
                        Graphics.RenderMeshIndirect(in c.ShadowParams, c.Mesh, shadowCommandBuffer, 1, c.ShadowCommandIndex);
                        drawCalls++;
                    }
                }
            }
            else
            {
                for (int i = 0; i < commands.Length; i++)
                {
                    uint instCount = args[i].instanceCount;
                    if (instCount == 0) continue;
                    Command c = commands[i];
                    Graphics.RenderMeshIndirect(in c.Params, c.Mesh, commandBuffer, 1, i);
                    drawCalls++;
                    if (diag)
                    {
                        estTris += (c.IndexCount / 3) * instCount;
                        estVerts += c.VertexEstimate * instCount;
                    }
                }
            }

            if (diag)
            {
                VisibilityDiagnostics.Current.FarDrawCalls = drawCalls;
                VisibilityDiagnostics.Current.FarEstimatedTriangles = estTris;
                VisibilityDiagnostics.Current.FarEstimatedVertices = estVerts;
            }
        }

        public void Dispose()
        {
#if UNITY_EDITOR
            EndCapture();
#endif
            ReleaseGpuResources();

            instanceBuffer?.Release();
            commandBuffer?.Release();
            instanceBuffer = null;
            commandBuffer = null;

            if (denseById.IsCreated) denseById.Dispose();
            if (types.IsCreated) types.Dispose();
            if (slots.IsCreated) slots.Dispose();
            if (counts.IsCreated) counts.Dispose();
            if (offsets.IsCreated) offsets.Dispose();
            if (cursors.IsCreated) cursors.Dispose();
            if (unusedBatchId.IsCreated) unusedBatchId.Dispose();
            if (unusedClusterId.IsCreated) unusedClusterId.Dispose();
            if (instances.IsCreated) instances.Dispose();
            if (batchMeta.IsCreated) batchMeta.Dispose();
            if (sources.IsCreated) sources.Dispose();
            if (filteredSources.IsCreated) filteredSources.Dispose();
            if (clusterStates.IsCreated) clusterStates.Dispose();
            if (total.IsCreated) total.Dispose();
            if (args.IsCreated) args.Dispose();
            if (gpuArgs.IsCreated) gpuArgs.Dispose();
            if (shadowArgs.IsCreated) shadowArgs.Dispose();

            chunkCache.Clear();
            chunkPool.Clear();
            activeClusters.Clear();
            staleKeys.Clear();

            if (billboardQuad != null) UnityEngine.Object.Destroy(billboardQuad);
        }

        [BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
        private unsafe struct CollectJob : IJob
        {
            [ReadOnly] public NativeArray<ChunkSource> Sources;
            public int SourceCount;
            [ReadOnly] public NativeArray<int> DenseById;
            [ReadOnly] public NativeArray<TypeInfo> Types;
            [ReadOnly] public NativeArray<int> Slots;
            public NativeArray<int> Counts;
            public NativeArray<int> Offsets;
            public NativeArray<int> Cursors;
            [WriteOnly] public NativeArray<float4> Instances;
            [WriteOnly] public NativeArray<uint> BatchIds;
            [WriteOnly] public NativeArray<uint> ClusterIds;
            public int WriteIds;
            public NativeReference<int> Total;
            public int BatchCount;
            public float2 ShadowCenter;
            public float ShadowDistanceSq;
            public bool CullIndividual;
            public Frustum6 Frustum;
            public float Padding;

            private int BatchOf(in ObjectInstInfo info, int ring, bool shadowOnly)
            {
                int id = info.PrefabID;
                if ((uint)id >= (uint)DenseById.Length) return -1;

                int dense = DenseById[id];
                if (dense < 0) return -1;

                int slot = Slots[dense * RingStride + ring];
                if (slot < 0) return -1;

                TypeInfo t = Types[dense];
                float3 p = info.Position;
                if (CullIndividual && !shadowOnly &&
                    Frustum.TestSphere(p + t.LocalCenter, t.BoundingRadius + Padding) == FrustumTestResult.Outside)
                    return -1;
                int seed = (int)(math.hash(p) & 0x7FFFFFFFu);
                int variant = seed % t.VariantCount;
                return shadowOnly
                    ? FarBatchMath.ShadowOnlyBatchIndex(t.BatchBase, variant, t.SlotsPerVariant, slot, t.Stride,
                        p.xz, ShadowCenter, ShadowDistanceSq)
                    : FarBatchMath.BatchIndex(t.BatchBase, variant, t.SlotsPerVariant, slot, t.Stride,
                        p.xz, ShadowCenter, ShadowDistanceSq);
            }

            public void Execute()
            {
                int remaining = Instances.Length;
                for (int b = 0; b < BatchCount; b++) Counts[b] = 0;

                for (int s = 0; s < SourceCount; s++)
                {
                    ChunkSource src = Sources[s];
                    for (int i = 0; i < src.Count && remaining > 0; i++)
                    {
                        int b = BatchOf(src.Objects[i], src.Ring, src.ShadowOnly);
                        if (b < 0) continue;
                        Counts[b]++;
                        remaining--;
                    }
                }

                int running = 0;
                for (int b = 0; b < BatchCount; b++)
                {
                    int count = Counts[b];
                    Offsets[b] = running;
                    Cursors[b] = running;
                    running += count;
                }

                for (int s = 0; s < SourceCount; s++)
                {
                    ChunkSource src = Sources[s];
                    uint clusterIdx = (uint)src.ClusterIndex;
                    for (int i = 0; i < src.Count; i++)
                    {
                        ObjectInstInfo info = src.Objects[i];
                        int b = BatchOf(info, src.Ring, src.ShadowOnly);
                        if (b < 0) continue;

                        int cursor = Cursors[b];
                        if (cursor >= Offsets[b] + Counts[b]) continue;

                        Instances[cursor] = new float4(info.Position.x, info.Position.y, info.Position.z, 1f);
                        if (WriteIds != 0)
                        {
                            BatchIds[cursor] = (uint)b;
                            ClusterIds[cursor] = clusterIdx;
                        }
                        Cursors[b] = cursor + 1;
                    }
                }

                Total.Value = running;
            }
        }
    }

    public static class FarBatchMath
    {
        // Batches of a casting type: drawn with a shadow, drawn beyond the shadow distance, only the shadow.
        public const int CasterStride = 3;
        public const int ShadowOnlyPass = 2;

        public static bool TryMeshRange(ObjectLodSet set, Mesh mesh, int variant, int lod, int sub,
            out uint start, out uint count)
        {
            // Validate against the complete index span, not just the first LOD's draw count.
            var descriptor = mesh.GetSubMesh(sub);
            uint first = (uint)descriptor.indexStart;
            uint length = (uint)descriptor.indexCount;
            set.GetIndexRange(variant, lod, sub, out start, out count);
            bool baked = ValidTriangleRange(first, length, start, count);
            if (mesh.lodCount <= 1 || lod < 0) return baked;
            if (lod >= mesh.lodCount) return false;

            // The baker records absolute offsets. Use the native range for missing or stale bake data.
            var native = mesh.GetLod(sub, lod);
            if (baked && count < length && count == native.indexCount &&
                (start == native.indexStart || start - first == native.indexStart)) return true;
            if (ValidTriangleRange(0, length, native.indexStart, native.indexCount))
            {
                start = first + native.indexStart;
                count = native.indexCount;
                return true;
            }
            // Older assets can lack a single LOD entry. Never draw the whole stacked mesh.
            return baked && count < length;
        }

        public static bool ValidTriangleRange(uint first, uint length, uint start, uint count) =>
            start >= first && count > 0 && count <= length && start - first <= length - count &&
            (start - first) % 3 == 0 && count % 3 == 0;

        public static int ShadowOnlyBatchIndex(int batchBase, int variant, int slotsPerVariant, int slot, int stride,
            float2 position, float2 shadowCenter, float shadowDistanceSq)
        {
            if (stride <= ShadowOnlyPass || math.lengthsq(position - shadowCenter) > shadowDistanceSq) return -1;
            return batchBase + (variant * slotsPerVariant + slot) * stride + ShadowOnlyPass;
        }

        public static int BatchIndex(int batchBase, int variant, int slotsPerVariant, int slot, int stride,
            float2 position, float2 shadowCenter, float shadowDistanceSq)
        {
            int beyond = stride > 1 && math.lengthsq(position - shadowCenter) > shadowDistanceSq ? 1 : 0;
            return batchBase + (variant * slotsPerVariant + slot) * stride + beyond;
        }
    }
}
