using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;

namespace TheRavine.Generator
{
    [Unity.Burst.BurstCompile]
    public sealed class ChunkData : IDisposable
    {
        private const int Size       = MapGenerator.TerrainSide;
        public  const int TerrainCells = Size * Size;
        public  const int BuildCells   = MapGenerator.BuildCells;
        public  const int MaxObjects   = BuildCells * 8;
        public  const byte NotGenerated = byte.MaxValue;

        public NativeArray<float>          HeightRaw;
        public readonly NativeArray<ushort> BiomeMap;
        public NativeArray<int>            Occupancy;
        // How many levels above the ground one are taken in a cell; which ones, only UpperHandles knows.
        public NativeArray<byte>           UpperCount;
        public NativeHashMap<int, int>     UpperHandles;
        public NativeHashMap<int, float>   HeightEdits;
        public NativeList<ObjectInstInfo>  Objects;
        public NativeArray<int>            ElevatedCount;
        private Dictionary<int, BuildingVolume> buildings;
        public NativeArray<byte>           MoveCost;
        public NativeArray<half2>          Climate;
        public NativeArray<float>          RiverBlend;
        public NativeArray<byte>           WaterDistance;
        public float WaterLevelStamp;
        public int   WaterRingStamp;
        public int   WaterHoodVersion;
        public int   WaterHoodMask;

        private static bool[] foodTable = Array.Empty<bool>();

        public static void SetFoodTable(bool[] table) => foodTable = table ?? Array.Empty<bool>();

        private static bool[] gnawTable = Array.Empty<bool>();
        private Dictionary<int, WearMark> wear;

        private struct WearMark
        {
            public float Value;
            public double At;
        }

        // Prefabs a critter can gnaw: wood and stone. Their changes bump GnawRevision.
        public static void SetGnawTable(bool[] table) => gnawTable = table ?? Array.Empty<bool>();

        /// <summary>Bumped when an object marked in the gnaw table is added, removed or cleared.</summary>
        public int GnawRevision { get; private set; }

        private static bool IsGnawPrefab(int prefabId) => (uint)prefabId < (uint)gnawTable.Length && gnawTable[prefabId];

        // Wear of the object whose primary build cell and level these are, 0..1. It leaves with the object.
        public float WearOf(int primaryIdx, int level = 0) =>
            wear != null && wear.TryGetValue(UpperKey(primaryIdx, level), out WearMark mark) ? mark.Value : 0f;

        // The same, with a wound that closes by healPerSecond since the last bite. A worn-out object does not come back.
        public float WearOf(int primaryIdx, float healPerSecond, double now, int level = 0)
        {
            if (wear == null || !wear.TryGetValue(UpperKey(primaryIdx, level), out WearMark mark)) return 0f;
            return mark.Value >= 1f ? mark.Value : math.max(mark.Value - healPerSecond * (float)math.max(now - mark.At, 0d), 0f);
        }

        public void SetWear(int primaryIdx, float value, double now = 0d, int level = 0)
            => (wear ??= new Dictionary<int, WearMark>())[UpperKey(primaryIdx, level)] = new WearMark { Value = value, At = now };

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsFoodPrefab(int prefabId) => (uint)prefabId < (uint)foodTable.Length && foodTable[prefabId];

        /// <summary>True when objects or heights changed since the last <see cref="ClearDirty"/> (consumed by dirty-chunk rendering).</summary>
        public bool IsDirty { get; private set; }
        /// <summary>Monotonic mutation counter bumped by object, height and reuse edits; compared against <see cref="GeneratedVersion"/> and <see cref="SavedVersion"/>.</summary>
        public int Version { get; private set; }
        internal int AmountRevision { get; private set; }
        public int SceneryVersion => unchecked(Version - AmountRevision);
        /// <summary>Bumped whenever <see cref="HeightRaw"/> changes (height edit, restore, erosion commit or pool reuse).</summary>
        public int HeightVersion { get; private set; }
        private int rangeVersion = -1;
        private float2 range;

        public unsafe float2 TerrainRange()
        {
            if (!HeightRaw.IsCreated || HeightRaw.Length != TerrainCells) return new float2(float.NaN);
            if (rangeVersion == HeightVersion) return range;
            ReduceRange((float*)HeightRaw.GetUnsafeReadOnlyPtr(), out range);
            rangeVersion = HeightVersion;
            return range;
        }

        [Unity.Burst.BurstCompile]
        private static unsafe void ReduceRange(float* heights, out float2 result)
        {
            float lo = float.PositiveInfinity, hi = float.NegativeInfinity;
            for (int i = 0; i < TerrainCells; i++)
            {
                float h = heights[i];
                if (!math.isfinite(h)) { result = new float2(float.NaN); return; }
                lo = math.min(lo, h);
                hi = math.max(hi, h);
            }
            result = new float2(lo, hi);
        }

        /// <summary>Bumped when an object marked in the food table is added, removed or cleared.</summary>
        public int FoodRevision { get; private set; }
        /// <summary>Pool-reuse generation; incremented in <see cref="ResetForReuse"/> so stale references can detect recycling.</summary>
        public int Epoch { get; private set; }
        /// <summary>Snapshot of <see cref="Version"/> at the end of unmodified generation or restore.</summary>
        public int GeneratedVersion { get; private set; }
        public bool IsModified => Version != GeneratedVersion;
        public bool NeedsSave => EcologyDirty || (IsModified && Version != SavedVersion);
        /// <summary>Snapshot of <see cref="Version"/> last persisted to disk.</summary>
        public int SavedVersion { get; private set; }
        /// <summary>Minimum ring detail already spawned in this chunk, or <see cref="NotGenerated"/> before generation.</summary>
        public byte DetailLevel { get; internal set; } = NotGenerated;
        public int LastAccessFrame;
        public long LastTick;
        public long ObjectTick;
        public int ErosionEpoch;
        public int SpreadOwed;
        public ChunkEcology Ecology;
        private bool _ecologyDirty;
        /// <summary>Incremented every time <see cref="EcologyDirty"/> is set true so async checkpoints only clear their own capture.</summary>
        public int EcologyRevision { get; private set; }
        /// <summary>True when ecology state (humus, compaction, seeds, corpses) has unsaved changes.</summary>
        public bool EcologyDirty
        {
            get => _ecologyDirty;
            set
            {
                _ecologyDirty = value;
                if (value) EcologyRevision++;
            }
        }
        public bool EcologyPending;
        public ChunkAnomaly Anomaly;
        public byte AnomalyApplied;
        public NativeArray<float> Compaction;
        /// <summary>Bumped on any change to <see cref="Compaction"/> (add, relax, restore or reset).</summary>
        public int CompactionVersion { get; private set; }
        /// <summary>Bumped externally when humus data changes or on <see cref="ResetForReuse"/>.</summary>
        public int HumusVersion;
        internal ChunkData DirtyPrevious, DirtyNext;
        internal long DirtyKey;
        internal bool DirtyQueued;

#if UNITY_EDITOR
        private static long nextIdentity;
        internal readonly long CaptureIdentity = System.Threading.Interlocked.Increment(ref nextIdentity);

        // Private to the editor snapshot path. No ecology, persistence, view or pool ownership.
        // CaptureMissing validates level 0 with height 1, so it never queries any upper handle.
        internal ChunkData(ChunkData source, bool needsSpawn)
        {
            try
            {
                DetailLevel = source.DetailLevel;
                Objects = new NativeList<ObjectInstInfo>(Math.Max(1, source.Objects.Length), Allocator.Persistent);
                Objects.ResizeUninitialized(source.Objects.Length);
                NativeArray<ObjectInstInfo>.Copy(source.Objects.AsArray(), Objects.AsArray());
                if (!needsSpawn) return;
                HeightRaw = new NativeArray<float>(source.HeightRaw, Allocator.Persistent);
                Climate = new NativeArray<half2>(source.Climate, Allocator.Persistent);
                Occupancy = new NativeArray<int>(source.Occupancy, Allocator.Persistent);
                UpperCount = new NativeArray<byte>(source.UpperCount, Allocator.Persistent);
            }
            catch
            {
                Dispose();
                throw;
            }
        }
#endif

        public ChunkData()
        {
            HeightRaw      = new NativeArray<float> (TerrainCells, Allocator.Persistent);
            BiomeMap       = new NativeArray<ushort>(TerrainCells, Allocator.Persistent);
            Occupancy      = new NativeArray<int>   (BuildCells, Allocator.Persistent);
            UpperCount     = new NativeArray<byte>  (BuildCells, Allocator.Persistent);
            UpperHandles   = new NativeHashMap<int, int>(16, Allocator.Persistent);
            HeightEdits    = new NativeHashMap<int, float>(16, Allocator.Persistent);
            MoveCost       = new NativeArray<byte>  (TerrainCells, Allocator.Persistent);
            Climate        = new NativeArray<half2> (TerrainCells, Allocator.Persistent);
            RiverBlend     = new NativeArray<float> (TerrainCells, Allocator.Persistent);
            WaterDistance  = new NativeArray<byte>  (TerrainCells, Allocator.Persistent);
            Objects        = new NativeList<ObjectInstInfo>(16, Allocator.Persistent);
            ElevatedCount  = new NativeArray<int>   (1, Allocator.Persistent);
            Compaction     = new NativeArray<float> (SoilGrid.Cells, Allocator.Persistent);
        }

        public float CompactionAt(int sub) => (uint)sub < SoilGrid.Cells ? Compaction[sub] : 0f;

        public void AddCompaction(int sub, float amount)
        {
            if ((uint)sub >= SoilGrid.Cells || !(amount > 0f)) return;
            float before = Compaction[sub];
            float after = Mathf.Min(before + amount, 1f);
            if (after == before) return;
            Compaction[sub] = after;
            CompactionVersion++;
            if (SoilGrid.Quantize(after) != SoilGrid.Quantize(before)) EcologyDirty = true;
        }

        public void RelaxCompaction(float keep)
        {
            bool any = false;
            bool persisted = false;
            for (int i = 0; i < SoilGrid.Cells; i++)
            {
                float before = Compaction[i];
                if (before <= 0f) continue;
                float after = before * keep;
                if (after < SoilGrid.Floor) after = 0f;
                Compaction[i] = after;
                any = true;
                persisted |= SoilGrid.Quantize(after) != SoilGrid.Quantize(before);
            }
            if (!any) return;
            CompactionVersion++;
            if (persisted) EcologyDirty = true;
        }

        internal void RestoreCompaction(byte[] levels)
        {
            for (int i = 0; i < SoilGrid.Cells; i++) Compaction[i] = SoilGrid.Dequantize(levels[i]);
            CompactionVersion++;
        }

        public unsafe ObstacleChunk ObstacleView() => new ObstacleChunk
        {
            Occupancy = (int*)Occupancy.GetUnsafeReadOnlyPtr(),
            UpperCount = (byte*)UpperCount.GetUnsafeReadOnlyPtr(),
            Elevated  = (int*)ElevatedCount.GetUnsafeReadOnlyPtr(),
            Objects   = Objects.GetUnsafeList()
        };

        public int BuildingCount => buildings != null ? buildings.Count : 0;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryAddObject(int primaryIdx, in ObjectInstInfo info, ReadOnlySpan<int> additionalIdxs = default, int levels = 1)
            => TryAddObject(primaryIdx, in info, additionalIdxs, levels, out _);

        public bool TryAddObject(int primaryIdx, in ObjectInstInfo info, ReadOnlySpan<int> additionalIdxs, int levels, out PlacementResult result)
            => TryAddObject(primaryIdx, in info, additionalIdxs, levels, 0, out result);

        public bool TryAddObject(int primaryIdx, in ObjectInstInfo info, ReadOnlySpan<int> additionalIdxs, int levels, int baseLevel)
            => TryAddObject(primaryIdx, in info, additionalIdxs, levels, baseLevel, out _);

        public bool TryAddObject(int primaryIdx, in ObjectInstInfo info, ReadOnlySpan<int> additionalIdxs, int levels, int baseLevel, out PlacementResult result)
        {
            result = Validate(primaryIdx, additionalIdxs, levels, baseLevel);
            if (result != PlacementResult.Ok) return false;

            int secCount = additionalIdxs.Length;
            ObjectInstInfo stored = info;
            stored.PrimaryIdx     = primaryIdx;
            stored.SecondaryCount = (byte)secCount;
            stored.BaseLevel      = (byte)baseLevel;
            stored.Levels         = (byte)levels;

            unsafe
            {
                for (int i = 0; i < secCount; i++)
                    stored.SecondaryIdxs[i] = (ushort)additionalIdxs[i];
            }

            int handle = Objects.Length + 1;
            Objects.Add(stored);

            if (baseLevel == 0)
            {
                Occupancy[primaryIdx] = handle;

                for (int i = 0; i < secCount; i++)
                    Occupancy[additionalIdxs[i]] = -handle;
            }
            else
            {
                ElevatedCount[0] = ElevatedCount[0] + 1;
            }

            if (baseLevel + levels > 1) RegisterUpper(primaryIdx, additionalIdxs, baseLevel, levels, handle);
            if (baseLevel == 0 && levels > 1) AddVolume(primaryIdx, additionalIdxs, levels);

            IsDirty = true;
            Version++;
            if (IsFoodPrefab(info.PrefabID)) FoodRevision++;
            if (IsGnawPrefab(info.PrefabID)) GnawRevision++;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int UpperKey(int cellIdx, int level) => (cellIdx << ObjectInfo.LevelShift) | level;

        public PlacementResult CanAdd(int primaryIdx, ReadOnlySpan<int> additionalIdxs, int levels, int baseLevel) =>
            Validate(primaryIdx, additionalIdxs, levels, baseLevel);

        private PlacementResult Validate(int primaryIdx, ReadOnlySpan<int> additionalIdxs, int levels, int baseLevel)
        {
            bool ground = baseLevel == 0;
            if ((uint)primaryIdx >= BuildCells) return PlacementResult.OutOfBounds;
            if (Objects.Length >= MaxObjects) return PlacementResult.ChunkFull;
            if (ground && Occupancy[primaryIdx] != 0) return PlacementResult.Occupied;

            int secCount = additionalIdxs.Length;
            if (secCount > ObjectInstInfo.MaxSecondary) return PlacementResult.TooManyCells;

            for (int i = 0; i < secCount; i++)
            {
                int ac = additionalIdxs[i];
                if ((uint)ac >= BuildCells) return PlacementResult.OutOfBounds;
                if (ac == primaryIdx || (ground && Occupancy[ac] != 0)) return PlacementResult.Occupied;
                for (int j = 0; j < i; j++)
                    if (additionalIdxs[j] == ac) return PlacementResult.Occupied;
            }

            if (levels < 1 || baseLevel < 0 || baseLevel + levels > ObjectInfo.MaxLevels) return PlacementResult.InvalidLevels;

            if (!UpperLevelsFree(primaryIdx, additionalIdxs, baseLevel, levels)) return PlacementResult.UpperLevelOccupied;
            return PlacementResult.Ok;
        }

        private bool UpperLevelsFree(int primaryIdx, ReadOnlySpan<int> additionalIdxs, int baseLevel, int levels)
        {
            if (!UpperLevelsFree(primaryIdx, baseLevel, levels)) return false;
            for (int i = 0; i < additionalIdxs.Length; i++)
                if (!UpperLevelsFree(additionalIdxs[i], baseLevel, levels)) return false;
            return true;
        }

        private bool UpperLevelsFree(int cellIdx, int baseLevel, int levels)
        {
            if (UpperCount[cellIdx] == 0) return true;
            for (int l = baseLevel > 0 ? baseLevel : 1; l < baseLevel + levels; l++)
                if (UpperHandles.ContainsKey(UpperKey(cellIdx, l))) return false;
            return true;
        }

        private void RegisterUpper(int primaryIdx, ReadOnlySpan<int> additionalIdxs, int baseLevel, int levels, int handle)
        {
            int first = baseLevel > 0 ? baseLevel : 1;
            for (int l = first; l < baseLevel + levels; l++)
            {
                UpperHandles[UpperKey(primaryIdx, l)] = handle;
                UpperCount[primaryIdx]++;
                for (int i = 0; i < additionalIdxs.Length; i++)
                {
                    UpperHandles[UpperKey(additionalIdxs[i], l)] = handle;
                    UpperCount[additionalIdxs[i]]++;
                }
            }
        }

        private unsafe void UnregisterUpper(in ObjectInstInfo obj)
        {
            int first = obj.BaseLevel > 0 ? obj.BaseLevel : 1;
            for (int l = first; l < obj.BaseLevel + obj.Levels; l++)
            {
                UpperHandles.Remove(UpperKey(obj.PrimaryIdx, l));
                UpperCount[obj.PrimaryIdx]--;
                for (int i = 0; i < obj.SecondaryCount; i++)
                {
                    UpperHandles.Remove(UpperKey(obj.SecondaryIdxs[i], l));
                    UpperCount[obj.SecondaryIdxs[i]]--;
                }
            }
        }

        private unsafe void RemapUpper(in ObjectInstInfo obj, int handle)
        {
            int first = obj.BaseLevel > 0 ? obj.BaseLevel : 1;
            for (int l = first; l < obj.BaseLevel + obj.Levels; l++)
            {
                UpperHandles[UpperKey(obj.PrimaryIdx, l)] = handle;
                for (int i = 0; i < obj.SecondaryCount; i++)
                    UpperHandles[UpperKey(obj.SecondaryIdxs[i], l)] = handle;
            }
        }

        private void AddVolume(int anchor, ReadOnlySpan<int> additionalIdxs, int levels)
        {
            var cells = new LevelCell[(1 + additionalIdxs.Length) * levels];
            int n = 0;

            for (int l = 0; l < levels; l++)
            {
                byte level = (byte)l;

                cells[n++] = new LevelCell(anchor, level);

                for (int i = 0; i < additionalIdxs.Length; i++)
                    cells[n++] = new LevelCell(additionalIdxs[i], level);
            }

            buildings ??= new Dictionary<int, BuildingVolume>();
            buildings[anchor] = new BuildingVolume(anchor, levels, cells);
        }

        public bool TryGetBuilding(int anchorIdx, out BuildingVolume volume)
        {
            volume = null;
            return buildings != null && buildings.TryGetValue(anchorIdx, out volume);
        }

        public bool HasRoofAt(int cellIdx) => (uint)cellIdx < BuildCells && UpperCount[cellIdx] != 0;

        public bool HasLevelAt(int cellIdx, int level)
        {
            if ((uint)cellIdx >= BuildCells || (uint)level >= (uint)ObjectInfo.MaxLevels) return false;
            if (level == 0) return Occupancy[cellIdx] != 0;
            return UpperCount[cellIdx] != 0 && UpperHandles.ContainsKey(UpperKey(cellIdx, level));
        }

        public bool TryGetObject(int cellIdx, int level, out ObjectInstInfo info)
        {
            info = default;
            if (level == 0) return TryGetObject(cellIdx, out info);
            if ((uint)cellIdx >= BuildCells || (uint)level >= (uint)ObjectInfo.MaxLevels) return false;
            if (!UpperHandles.TryGetValue(UpperKey(cellIdx, level), out int handle)) return false;

            int objIdx = handle - 1;
            if ((uint)objIdx >= (uint)Objects.Length) return false;

            info = Objects[objIdx];
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryGetObject(int cellIdx, out ObjectInstInfo info)
        {
            info = default;
            if ((uint)cellIdx >= BuildCells) return false;

            int h = Occupancy[cellIdx];
            if (h == 0) return false;

            int objIdx = (h > 0 ? h : -h) - 1;
            if ((uint)objIdx >= (uint)Objects.Length) return false;

            info = Objects[objIdx];
            return true;
        }
        public bool TerrainCellOccupied(int terrainIdx)
        {
            int anchor = MapGenerator.BuildAnchorOf(terrainIdx);
            for (int s = 0; s < MapGenerator.BuildPerTerrain; s++)
                if (Occupancy[anchor + (s % MapGenerator.BuildSub) + (s / MapGenerator.BuildSub) * MapGenerator.BuildSide] != 0) return true;
            return false;
        }

        public bool TryGetTerrainCellObject(int terrainIdx, out ObjectInstInfo info) =>
            TryGetTerrainCellObject(terrainIdx, out info, out _);

        public bool TryGetTerrainCellObject(int terrainIdx, out ObjectInstInfo info, out int buildIdx)
        {
            for (int s = 0; s < MapGenerator.BuildPerTerrain; s++)
            {
                buildIdx = MapGenerator.BuildOfTerrain(terrainIdx, s);
                if (TryGetObject(buildIdx, out info)) return true;
            }

            buildIdx = MapGenerator.BuildAnchorOf(terrainIdx);
            info = default;
            return false;
        }

        internal bool TrySetAppearance(int cell, int level, ushort appearance, out bool changed)
        {
            changed = false;
            if ((uint)cell >= BuildCells || (uint)level >= ObjectInfo.MaxLevels) return false;

            int handle = level == 0 ? Math.Abs(Occupancy[cell])
                : UpperHandles.TryGetValue(UpperKey(cell, level), out int upper) ? upper : 0;
            int index = handle - 1;
            if ((uint)index >= (uint)Objects.Length) return false;
            ObjectInstInfo info = Objects[index];
            if (info.AppearanceId != appearance)
            {
                info.AppearanceId = appearance;
                Objects[index] = info;
                IsDirty = changed = true;
                Version++;
            }
            return true;
        }

        public bool TryAddObjectAmount(int cellIdx, int prefabId, int amount, int maxStack, out int added)
        {
            added = 0;
            if ((uint)cellIdx >= BuildCells || amount <= 0 || maxStack <= 0) return false;
            int h = Occupancy[cellIdx];
            if (h == 0) return false;
            int objIdx = (h > 0 ? h : -h) - 1;
            if ((uint)objIdx >= (uint)Objects.Length) return false;
            ObjectInstInfo obj = Objects[objIdx];
            if (obj.PrefabID != prefabId) return false;
            int room = maxStack - obj.Amount;
            if (room <= 0) return false;
            added = Math.Min(amount, room);
            obj.Amount += added;
            AmountRevision++;
            Objects[objIdx] = obj;
            IsDirty = true;
            Version++;
            return true;
        }

        public bool RemoveTerrainCellObject(int terrainIdx) =>
            TryGetTerrainCellObject(terrainIdx, out _, out int buildIdx) && RemoveObject(buildIdx);

        public bool RemoveObject(int cellIdx) => RemoveObject(cellIdx, 0);

        public bool RemoveObject(int cellIdx, int level)
        {
            if ((uint)cellIdx >= BuildCells || (uint)level >= (uint)ObjectInfo.MaxLevels) return false;

            int primaryHandle;
            if (level == 0)
            {
                int h = Occupancy[cellIdx];
                if (h == 0) return false;
                primaryHandle = h > 0 ? h : -h;
            }
            else if (!UpperHandles.TryGetValue(UpperKey(cellIdx, level), out primaryHandle))
            {
                return false;
            }

            int objIdx = primaryHandle - 1;
            if ((uint)objIdx >= (uint)Objects.Length) return false;

            ObjectInstInfo obj = Objects[objIdx];

            if (obj.BaseLevel == 0) buildings?.Remove(obj.PrimaryIdx);

            if (obj.BaseLevel == 0)
            {
                Occupancy[obj.PrimaryIdx] = 0;
                unsafe
                {
                    for (int i = 0; i < obj.SecondaryCount; i++)
                        Occupancy[obj.SecondaryIdxs[i]] = 0;
                }
            }
            else
            {
                ElevatedCount[0] = ElevatedCount[0] - 1;
            }
            UnregisterUpper(in obj);

            int last = Objects.Length - 1;
            if (objIdx != last)
            {
                ObjectInstInfo tail = Objects[last];
                int newH = objIdx + 1;

                if (tail.BaseLevel == 0)
                {
                    Occupancy[tail.PrimaryIdx] = newH;
                    unsafe
                    {
                        for (int i = 0; i < tail.SecondaryCount; i++)
                            Occupancy[tail.SecondaryIdxs[i]] = -newH;
                    }
                }
                RemapUpper(in tail, newH);

                Objects[objIdx] = tail;
            }

            Objects.RemoveAt(last);
            IsDirty = true;
            Version++;
            if (IsFoodPrefab(obj.PrefabID)) FoodRevision++;
            if (IsGnawPrefab(obj.PrefabID)) GnawRevision++;
            wear?.Remove(UpperKey(obj.PrimaryIdx, obj.BaseLevel));
            return true;
        }

        public void ClearDirty() => IsDirty = false;

        public void ClearObjects()
        {
            unsafe
            {
                UnsafeUtility.MemClear(Occupancy.GetUnsafePtr(), (long)BuildCells * sizeof(int));
                UnsafeUtility.MemClear(UpperCount.GetUnsafePtr(), BuildCells);
            }

            for (int i = 0; i < Objects.Length; i++)
            {
                if (!IsFoodPrefab(Objects[i].PrefabID)) continue;
                FoodRevision++;
                break;
            }

            Objects.Clear();
            wear?.Clear();
            GnawRevision++;
            ElevatedCount[0] = 0;
            if (UpperHandles.IsCreated) UpperHandles.Clear();
            buildings?.Clear();
            Version++;
            IsDirty = true;
        }

        public bool SetHeight(int cellIdx, float height)
        {
            if ((uint)cellIdx >= TerrainCells || HeightRaw[cellIdx] == height) return false;

            HeightRaw[cellIdx] = height;
            HeightEdits[cellIdx] = height;
            WaterRingStamp = 0;
            IsDirty = true;
            Version++;
            HeightVersion++;
            return true;
        }

        internal void RestoreHeight(int cellIdx, float height)
        {
            if ((uint)cellIdx >= TerrainCells) return;

            HeightRaw[cellIdx] = height;
            HeightEdits[cellIdx] = height;
            WaterRingStamp = 0;
            Version++;
            HeightVersion++;
        }

        public int LevelsAt(int anchorIdx) => TryGetBuilding(anchorIdx, out BuildingVolume volume) ? volume.Levels : 1;

        internal void MarkPersisted() { SavedVersion = Version; EcologyDirty = false; }
        internal void MarkPersistedAt(int version) { if (version - SavedVersion > 0) SavedVersion = version; }
        internal void MarkEcologyPersistedAt(int revision) { if (_ecologyDirty && EcologyRevision == revision) _ecologyDirty = false; }

        internal void CommitRestore(byte detailLevel)
        {
            DetailLevel = detailLevel;
            GeneratedVersion = Version;
            SavedVersion = Version;
        }

        internal void ResetForReuse()
        {
            ClearObjects();
            if (HeightEdits.IsCreated) HeightEdits.Clear();
            WaterRingStamp = 0;
            WaterHoodMask = 0;
            LastTick = 0L;
            ObjectTick = 0L;
            ErosionEpoch = 0;
            SpreadOwed = 0;
            Ecology = null;
            EcologyDirty = false;
            EcologyPending = false;
            Anomaly = default;
            AnomalyApplied = 0;
            if (Compaction.IsCreated) for (int i = 0; i < SoilGrid.Cells; i++) Compaction[i] = 0f;
            CompactionVersion++;
            HumusVersion++;
            Epoch++;
            DetailLevel = NotGenerated;
            IsDirty = false;
            Version++;
            HeightVersion++;
            GeneratedVersion = Version;
        }

        internal void CommitErosion(int epoch)
        {
            ErosionEpoch = epoch;
            HeightsReplaced();
        }

        internal void HeightsReplaced()
        {
            HeightVersion++;
            InvalidateWater();
        }

        internal void InvalidateWater()
        {
            WaterLevelStamp = float.NaN;
            WaterRingStamp = 0;
            WaterHoodVersion = -1;
            WaterHoodMask = 0;
        }

        internal void CommitGeneration(bool wasModified)
        {
            if (!wasModified) GeneratedVersion = Version;
        }

        public void Dispose()
        {
            if (HeightRaw.IsCreated)      HeightRaw.Dispose();
            if (BiomeMap.IsCreated)       BiomeMap.Dispose();
            if (Occupancy.IsCreated)      Occupancy.Dispose();
            if (UpperCount.IsCreated)     UpperCount.Dispose();
            if (UpperHandles.IsCreated)   UpperHandles.Dispose();
            if (HeightEdits.IsCreated)    HeightEdits.Dispose();
            if (MoveCost.IsCreated)       MoveCost.Dispose();
            if (Climate.IsCreated)        Climate.Dispose();
            if (RiverBlend.IsCreated)     RiverBlend.Dispose();
            if (WaterDistance.IsCreated)  WaterDistance.Dispose();
            if (Objects.IsCreated)        Objects.Dispose();
            if (ElevatedCount.IsCreated)  ElevatedCount.Dispose();
            if (Compaction.IsCreated)     Compaction.Dispose();
        }
    }
}
