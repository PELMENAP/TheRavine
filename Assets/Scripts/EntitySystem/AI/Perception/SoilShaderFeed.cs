using System;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.Extensions;
using TheRavine.Generator;

public sealed class SoilShaderFeed : IDisposable
{
    public const int Side  = GrassSoilBuffer.Side;
    public const int Cells = GrassSoilBuffer.Cells;
    private const int Half = Side / 2;
    private const int Sub = SoilGrid.Side;
    private const float RefreshSeconds = 0.25f;

    private NativeArray<float4> _cells;
    private NativeArray<float2> _grid;
    private readonly int[] _humusStamp = new int[Cells];
    private readonly int[] _compactionStamp = new int[Cells];
    private readonly int[] _epochStamp = new int[Cells];
    private readonly bool[] _known = new bool[Cells];
    private int _centerX;
    private int _centerZ;
    private bool _placed;
    private float _nextRefresh;

    public delegate void Upload(NativeArray<float4> cells, NativeArray<float2> grid, Vector4 origin, bool cellsDirty, bool gridDirty);
    private readonly Upload _upload;

    public SoilShaderFeed(Upload upload = null)
    {
        if (upload == null && !TheRavine.Base.GraphicsDeviceAvailability.CanCompute) return;
        _upload = upload ?? GrassSoilBuffer.Publish;
        _cells = new NativeArray<float4>(Cells, Allocator.Persistent);
        _grid = new NativeArray<float2>(GrassSoilBuffer.GridCells, Allocator.Persistent);
    }

    public void Update(ChunkFoodIndex index, MapGenerator map)
    {
        if (!_cells.IsCreated) return;
        if (index == null || map == null || !map.TryGetViewerChunk(out int cx, out int cz))
        {
            GrassSoilBuffer.Disable();
            _placed = false;
            return;
        }

        if (_placed && cx == _centerX && cz == _centerZ && Time.unscaledTime < _nextRefresh) return;
        _nextRefresh = Time.unscaledTime + RefreshSeconds;
        Publish(index, cx, cz);
    }

    public void Publish(ChunkFoodIndex index, int centerX, int centerZ)
    {
        if (!_cells.IsCreated) return;

        bool moved = !_placed || centerX != _centerX || centerZ != _centerZ;
        bool cellsDirty = moved;
        bool gridDirty = moved;
        _placed = true;
        _centerX = centerX;
        _centerZ = centerZ;

        for (int z = 0; z < Side; z++)
        {
            for (int x = 0; x < Side; x++)
            {
                int slot = z * Side + x;
                long key = Position2Int.Pack(centerX + x - Half, centerZ + z - Half);
                float4 cell = index.TryGetSoil(key, out float fertility, out float depletion, out float energy)
                    ? new float4(1f - depletion, energy, fertility, 1f)
                    : new float4(1f, 0f, 0f, 0f);
                if (!cell.Equals(_cells[slot])) { _cells[slot] = cell; cellsDirty = true; }

                bool known = index.TryGetGround(key, out ChunkData chunk, out float[] humus);
                if (!known)
                {
                    if (_known[slot] || moved) { ClearSlot(x, z); gridDirty = true; }
                    _known[slot] = false;
                    continue;
                }

                if (!moved && _known[slot] && _humusStamp[slot] == chunk.HumusVersion
                    && _compactionStamp[slot] == chunk.CompactionVersion && _epochStamp[slot] == chunk.Epoch) continue;

                _known[slot] = true;
                _humusStamp[slot] = chunk.HumusVersion;
                _compactionStamp[slot] = chunk.CompactionVersion;
                _epochStamp[slot] = chunk.Epoch;
                FillSlot(x, z, humus, chunk.Compaction);
                gridDirty = true;
            }
        }

        if (!cellsDirty && !gridDirty) return;

        _upload(_cells, _grid, new Vector4(
            (centerX - Half) * MapGenerator.chunkSize,
            (centerZ - Half) * MapGenerator.chunkSize,
            MapGenerator.chunkSize,
            MapGenerator.InvChunkSize), cellsDirty, gridDirty);
    }

    private void ClearSlot(int slotX, int slotZ)
    {
        for (int sz = 0; sz < Sub; sz++)
        {
            int row = (slotZ * Sub + sz) * GrassSoilBuffer.GridSide + slotX * Sub;
            for (int sx = 0; sx < Sub; sx++) _grid[row + sx] = float2.zero;
        }
    }

    private void FillSlot(int slotX, int slotZ, float[] humus, NativeArray<float> compaction)
    {
        for (int sz = 0; sz < Sub; sz++)
        {
            int row = (slotZ * Sub + sz) * GrassSoilBuffer.GridSide + slotX * Sub;
            for (int sx = 0; sx < Sub; sx++)
                _grid[row + sx] = new float2(humus[sz * Sub + sx], compaction[sz * Sub + sx]);
        }
    }

    public void Dispose()
    {
        if (_cells.IsCreated) GrassSoilBuffer.Disable();
        if (_cells.IsCreated) _cells.Dispose();
        if (_grid.IsCreated) _grid.Dispose();
    }
}
