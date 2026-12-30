using System;
using System.IO;
using Unity.Mathematics;
using UnityEngine;

namespace TheRavine.Generator
{
    public static class ChunkSnapshotCodec
    {
        private const int Magic = 0x53565243;
        private const byte HeightsFlag = 1;
        private const byte AppearanceFlag = 2;
        public const int MaxBytes = 4 + 1 + ChunkData.TerrainCells * (4 + 8) + ChunkData.MaxObjects * 65 + 8;

        public static byte[] Capture(ChunkData chunk, bool includeHeights = true)
        {
            using var stream = new MemoryStream(includeHeights ? ChunkData.TerrainCells * sizeof(float) + 1024 : 1024);
            using var writer = new BinaryWriter(stream);
            Write(writer, chunk, includeHeights);
            return stream.ToArray();
        }

        internal static unsafe void Write(BinaryWriter writer, ChunkData chunk, bool includeHeights)
        {
            writer.Write(Magic);
            writer.Write((byte)(AppearanceFlag | (includeHeights ? HeightsFlag : 0)));
            if (includeHeights)
                for (int i = 0; i < ChunkData.TerrainCells; i++) writer.Write(chunk.HeightRaw[i]);
            writer.Write(chunk.HeightEdits.Count);
            foreach (var edit in chunk.HeightEdits)
            {
                writer.Write(edit.Key);
                writer.Write(edit.Value);
            }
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
                writer.Write(obj.AppearanceId);
                for (int j = 0; j < obj.SecondaryCount; j++) writer.Write((int)obj.SecondaryIdxs[j]);
            }
        }

        public static bool TryApply(ChunkData chunk, byte[] payload) => TryApply(chunk, payload, out _);

        public static bool TryApply(ChunkData chunk, byte[] payload, out bool terrainChanged)
        {
            terrainChanged = false;
            if (chunk == null || payload == null || payload.Length > MaxBytes) return false;
            using var staged = new ChunkData();
            return TryApply(chunk, payload, staged, out terrainChanged);
        }

        internal static unsafe bool TryApply(ChunkData chunk, byte[] payload, ChunkData staged, out bool terrainChanged)
        {
            terrainChanged = false;
            if (payload == null || payload.Length > MaxBytes) return false;
            if (staged.Objects.Length != 0) staged.ClearObjects();
            staged.HeightEdits.Clear();
            try
            {
                using var stream = new MemoryStream(payload, false);
                using var reader = new BinaryReader(stream);
                if (reader.ReadInt32() != Magic) return false;
                byte flags = reader.ReadByte();
                if ((flags & ~(HeightsFlag | AppearanceFlag)) != 0) return false;
                bool appearances = (flags & AppearanceFlag) != 0;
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
                        (heights && height != staged.HeightRaw[cell]) || !staged.HeightEdits.TryAdd(cell, height)) return false;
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
                        SecondaryCount = secondary, AppearanceId = appearances ? reader.ReadUInt16() : (ushort)0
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
                if (heights)
                {
                    chunk.HeightEdits.Clear();
                    chunk.HeightRaw.CopyFrom(staged.HeightRaw);
                    chunk.WaterRingStamp = 0;
                    terrainChanged = true;
                }
                foreach (var edit in staged.HeightEdits)
                {
                    int cell = edit.Key;
                    if (!heights && chunk.HeightRaw[cell] == edit.Value && chunk.HeightEdits.ContainsKey(cell)) continue;
                    chunk.RestoreHeight(cell, edit.Value);
                    terrainChanged = true;
                }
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
