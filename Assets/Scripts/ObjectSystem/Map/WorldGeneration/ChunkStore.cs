using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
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
        private const int Format = 17;
        private const int AppearanceFormat = 17;
        private const int MinFormat = 8;
        private const int RavineFormat = 5;
        private const int HumusFormat = 7;
        private const int TreeSeedFormat = 9;
        // Files before it hold heights of the terrain before the massifs, the ravine ridge, the large scale, the oceans and the local relief.
        public const int TerrainFormat = 15;
        private const int MaxTreeSeedSpecies = 64;
        private const float MaxTreeSeeds = 1e6f;
        public const float MaxSoilEnergy = 1e7f;
        public const float MaxCorpseEnergy = 1e6f;
        private const int MaxPayloadCodons = 96;
        private const int ReadBufferBytes = 1 << 16;
        public const long MaxFileBytes = 80L + ChunkData.MaxObjects * 65L + ChunkData.TerrainCells * (8L + 32L + 2L * MaxPayloadCodons) + SoilGrid.Cells * (4L + 1L) + MaxTreeSeedSpecies * 8L;

        private struct ReadResult
        {
            public int Format;
            public byte DetailLevel;
            public int ErosionEpoch;
            public long LastTick;
            public long ObjectTick;
            public bool HasClocks;
            public ChunkEcology Ecology;
        }

        private string _directory;
        private string evictionDirectory;
        private bool hasEvictions;

        internal void BeginSession() => evictionDirectory = Path.Combine(_directory, Guid.NewGuid().ToString("N"));

        // Eviction makes data available to this session without advancing the durable world.
        // MapGenerator suspends dirty eviction while these files belong to a checkpoint.
        internal void StageEvictions(string stage)
        {
            if (!hasEvictions) return;
            foreach (string file in Directory.EnumerateFiles(evictionDirectory, "*.chunk"))
            {
                string target = Path.Combine(stage, Path.GetFileName(file));
                if (!File.Exists(target)) File.Copy(file, target);
            }
        }

        internal void CommitEvictions()
        {
            if (!hasEvictions) return;
            hasEvictions = false;
            string previous = evictionDirectory;
            BeginSession();
            try { Directory.Delete(previous, true); }
            catch (Exception ex) { RavineLog.Warning($"Chunk eviction cleanup failed: {ex.Message}"); }
        }

        private string ReadPath(long key)
        {
            string path = PathOf(key);
            if (!hasEvictions) return path;
            string latest = Path.Combine(evictionDirectory, Path.GetFileName(path));
            return File.Exists(latest) ? latest : path;
        }

        private readonly int _seed;
        private readonly RavineProfile _ravine;
        private readonly List<ObjectInstInfo> _infos = new(64);
        private readonly List<int> _editCells = new(16);
        private readonly List<float> _editHeights = new(16);
        private readonly List<float> _rises = new(64);
        private readonly ChunkImages _single = new();
        private readonly MemoryStream _singleStream = new(1024);
        private readonly BinaryWriter _singleWriter;
        private readonly object _ioGate = new();
        private readonly HashSet<long> _unreadable = new();
        private readonly HashSet<long> _inFlight = new();
        private readonly HashSet<long> _superseded = new();

        private ChunkStore(string directory, int seed, RavineProfile ravine)
        {
            _directory = directory;
            _seed = seed;
            _ravine = ravine;
            _singleWriter = new BinaryWriter(_singleStream, Encoding.UTF8, true);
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

        // Either ready bytes or a row of images the worker encodes.
        public readonly struct Capture
        {
            public readonly long Key;
            public readonly byte[] Data;
            public readonly ChunkImages Images;
            public readonly int Row;

            public Capture(long key, byte[] data)
            {
                Key = key;
                Data = data;
                Images = null;
                Row = 0;
            }

            public Capture(long key, ChunkImages images, int row)
            {
                Key = key;
                Data = null;
                Images = images;
                Row = row;
            }
        }

        // Main thread only: uses the single-write buffers of the store.
        public bool TrySave(long chunkKey, ChunkData chunk)
        {
            lock (_ioGate)
                if (_unreadable.Contains(chunkKey)) return false;
            EncodeSingle(chunkKey, chunk);
            lock (_ioGate)
            {
                try
                {
                    string path = PathOf(chunkKey);
                    if (evictionDirectory != null)
                    {
                        Directory.CreateDirectory(evictionDirectory);
                        path = Path.Combine(evictionDirectory, Path.GetFileName(path));
                    }
                    AtomicFile.WriteAllBytes(path, _singleStream.GetBuffer(), (int)_singleStream.Length);
                    if (evictionDirectory != null) hasEvictions = true;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    RavineLog.Warning($"[ChunkStore] Save failed for chunk {chunkKey}: {e}");
                    return false;
                }
                if (_inFlight.Contains(chunkKey)) _superseded.Add(chunkKey);
            }
            return true;
        }

        public void BeginWrites(List<Capture> captures)
        {
            lock (_ioGate)
            {
                for (int i = 0; i < captures.Count; i++)
                {
                    _inFlight.Add(captures[i].Key);
                    _superseded.Remove(captures[i].Key);
                }
            }
        }

        // Keys join committed only with positive evidence: written, or superseded by a newer synchronous write.
        // A key that failed or was never reached joins failed; no key stays in flight.
        public void WriteCaptured(List<Capture> captures, List<long> failed, ICollection<long> committed = null, string stage = null)
        {
            int visited = 0;
            using var stream = new MemoryStream(1 << 14);
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            try
            {
                for (; visited < captures.Count; visited++)
                {
                    Capture capture = captures[visited];
                    byte[] data = capture.Data;
                    int length = data?.Length ?? 0;
                    if (data == null)
                    {
                        stream.SetLength(0);
                        Encode(writer, capture.Images, capture.Row);
                        data = stream.GetBuffer();
                        length = (int)stream.Length;
                    }
                    lock (_ioGate)
                    {
                        try
                        {
                            if (_unreadable.Contains(capture.Key)) throw new IOException("Unreadable chunk");
                            if (!_superseded.Remove(capture.Key))
                            {
                                string path = PathOf(capture.Key);
                                if (stage != null) path = Path.Combine(stage, Path.GetFileName(path));
                                AtomicFile.WriteAllBytes(path, data, length);
                            }
                            committed?.Add(capture.Key);
                        }
                        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                        {
                            failed.Add(capture.Key);
                        }
                        finally
                        {
                            _inFlight.Remove(capture.Key);
                        }
                    }
                }
            }
            finally
            {
                if (visited < captures.Count)
                {
                    lock (_ioGate)
                    {
                        for (int i = visited; i < captures.Count; i++)
                        {
                            failed.Add(captures[i].Key);
                            _inFlight.Remove(captures[i].Key);
                            _superseded.Remove(captures[i].Key);
                        }
                    }
                }
            }
        }

        // Main thread only: it uses the buffers of the store.
        public byte[] Serialize(long chunkKey, ChunkData chunk)
        {
            EncodeSingle(chunkKey, chunk);
            return _singleStream.ToArray();
        }

        private void EncodeSingle(long chunkKey, ChunkData chunk)
        {
            _single.Clear();
            _singleStream.SetLength(0);
            Encode(_singleWriter, _single, _single.Add(chunkKey, chunk));
        }

        private void Encode(BinaryWriter writer, ChunkImages images, int row)
        {
            writer.Write(Magic);
            writer.Write(Format);
            writer.Write(_seed);
            images.Write(writer, row);
            writer.Flush();
        }

        public int PeekErosionEpoch(long chunkKey)
        {
            string path = ReadPath(chunkKey);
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

        public bool TryRestore(long chunkKey, ChunkData chunk, long worldTick = 0L, ObjectInfoRegistry catalog = null,
            bool alignNaturalObjects = false, float dryHeight = float.NegativeInfinity)
        {
            string path = ReadPath(chunkKey);
            if (!File.Exists(path)) return false;
            if (!TryRead(path, chunkKey, catalog, out ReadResult read))
            {
                lock (_ioGate) _unreadable.Add(chunkKey);
                return false;
            }
            lock (_ioGate) _unreadable.Remove(chunkKey);

            chunk.ClearObjects();

            if (alignNaturalObjects && read.Format < TerrainFormat) MoveToNewTerrain(chunk, catalog, dryHeight);

            for (int i = 0; i < _editCells.Count; i++)
                chunk.RestoreHeight(_editCells[i], _editHeights[i]);

            int failed = 0;
            for (int i = 0; i < _infos.Count; i++)
            {
                ObjectInstInfo info = _infos[i];
                if (alignNaturalObjects && info.BaseLevel == 0 && IsNatural(in info, catalog))
                    info.Position.y = chunk.HeightRaw[MapGenerator.TerrainIdxOfBuild(info.PrimaryIdx)];
                if (!ApplyObject(chunk, info)) failed++;
            }

            chunk.Ecology = read.Ecology;
            if (read.Ecology?.Compaction != null) chunk.RestoreCompaction(read.Ecology.Compaction);
            chunk.EcologyPending = read.Ecology != null;
            chunk.EcologyDirty = false;
            chunk.CommitRestore(read.DetailLevel);
            chunk.ErosionEpoch = read.ErosionEpoch;
            chunk.LastTick = read.LastTick;
            chunk.ObjectTick = read.HasClocks ? read.ObjectTick : worldTick;

            if (failed > 0)
                RavineLog.Warning($"[ChunkStore] Chunk {chunkKey}: {failed} objects were not restored");
            return true;
        }

        private static bool IsNatural(in ObjectInstInfo info, ObjectInfoRegistry catalog)
        {
            if (info.SpawnConfig >= 0) return true;
            ObjectInfo kind = catalog?.Get(info.PrefabID);
            return kind != null && kind.IsFood && kind.BehaviourType == BehaviourType.NAL;
        }

        // The ground under an old file has another shape now. Everything placed by hand moves by one whole step,
        // so a building keeps its form, its ground edits and its place on the integer height grid.
        private void MoveToNewTerrain(ChunkData chunk, ObjectInfoRegistry catalog, float dryHeight)
        {
            if (_infos.Count == 0 && _editCells.Count == 0) return;

            _rises.Clear();
            float lowest = float.PositiveInfinity;
            for (int i = 0; i < _infos.Count; i++)
            {
                ObjectInstInfo info = _infos[i];
                if (info.BaseLevel != 0 || IsNatural(in info, catalog)) continue;
                _rises.Add(chunk.HeightRaw[MapGenerator.TerrainIdxOfBuild(info.PrimaryIdx)] - info.Position.y);
                lowest = math.min(lowest, info.Position.y);
            }

            // Ground edits without a building on them belong to a slope that is gone.
            if (_rises.Count == 0)
            {
                _editCells.Clear();
                _editHeights.Clear();
                return;
            }

            _rises.Sort();
            float rise = math.round(_rises[_rises.Count / 2]);
            if (lowest + rise < dryHeight) rise = math.ceil(dryHeight - lowest);

            for (int i = 0; i < _editHeights.Count; i++) _editHeights[i] += rise;
            for (int i = 0; i < _infos.Count; i++)
            {
                ObjectInstInfo info = _infos[i];
                info.Position.y += rise;
                _infos[i] = info;
            }
        }

        private string PathOf(long chunkKey) =>
            Path.Combine(_directory, $"{Position2Int.GetX(chunkKey)}_{Position2Int.GetY(chunkKey)}.chunk");

        private static unsafe bool ApplyObject(ChunkData chunk, ObjectInstInfo info)
        {
            Span<int> secondary = stackalloc int[ObjectInstInfo.MaxSecondary];
            for (int k = 0; k < info.SecondaryCount; k++) secondary[k] = info.SecondaryIdxs[k];
            return chunk.TryAddObject(info.PrimaryIdx, in info, secondary[..info.SecondaryCount], info.Levels, info.BaseLevel);
        }

        private static bool TryReadEcology(BinaryReader reader, int format, out ChunkEcology ecology)
        {
            ecology = null;
            try
            {
                float fertility = reader.ReadSingle();
                float depletion = reader.ReadSingle();
                if (!math.isfinite(fertility) || fertility < -1f || !math.isfinite(depletion) || depletion < 0f || depletion > 1f) return false;

                if (!ReadHumusAndCompaction(reader, format, out float soilEnergy, out float[] humus, out byte[] compaction)) return false;

                var result = new ChunkEcology { Fertility = fertility, Depletion = depletion, SoilEnergy = soilEnergy, Humus = humus, Compaction = compaction };
                if (!ReadCorpses(reader, result.Corpses)) return false;
                if (format >= TreeSeedFormat && !ReadTreeSeeds(reader, out result.TreeSeeds)) return false;

                ecology = result;
                return true;
            }
            catch (IOException) { return false; }
        }

        private static bool ReadHumusAndCompaction(BinaryReader reader, int format, out float soilEnergy, out float[] humus, out byte[] compaction)
        {
            soilEnergy = 0f;
            humus = new float[SoilGrid.Cells];
            compaction = null;
            if (format >= HumusFormat)
            {
                if (reader.BaseStream.Length - reader.BaseStream.Position < SoilGrid.Cells * (4L + 1L)) return false;
                for (int i = 0; i < SoilGrid.Cells; i++)
                {
                    float cell = reader.ReadSingle();
                    if (!math.isfinite(cell) || cell < 0f || cell > MaxSoilEnergy) return false;
                    humus[i] = cell;
                    soilEnergy += cell;
                }
                if (soilEnergy > MaxSoilEnergy) return false;
                compaction = reader.ReadBytes(SoilGrid.Cells);
                return compaction.Length == SoilGrid.Cells;
            }

            soilEnergy = reader.ReadSingle();
            if (!math.isfinite(soilEnergy) || soilEnergy < 0f || soilEnergy > MaxSoilEnergy) return false;
            float share = soilEnergy / SoilGrid.Cells;
            for (int i = 0; i < SoilGrid.Cells; i++) humus[i] = share;
            return true;
        }

        private static bool ReadCorpses(BinaryReader reader, List<ChunkCorpse> corpses)
        {
            int corpseCount = reader.ReadInt32();
            if (corpseCount < 0 || corpseCount > ChunkData.TerrainCells ||
                reader.BaseStream.Length - reader.BaseStream.Position < (long)corpseCount * 32L) return false;

            if (corpseCount == 0) return true;
            Span<uint> seen = stackalloc uint[(ChunkData.TerrainCells + 31) / 32];
            seen.Clear();
            for (int i = 0; i < corpseCount; i++)
            {
                var corpse = new ChunkCorpse
                {
                    Cell = reader.ReadInt32(), Energy = reader.ReadSingle(), TabooColony = reader.ReadInt32(),
                    StrainId = reader.ReadUInt64(), LineageId = reader.ReadUInt64()
                };
                int codonCount = reader.ReadInt32();
                if ((uint)corpse.Cell >= ChunkData.TerrainCells ||
                    !math.isfinite(corpse.Energy) || corpse.Energy <= 0f || corpse.Energy > MaxCorpseEnergy || codonCount < 0 || codonCount > MaxPayloadCodons ||
                    reader.BaseStream.Length - reader.BaseStream.Position < codonCount * 2L) return false;
                ref uint word = ref seen[corpse.Cell >> 5];
                uint bit = 1u << (corpse.Cell & 31);
                if ((word & bit) != 0) return false;
                word |= bit;
                if (codonCount > 0)
                {
                    corpse.Codons = new ushort[codonCount];
                    for (int j = 0; j < codonCount; j++) corpse.Codons[j] = reader.ReadUInt16();
                }
                corpses.Add(corpse);
            }
            return true;
        }

        private static bool ReadTreeSeeds(BinaryReader reader, out TreeSeedCount[] treeSeeds)
        {
            treeSeeds = null;
            int seedSpecies = reader.ReadInt32();
            if (seedSpecies < 0 || seedSpecies > MaxTreeSeedSpecies || reader.BaseStream.Length - reader.BaseStream.Position < seedSpecies * 8L) return false;
            if (seedSpecies > 0) treeSeeds = new TreeSeedCount[seedSpecies];
            for (int i = 0; i < seedSpecies; i++)
            {
                var seeds = new TreeSeedCount { Sapling = reader.ReadInt32(), Seeds = reader.ReadSingle() };
                if (!math.isfinite(seeds.Seeds) || seeds.Seeds < 0f || seeds.Seeds > MaxTreeSeeds) return false;
                treeSeeds[i] = seeds;
            }
            return true;
        }

        private unsafe bool TryRead(string path, long chunkKey, ObjectInfoRegistry catalog, out ReadResult read)
        {
            _infos.Clear();
            _editCells.Clear();
            _editHeights.Clear();
            read = new ReadResult { ErosionEpoch = 1 };

            try
            {
                if (new FileInfo(path).Length > MaxFileBytes)
                {
                    RavineLog.Warning($"[ChunkStore] Chunk {chunkKey}: file is larger than {MaxFileBytes} bytes, file ignored");
                    return false;
                }

                using (var reader = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, ReadBufferBytes)))
                {
                    int magic = reader.ReadInt32();
                    int format = reader.ReadInt32();
                    if (magic != Magic || !Readable(format, chunkKey) || reader.ReadInt32() != _seed || reader.ReadInt64() != chunkKey)
                    {
                        RavineLog.Warning($"[ChunkStore] Chunk {chunkKey}: header mismatch, file ignored");
                        return false;
                    }

                    read.Format = format;
                    read.DetailLevel = reader.ReadByte();
                    if (format >= 4)
                    {
                        read.ErosionEpoch = Math.Max(reader.ReadInt32(), 1);
                        read.LastTick = reader.ReadInt64();
                        read.ObjectTick = reader.ReadInt64();
                        read.HasClocks = true;
                    }

                    int count = reader.ReadInt32();
                    if (count < 0 || count > ChunkData.MaxObjects) return false;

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
                        ushort appearance = format >= AppearanceFormat ? reader.ReadUInt16() : (ushort)0;

                        if (primary < 0 || primary >= ChunkData.BuildCells) return false;
                        if (levels < 1 || secondaryCount > ObjectInstInfo.MaxSecondary) return false;
                        if (baseLevel + levels > ObjectInfo.MaxLevels) return false;
                        if (!math.isfinite(x) || !math.isfinite(y) || !math.isfinite(z))
                        {
                            RavineLog.Warning($"[ChunkStore] Chunk {chunkKey}: object position is not finite, file ignored");
                            return false;
                        }

                        ObjectInfo objectInfo = catalog?.Get(prefab);
                        if (amount == 0 && objectInfo != null && objectInfo.IsFood && objectInfo.InventoryItemInfo != null)
                            amount = objectInfo.DefaultAmount;

                        var info = new ObjectInstInfo(new Vector3(x, y, z), prefab, amount);
                        info.PrimaryIdx = primary;
                        info.SpawnConfig = spawnConfig;
                        info.AppearanceId = catalog == null ? appearance : ConstructionAppearanceCatalog.ResolveId(objectInfo, appearance);
                        info.SecondaryCount = (byte)secondaryCount;
                        info.BaseLevel = (byte)baseLevel;
                        info.Levels = (byte)levels;
                        for (int k = 0; k < secondaryCount; k++)
                        {
                            int sec = reader.ReadInt32();
                            if ((uint)sec >= ChunkData.BuildCells) return false;
                            info.SecondaryIdxs[k] = (ushort)sec;
                        }

                        if (catalog != null && objectInfo == null)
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
                        if (editCount < 0 || editCount > ChunkData.TerrainCells) return false;

                        for (int i = 0; i < editCount; i++)
                        {
                            int cell = reader.ReadInt32();
                            float height = reader.ReadSingle();
                            if (cell < 0 || cell >= ChunkData.TerrainCells) return false;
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
                        if (TryReadEcology(reader, format, out ChunkEcology ecology)) read.Ecology = ecology;
                        else RavineLog.Warning($"[ChunkStore] Chunk {chunkKey}: ecology record is invalid, objects and terrain edits restored without it");
                    }
                }
                return true;
            }
            catch (IOException e)
            {
                RavineLog.Warning($"[ChunkStore] Read failed for chunk {chunkKey}: {e}");
                return false;
            }
        }
    }
}
