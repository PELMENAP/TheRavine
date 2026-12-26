using System;
using System.IO;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.ObjectControl;

namespace TheRavine.Generator
{
    public static class ChunkSnapshotCodec
    {
        private const int Magic = 0x53565243;
        private const byte HeightsFlag = 1;
        public const int MaxBytes = 4 + 1 + ChunkData.TerrainCells * (4 + 8) + ChunkData.MaxObjects * 64 + 8;

        public static unsafe byte[] Capture(ChunkData chunk, bool includeHeights = true)
        {
            using var stream = new MemoryStream(includeHeights ? ChunkData.TerrainCells * sizeof(float) + 1024 : 1024);
            using var writer = new BinaryWriter(stream);
            writer.Write(Magic);
            writer.Write(includeHeights ? HeightsFlag : (byte)0);
            if (includeHeights)
                for (int i = 0; i < ChunkData.TerrainCells; i++) writer.Write(chunk.HeightRaw[i]);
            var edits = chunk.HeightEdits.GetKeyValueArrays(Allocator.Temp);
            try
            {
                writer.Write(edits.Length);
                for (int i = 0; i < edits.Length; i++)
                {
                    writer.Write(edits.Keys[i]);
                    writer.Write(edits.Values[i]);
                }
            }
            finally { edits.Dispose(); }
            writer.Write(chunk.Objects.Length);
            for (int i = 0; i < chunk.Objects.Length; i++)
            {
                ObjectInstInfo obj = chunk.Objects[i];
                writer.Write(obj.PrefabID);
                writer.Write(obj.Position.x);
                writer.Write(obj.Position.y);
                writer.Write(obj.Position.z);
                writer.Write(obj.Amount);
                writer.Write(obj.PrimaryIdx);
                writer.Write(obj.SpawnConfig);
                writer.Write(obj.BaseLevel);
                writer.Write(obj.Levels);
                writer.Write((byte)obj.SecondaryCount);
                for (int j = 0; j < obj.SecondaryCount; j++) writer.Write((int)obj.SecondaryIdxs[j]);
            }
            return stream.ToArray();
        }

        public static bool TryApply(ChunkData chunk, byte[] payload) => TryApply(chunk, payload, out _);

        public static unsafe bool TryApply(ChunkData chunk, byte[] payload, out bool terrainChanged)
        {
            terrainChanged = false;
            if (chunk == null || payload == null || payload.Length > MaxBytes) return false;
            using var staged = new ChunkData();
            try
            {
                using var stream = new MemoryStream(payload, false);
                using var reader = new BinaryReader(stream);
                if (reader.ReadInt32() != Magic) return false;
                byte flags = reader.ReadByte();
                if ((flags & ~HeightsFlag) != 0) return false;
                bool heights = (flags & HeightsFlag) != 0;
                if (heights)
                {
                    for (int i = 0; i < ChunkData.TerrainCells; i++)
                    {
                        float height = reader.ReadSingle();
                        if (!math.isfinite(height)) return false;
                        staged.HeightRaw[i] = height;
                    }
                }
                int edits = reader.ReadInt32();
                if (edits < 0 || edits > ChunkData.TerrainCells) return false;
                for (int i = 0; i < edits; i++)
                {
                    int cell = reader.ReadInt32();
                    float height = reader.ReadSingle();
                    if ((uint)cell >= ChunkData.TerrainCells || !math.isfinite(height) ||
                        staged.HeightEdits.ContainsKey(cell) || (heights && height != staged.HeightRaw[cell])) return false;
                    staged.HeightEdits[cell] = height;
                }
                int objects = reader.ReadInt32();
                if (objects < 0 || objects > ChunkData.MaxObjects) return false;
                Span<int> secondaryBuf = stackalloc int[ObjectInstInfo.MaxSecondary];
                for (int i = 0; i < objects; i++)
                {
                    int prefab = reader.ReadInt32();
                    float x = reader.ReadSingle(), y = reader.ReadSingle(), z = reader.ReadSingle();
                    int amount = reader.ReadInt32(), primary = reader.ReadInt32(), spawn = reader.ReadInt32();
                    byte baseLevel = reader.ReadByte(), levels = reader.ReadByte(), secondary = reader.ReadByte();
                    if (!math.isfinite(x) || !math.isfinite(y) || !math.isfinite(z) || secondary > ObjectInstInfo.MaxSecondary) return false;
                    var obj = new ObjectInstInfo(new Vector3(x, y, z), prefab, amount)
                    {
                        PrimaryIdx = primary, SpawnConfig = spawn, BaseLevel = baseLevel, Levels = levels,
                        SecondaryCount = secondary
                    };
                    for (int j = 0; j < secondary; j++)
                    {
                        int sec = reader.ReadInt32();
                        if ((uint)sec >= ChunkData.BuildCells) return false;
                        obj.SecondaryIdxs[j] = (ushort)sec;
                        secondaryBuf[j] = sec;
                    }
                    if (!staged.TryAddObject(primary, in obj, secondaryBuf[..secondary], levels, baseLevel)) return false;
                }
                if (stream.Position != stream.Length) return false;
                chunk.ClearObjects();
                var staging = staged.HeightEdits.GetKeyValueArrays(Allocator.Temp);
                try
                {
                    if (heights)
                    {
                        chunk.HeightEdits.Clear();
                        for (int i = 0; i < ChunkData.TerrainCells; i++) chunk.HeightRaw[i] = staged.HeightRaw[i];
                        for (int i = 0; i < staging.Length; i++) chunk.RestoreHeight(staging.Keys[i], staging.Values[i]);
                        chunk.WaterRingStamp = 0;
                        terrainChanged = true;
                    }
                    else
                    {
                        for (int i = 0; i < staging.Length; i++)
                        {
                            int cell = staging.Keys[i];
                            if (chunk.HeightRaw[cell] == staging.Values[i] && chunk.HeightEdits.ContainsKey(cell)) continue;
                            chunk.RestoreHeight(cell, staging.Values[i]);
                            terrainChanged = true;
                        }
                    }
                }
                finally { staging.Dispose(); }
                Span<int> secondaryBuf = stackalloc int[ObjectInstInfo.MaxSecondary];
                for (int i = 0; i < staged.Objects.Length; i++)
                {
                    ObjectInstInfo obj = staged.Objects[i];
                    for (int j = 0; j < obj.SecondaryCount; j++) secondaryBuf[j] = obj.SecondaryIdxs[j];
                    chunk.TryAddObject(obj.PrimaryIdx, in obj, secondaryBuf[..obj.SecondaryCount], obj.Levels, obj.BaseLevel);
                }
                return true;
            }
            catch (IOException) { return false; }
        }
    }
}
