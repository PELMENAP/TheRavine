using System.Runtime.InteropServices;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.ObjectControl;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheRavine.Generator.EndlessGenerators
{
    // Standalone ground-surface fallen leaves under living trees. Completely decoupled from ParticleService.
    public sealed class FallenLeavesLayer : IEndless
    {
        private const string ShaderResourcePath = "Particles/FallenLeaves";
        private const float WaterMargin = 0.08f;
        private const float TwoPi = math.PI * 2f;

        private static readonly int BufferId = Shader.PropertyToID("_FallenLeaves");
        private static readonly int FadeStartId = Shader.PropertyToID("_FadeStart");
        private static readonly int FadeEndId = Shader.PropertyToID("_FadeEnd");

        [StructLayout(LayoutKind.Sequential)]
        private struct FallenLeafGpu
        {
            public float4 PosSize;
            public float4 NormalYaw;
            public float4 ColorSeed;
        }

        private readonly MapGenerator _map;
        private readonly ObjectSystem _objects;
        private readonly int _leavesPerTree;
        private readonly float _spreadRadius;
        private readonly float _minSize;
        private readonly float _maxSize;
        private readonly float _surfaceOffset;
        private readonly float _minSlopeNormalY;
        private readonly float _fadeStart;
        private readonly float _fadeEnd;
        private readonly int _maxCount;
        private readonly bool _canRender;

        private NativeArray<FallenLeafGpu> _leaves;
        private GraphicsBuffer _buffer;
        private Material _material;
        private MaterialPropertyBlock _props;
        private RenderParams _renderParams;
        private Bounds _bounds;
        private long _center;
        private bool _hasCenter;
        private const int Side = MapGenerator.WindowSide;
        private readonly int[] _versions = new int[Side * Side];
        private readonly ChunkData[] _owners = new ChunkData[Side * Side];
        private bool _dirty;

        private int SlotIndex(long key) =>
            (Position2Int.GetY(key) - Position2Int.GetY(_center) + MapGenerator.chunkScale) * Side +
            Position2Int.GetX(key) - Position2Int.GetX(_center) + MapGenerator.chunkScale;
        private int _count;
        private int _missingChunks;
        private int _recheckFrame;
        private bool _disposed;

        public FallenLeavesLayer(MapGenerator map, ObjectSystem objects, ChunkGenerationSettings settings)
        {
            _map = map;
            _objects = objects;
            _leavesPerTree = math.clamp(settings.fallenLeavesPerTree, 1, 32);
            _spreadRadius = math.max(0.5f, settings.fallenLeavesSpreadRadius);
            _minSize = math.max(0.05f, settings.fallenLeavesMinSize);
            _maxSize = math.max(_minSize, settings.fallenLeavesMaxSize);
            _surfaceOffset = math.max(0.005f, settings.fallenLeavesSurfaceOffset);
            _minSlopeNormalY = math.clamp(settings.fallenLeavesMinSlopeNormalY, 0f, 1f);
            _maxCount = math.max(64, settings.fallenLeavesMaxCount);
            _fadeStart = math.max(1f, settings.fallenLeavesFadeStart);
            _fadeEnd = math.max(_fadeStart + 1f, settings.fallenLeavesFadeEnd);

            if (_objects == null)
            {
                RavineLog.Warning("[FallenLeaves] ObjectSystem is null; fallen leaves disabled");
                _canRender = false;
                return;
            }

            _canRender = GraphicsDeviceAvailability.HasDevice && SystemInfo.supportsComputeShaders;
            if (!_canRender)
            {
                if (GraphicsDeviceAvailability.HasDevice)
                    RavineLog.Warning("[FallenLeaves] Compute shaders are not supported; fallen leaves disabled");
                return;
            }

            Shader shader = Resources.Load<Shader>(ShaderResourcePath);
            if (shader == null || !shader.isSupported)
            {
                RavineLog.Warning($"[FallenLeaves] Shader '{ShaderResourcePath}' is missing or unsupported; fallen leaves disabled");
                _canRender = false;
                return;
            }

            _material = new Material(shader) { hideFlags = HideFlags.DontSave };
            _material.SetFloat(FadeStartId, _fadeStart);
            _material.SetFloat(FadeEndId, _fadeEnd);

            _leaves = new NativeArray<FallenLeafGpu>(_maxCount, Allocator.Persistent);
            _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _maxCount, Marshal.SizeOf<FallenLeafGpu>());
            _props = new MaterialPropertyBlock();
            _props.SetBuffer(BufferId, _buffer);
            _renderParams = new RenderParams(_material)
            {
                matProps = _props,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                layer = map.gameObject.layer
            };
        }

        public void UpdateChunk(long center)
        {
            _center = center;
            _hasCenter = true;
            _dirty = true;
        }

        public void OnChunkDirty(long chunkKey)
        {
            if (_dirty || !_hasCenter || !MapGenerator.IsInWindow(_center, chunkKey, MapGenerator.chunkScale)) return;
            int slot = SlotIndex(chunkKey);
            _dirty = !_map.TryGetChunk(chunkKey, out ChunkData data) || _owners[slot] != data ||
                _versions[slot] != data.SceneryVersion;
        }

        public void OnTerrainChanged(long chunkKey)
        {
            if (!_hasCenter) return;
            if (MapGenerator.IsInWindow(_center, chunkKey, MapGenerator.chunkScale + 1))
                _dirty = true;
        }

        public void Tick(long deadline)
        {
            if (_disposed || !_canRender || !_hasCenter) return;

            if (_dirty || (_missingChunks > 0 && Time.frameCount >= _recheckFrame))
            {
                _dirty = false;
                _recheckFrame = Time.frameCount + 60;
                Rebuild();
            }

            if (_count <= 0) return;

            _renderParams.worldBounds = _bounds;
            Graphics.RenderPrimitives(in _renderParams, MeshTopology.Triangles, 6, _count);
        }

        private void Rebuild()
        {
            System.Array.Clear(_owners, 0, _owners.Length);
            int written = 0;
            int missing = 0;
            int cx0 = Position2Int.GetX(_center);
            int cz0 = Position2Int.GetY(_center);
            float3 minB = new float3(float.MaxValue);
            float3 maxB = new float3(float.MinValue);

            float3 greenDry = new float3(0.42f, 0.39f, 0.16f);
            float3 amber = new float3(0.58f, 0.38f, 0.14f);
            float3 russet = new float3(0.46f, 0.25f, 0.12f);

            // Fill the center active chunk first so budget limits never starve the area around the viewer.
            RebuildChunk(cx0, cz0, in greenDry, in amber, in russet, ref written, ref missing, ref minB, ref maxB);
            for (int dz = -MapGenerator.chunkScale; dz <= MapGenerator.chunkScale && written < _maxCount; dz++)
            for (int dx = -MapGenerator.chunkScale; dx <= MapGenerator.chunkScale && written < _maxCount; dx++)
            {
                if (dx == 0 && dz == 0) continue;
                RebuildChunk(cx0 + dx, cz0 + dz, in greenDry, in amber, in russet, ref written, ref missing, ref minB, ref maxB);
            }

            _missingChunks = missing;
            _count = written;
            if (written > 0)
            {
                _buffer.SetData(_leaves, 0, 0, written);
                float3 pad = new float3(_maxSize + 1f);
                minB -= pad;
                maxB += pad;
                _bounds = new Bounds((minB + maxB) * 0.5f, maxB - minB);
            }
        }

        private void RebuildChunk(int cx, int cz, in float3 greenDry, in float3 amber, in float3 russet,
            ref int written, ref int missing, ref float3 minB, ref float3 maxB)
        {
            long key = Position2Int.Pack(cx, cz);
            if (!_map.TryGetChunk(key, out ChunkData chunk) || !chunk.Objects.IsCreated)
            {
                missing++;
                return;
            }

            int slot = SlotIndex(key);
            _owners[slot] = chunk;
            _versions[slot] = chunk.SceneryVersion;
            int objCount = chunk.Objects.Length;
            for (int i = 0; i < objCount && written < _maxCount; i++)
            {
                ObjectInstInfo obj = chunk.Objects[i];
                if (obj.PrefabID == ObjectInstInfo.PlaceholderId || obj.BaseLevel > 0) continue;
                ObjectInfo info = _objects.GetInfo(obj.PrefabID);
                if (info == null || info.WoodKind != WoodKind.Living) continue;

                uint baseSeed = Hash((uint)cx * 73856093u ^ (uint)cz * 19349663u ^ (uint)obj.PrimaryIdx * 83492791u);
                float treeX = obj.Position.x;
                float treeZ = obj.Position.z;

                for (int k = 0; k < _leavesPerTree && written < _maxCount; k++)
                {
                    uint rng = Hash(baseSeed ^ ((uint)(k + 1) * 0x9E3779B9u));
                    float angle = Next01(ref rng) * TwoPi;
                    float radius = math.sqrt(Next01(ref rng)) * _spreadRadius;
                    float wx = treeX + math.cos(angle) * radius;
                    float wz = treeZ + math.sin(angle) * radius;

                    if (!_map.TrySampleTerrainSurface(new float2(wx, wz), out float y, out float2 gradient)) continue;
                    if (y <= _map.WaterSurfaceY(wz) + WaterMargin) continue;

                    float3 normal = math.normalize(new float3(-gradient.x, 1f, -gradient.y));
                    if (normal.y < _minSlopeNormalY) continue;

                    float size = math.lerp(_minSize, _maxSize, Next01(ref rng));
                    float yaw = Next01(ref rng) * TwoPi;
                    float seed = Next01(ref rng);
                    float tintT = Next01(ref rng);
                    float3 col = tintT < 0.5f
                        ? math.lerp(greenDry, amber, tintT * 2f)
                        : math.lerp(amber, russet, (tintT - 0.5f) * 2f);
                    float3 p = new float3(wx, y, wz) + normal * _surfaceOffset;

                    _leaves[written++] = new FallenLeafGpu
                    {
                        PosSize = new float4(p, size),
                        NormalYaw = new float4(normal, yaw),
                        ColorSeed = new float4(col, seed)
                    };

                    minB = math.min(minB, p);
                    maxB = math.max(maxB, p);
                }
            }
        }

        private static uint Hash(uint x)
        {
            x ^= x >> 16;
            x *= 0x7FEB352Du;
            x ^= x >> 15;
            x *= 0x846CA68Bu;
            x ^= x >> 16;
            return x == 0u ? 1u : x;
        }

        private static float Next01(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state & 0xFFFFFFu) * (1f / 16777216f);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _buffer?.Release();
            _buffer = null;
            if (_leaves.IsCreated) _leaves.Dispose();
            if (_material != null) Object.Destroy(_material);
            _material = null;
        }
    }
}
