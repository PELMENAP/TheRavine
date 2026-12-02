using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.ObjectControl;

namespace TheRavine.Generator
{
    public sealed class ChunkStore
    {
        private const int Magic  = 0x4B435652;
        private const int Format = 6;
        private const int MinFormat = 1;
        private const int RavineFormat = 5;
        private const int MaxPayloadCodons = 96;
        private const long MaxFileBytes = 80L + ChunkData.TotalCells * (64L + 8L + 32L + 2L * MaxPayloadCodons);

        private string _directory;
        private readonly int _seed;
        private readonly RavineProfile _ravine;
        private readonly List<ObjectInstInfo> _infos = new(64);
        private readonly List<int> _editCells = new(16);
        private readonly List<float> _editHeights = new(16);
        private byte _detailLevel;
        private int _erosionEpoch;
        private long _lastTick;
        private long _objectTick;
        private bool _hasClocks;
        private ChunkEcology _ecology;

        private ChunkStore(string directory, int seed, RavineProfile ravine)
        {
            _directory = directory;
            _seed = seed;
            _ravine = ravine;
        }

        public static ChunkStore ForWorld(string worldId, int seed, RavineProfile ravine = default)
        {
            string directory = DirectoryFor(worldId);
            Directory.CreateDirectory(directory);
            return new ChunkStore(directory, seed, ravine);
        }

        private bool Readable(int format, long chunkKey)
        {
            if (format < MinFormat || format > Format) return false;
            if (format >= RavineFormat) return true;

            float z0 = Position2Int.GetY(chunkKey) * (float)MapGenerator.chunkSize;
            return _ravine.ElevationRange(z0, z0 + MapGenerator.chunkSize).y <= 0f;
        }

        public static string DirectoryFor(string worldId) =>
            Path.Combine(WorldRegistry.GetWorldDirectory(worldId), "chunks");

        public void Rebind(string worldId)
        {
            _directory = DirectoryFor(worldId);
            Directory.CreateDirectory(_directory);
        }

        public bool TrySave(long chunkKey, ChunkData chunk)
        {
            string path = PathOf(chunkKey);

            try
            {
                AtomicFile.Write(path, stream =>
                {
                    using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
                    writer.Write(Magic);
                    writer.Write(Format);
                    writer.Write(_seed);
                    writer.Write(chunkKey);
                    writer.Write(chunk.DetailLevel);
                    writer.Write(chunk.ErosionEpoch);
                    writer.Write(chunk.LastTick);
                    writer.Write(chunk.ObjectTick);
                    writer.Write(chunk.Objects.Length);

                    for (int i = 0; i < chunk.Objects.Length; i++)
                        WriteObject(writer, chunk, chunk.Objects[i]);

                    var edits = chunk.HeightEdits.GetKeyValueArrays(Allocator.Temp);
                    writer.Write(edits.Length);
                    for (int i = 0; i < edits.Length; i++)
                    {
                        writer.Write(edits.Keys[i]);
                        writer.Write(edits.Values[i]);
                    }
                    edits.Dispose();
                    var ecology = chunk.Ecology;
                    writer.Write(ecology?.Fertility ?? -1f);
                    writer.Write(ecology?.Depletion ?? 0f);
                    writer.Write(ecology?.SoilEnergy ?? 0f);
                    int corpses = ecology?.Corpses.Count ?? 0;
                    writer.Write(corpses);
                    for (int i = 0; i < corpses; i++)
                    {
                        var corpse = ecology.Corpses[i];
                        writer.Write(corpse.Cell);
                        writer.Write(corpse.Energy);
                        writer.Write(corpse.TabooColony);
                        writer.Write(corpse.StrainId);
                        writer.Write(corpse.LineageId);
                        int count = corpse.Codons?.Length ?? 0;
                        writer.Write(count);
                        for (int j = 0; j < count; j++) writer.Write(corpse.Codons[j]);
                    }
                });

                return true;
            }
            catch (IOException e)
            {
                RavineLog.Warning($"[ChunkStore] Save failed for chunk {chunkKey}: {e.Message}");
                return false;
            }
        }

        public int PeekErosionEpoch(long chunkKey)
        {
            string path = PathOf(chunkKey);
            if (!File.Exists(path)) return 0;

            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var reader = new BinaryReader(stream))
                {
                    if (reader.ReadInt32() != Magic) return 0;

                    int format = reader.ReadInt32();
                    if (!Readable(format, chunkKey) || reader.ReadInt32() != _seed || reader.ReadInt64() != chunkKey) return 0;

                    reader.ReadByte();
                    return format >= 4 ? Math.Max(reader.ReadInt32(), 1) : 1;
                }
            }
            catch (IOException)
            {
                return 0;
            }
        }

        public bool TryRestore(long chunkKey, ChunkData chunk, long worldTick = 0L, ObjectInfoRegistry catalog = null)
        {
            string path = PathOf(chunkKey);
            if (!File.Exists(path) || !TryRead(path, chunkKey, catalog)) return false;

            chunk.ClearObjects();

            int failed = 0;
            for (int i = 0; i < _infos.Count; i++)
                if (!ApplyObject(chunk, _infos[i])) failed++;

            for (int i = 0; i < _editCells.Count; i++)
                chunk.RestoreHeight(_editCells[i], _editHeights[i]);

            chunk.Ecology = _ecology;
            chunk.EcologyPending = _ecology != null;
            chunk.EcologyDirty = false;
            chunk.CommitRestore(_detailLevel);
            chunk.ErosionEpoch = _erosionEpoch;
            chunk.LastTick = _lastTick;
            chunk.ObjectTick = _hasClocks ? _objectTick : worldTick;

            if (failed > 0)
                RavineLog.Warning($"[ChunkStore] Chunk {chunkKey}: {failed} objects were not restored");
            return true;
        }

        private string PathOf(long chunkKey) =>
            Path.Combine(_directory, $"{Position2Int.GetX(chunkKey)}_{Position2Int.GetY(chunkKey)}.chunk");

        private static unsafe void WriteObject(BinaryWriter writer, ChunkData chunk, ObjectInstInfo obj)
        {
            writer.Write(obj.PrefabID);
            writer.Write(obj.Position.x);
            writer.Write(obj.Position.y);
            writer.Write(obj.Position.z);
            writer.Write(obj.Amount);
            writer.Write(obj.PrimaryIdx);
            writer.Write(obj.SpawnConfig);
            writer.Write(obj.BaseLevel);
            writer.Write((byte)Math.Max((int)obj.Levels, 1));
            writer.Write((byte)obj.SecondaryCount);

            for (int k = 0; k < obj.SecondaryCount; k++)
                writer.Write(obj.SecondaryIdxs[k]);
        }

        private static unsafe bool ApplyObject(ChunkData chunk, ObjectInstInfo info) =>
            chunk.TryAddObject(info.PrimaryIdx, in info, new ReadOnlySpan<int>(info.SecondaryIdxs, info.SecondaryCount), info.Levels, info.BaseLevel);

        private unsafe bool TryRead(string path, long chunkKey, ObjectInfoRegistry catalog)
        {
            _infos.Clear();
            _editCells.Clear();
            _editHeights.Clear();
            _erosionEpoch = 1;
            _lastTick = 0L;
            _objectTick = 0L;
            _hasClocks = false;
            _ecology = null;

            try
            {
                if (new FileInfo(path).Length > MaxFileBytes)
                {
                    RavineLog.Warning($"[ChunkStore] Chunk {chunkKey}: file is larger than {MaxFileBytes} bytes, file ignored");
                    return false;
                }

                using (var reader = new BinaryReader(new MemoryStream(File.ReadAllBytes(path))))
                {
                    int magic = reader.ReadInt32();
                    int format = reader.ReadInt32();
                    if (magic != Magic || !Readable(format, chunkKey) || reader.ReadInt32() != _seed || reader.ReadInt64() != chunkKey)
                    {
                        RavineLog.Warning($"[ChunkStore] Chunk {chunkKey}: header mismatch, file ignored");
                        return false;
                    }

                    _detailLevel = reader.ReadByte();
                    if (format >= 4)
                    {
                        _erosionEpoch = Math.Max(reader.ReadInt32(), 1);
                        _lastTick = reader.ReadInt64();
                        _objectTick = reader.ReadInt64();
                        _hasClocks = true;
                    }

                    int count = reader.ReadInt32();
                    if (count < 0 || count > ChunkData.TotalCells) return false;

                    int unknown = 0;

                    for (int i = 0; i < count; i++)
                    {
                        int prefab = reader.ReadInt32();
                        float x = reader.ReadSingle();
                        float y = reader.ReadSingle();
                        float z = reader.ReadSingle();
                        int amount = reader.ReadInt32();
                        int primary = reader.ReadInt32();
                        int spawnConfig = reader.ReadInt32();
                        int baseLevel = format >= 2 ? reader.ReadByte() : 0;
                        int levels = reader.ReadByte();
                        int secondaryCount = reader.ReadByte();

                        if (primary < 0 || primary >= ChunkData.TotalCells) return false;
                        if (levels < 1 || secondaryCount > ObjectInstInfo.MaxSecondary) return false;
                        if (baseLevel + levels > ObjectInfo.MaxLevels) return false;
                        if (!math.isfinite(x) || !math.isfinite(y) || !math.isfinite(z))
                        {
                            RavineLog.Warning($"[ChunkStore] Chunk {chunkKey}: object position is not finite, file ignored");
                            return false;
                        }

                        var info = new ObjectInstInfo(new Vector3(x, y, z), prefab, amount);
                        info.PrimaryIdx = primary;
                        info.SpawnConfig = spawnConfig;
                        info.SecondaryCount = secondaryCount;
                        info.BaseLevel = (byte)baseLevel;
                        info.Levels = (byte)levels;
                        for (int k = 0; k < secondaryCount; k++)
                            info.SecondaryIdxs[k] = reader.ReadInt32();

                        if (catalog != null && catalog.Get(prefab) == null)
                        {
                            unknown++;
                            continue;
                        }

                        _infos.Add(info);
                    }

                    if (unknown > 0)
                        RavineLog.Warning($"[ChunkStore] Chunk {chunkKey}: {unknown} objects with ids missing from the catalog were skipped");

                    if (format >= 3)
                    {
                        int editCount = reader.ReadInt32();
                        if (editCount < 0 || editCount > ChunkData.TotalCells) return false;

                        for (int i = 0; i < editCount; i++)
                        {
                            int cell = reader.ReadInt32();
                            float height = reader.ReadSingle();
                            if (cell < 0 || cell >= ChunkData.TotalCells) return false;
                            if (!math.isfinite(height))
                            {
                                RavineLog.Warning($"[ChunkStore] Chunk {chunkKey}: terrain edit height is not finite, file ignored");
                                return false;
                            }

                            _editCells.Add(cell);
                            _editHeights.Add(height);
                        }
                    }

                    if (format >= 6)
                    {
                        float fertility = reader.ReadSingle();
                        float depletion = reader.ReadSingle();
                        float soilEnergy = reader.ReadSingle();
                        int corpseCount = reader.ReadInt32();
                        if (!math.isfinite(fertility) || fertility < -1f || !math.isfinite(depletion) ||
                            depletion < 0f || depletion > 1f || !math.isfinite(soilEnergy) || soilEnergy < 0f ||
                            corpseCount < 0 || corpseCount > ChunkData.TotalCells ||
                            reader.BaseStream.Length - reader.BaseStream.Position < (long)corpseCount * 32L) return false;

                        var ecology = new ChunkEcology { Fertility = fertility, Depletion = depletion, SoilEnergy = soilEnergy };
                        var seen = new bool[ChunkData.TotalCells];
                        for (int i = 0; i < corpseCount; i++)
                        {
                            var corpse = new ChunkCorpse
                            {
                                Cell = reader.ReadInt32(), Energy = reader.ReadSingle(), TabooColony = reader.ReadInt32(),
                                StrainId = reader.ReadUInt64(), LineageId = reader.ReadUInt64()
                            };
                            int codonCount = reader.ReadInt32();
                            if ((uint)corpse.Cell >= ChunkData.TotalCells || seen[corpse.Cell] ||
                                !math.isfinite(corpse.Energy) || corpse.Energy <= 0f || codonCount < 0 || codonCount > MaxPayloadCodons ||
                                reader.BaseStream.Length - reader.BaseStream.Position < codonCount * 2L) return false;
                            seen[corpse.Cell] = true;
                            if (codonCount > 0)
                            {
                                corpse.Codons = new ushort[codonCount];
                                for (int j = 0; j < codonCount; j++) corpse.Codons[j] = reader.ReadUInt16();
                            }
                            ecology.Corpses.Add(corpse);
                        }
                        _ecology = ecology;
                    }
                }
                return true;
            }
            catch (IOException e)
            {
                RavineLog.Warning($"[ChunkStore] Read failed for chunk {chunkKey}: {e.Message}");
                return false;
            }
        }
    }

    public static class ChunkSnapshotCodec
    {
        private const int Magic = 0x53565243;
        public const int MaxBytes = 4 + ChunkData.TotalCells * (4 + 8 + ObjectInfo.MaxLevels * 64) + 8;

        public static unsafe byte[] Capture(ChunkData chunk)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(Magic);
            for (int i = 0; i < ChunkData.TotalCells; i++) writer.Write(chunk.HeightRaw[i]);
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
                for (int j = 0; j < obj.SecondaryCount; j++) writer.Write(obj.SecondaryIdxs[j]);
            }
            return stream.ToArray();
        }

        public static unsafe bool TryApply(ChunkData chunk, byte[] payload)
        {
            if (chunk == null || payload == null || payload.Length > MaxBytes) return false;
            using var staged = new ChunkData();
            try
            {
                using var stream = new MemoryStream(payload, false);
                using var reader = new BinaryReader(stream);
                if (reader.ReadInt32() != Magic) return false;
                for (int i = 0; i < ChunkData.TotalCells; i++)
                {
                    float height = reader.ReadSingle();
                    if (!math.isfinite(height)) return false;
                    staged.HeightRaw[i] = height;
                }
                int edits = reader.ReadInt32();
                if (edits < 0 || edits > ChunkData.TotalCells) return false;
                for (int i = 0; i < edits; i++)
                {
                    int cell = reader.ReadInt32();
                    float height = reader.ReadSingle();
                    if ((uint)cell >= ChunkData.TotalCells || !math.isfinite(height) ||
                        staged.HeightEdits.ContainsKey(cell) || height != staged.HeightRaw[cell]) return false;
                    staged.HeightEdits[cell] = height;
                }
                int objects = reader.ReadInt32();
                if (objects < 0 || objects > ChunkData.TotalCells * ObjectInfo.MaxLevels) return false;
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
                    for (int j = 0; j < secondary; j++) obj.SecondaryIdxs[j] = reader.ReadInt32();
                    if (!staged.TryAddObject(primary, in obj, new ReadOnlySpan<int>(obj.SecondaryIdxs, secondary), levels, baseLevel)) return false;
                }
                if (stream.Position != stream.Length) return false;
                chunk.ClearObjects();
                chunk.HeightEdits.Clear();
                for (int i = 0; i < ChunkData.TotalCells; i++) chunk.HeightRaw[i] = staged.HeightRaw[i];
                var heights = staged.HeightEdits.GetKeyValueArrays(Allocator.Temp);
                try
                {
                    for (int i = 0; i < heights.Length; i++) chunk.RestoreHeight(heights.Keys[i], heights.Values[i]);
                }
                finally { heights.Dispose(); }
                for (int i = 0; i < staged.Objects.Length; i++)
                {
                    ObjectInstInfo obj = staged.Objects[i];
                    chunk.TryAddObject(obj.PrimaryIdx, in obj, new ReadOnlySpan<int>(obj.SecondaryIdxs, obj.SecondaryCount), obj.Levels, obj.BaseLevel);
                }
                chunk.WaterRingStamp = 0;
                return true;
            }
            catch (IOException) { return false; }
        }
    }
}
