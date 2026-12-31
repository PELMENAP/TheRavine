#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using TheRavine.Extensions;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace TheRavine.Generator.EndlessGenerators
{
    public sealed class OriginalCaptureSession : IDisposable
    {
        public const int MaxAttempts = 4;
        private readonly double deadline;
        private Action release;
        private bool closed;
        public int Attempt { get; private set; } = 1;
        public string FirstInvalidation { get; private set; }
        public bool Active => release != null;

        public OriginalCaptureSession(double deadline) => this.deadline = deadline;
        public bool Expired(double now) => now >= deadline;

        public void Attach(Action cleanup)
        {
            if (closed || Active) throw new InvalidOperationException("Invalid capture session state.");
            release = cleanup ?? throw new ArgumentNullException(nameof(cleanup));
        }

        public bool Retry(string reason, double now)
        {
            if (!Active || closed) return false;
            FirstInvalidation ??= reason;
            Release();
            if (Expired(now) || Attempt >= MaxAttempts) return false;
            Attempt++;
            return true;
        }

        private void Release()
        {
            var cleanup = release;
            release = null;
            cleanup?.Invoke();
        }

        public void Dispose()
        {
            closed = true;
            Release();
        }
    }

    internal enum CaptureChange { None, Appeared, Disappeared, Replaced, Recycled, Detail, Terrain, Revision, AmountOnly }

    internal readonly struct CaptureStamp
    {
        private readonly long identity;
        private readonly int epoch, version, height, amounts, detail, objects;

        internal CaptureStamp(ChunkData data)
        {
            identity = data?.CaptureIdentity ?? 0;
            epoch = data?.Epoch ?? -1;
            objects = data != null && data.Objects.IsCreated ? data.Objects.Length : -1;
            version = data?.Version ?? -1;
            height = data?.HeightVersion ?? -1;
            amounts = data?.AmountRevision ?? -1;
            detail = data == null ? -1 : data.DetailLevel;
        }

        internal CaptureChange Compare(in CaptureStamp next)
        {
            if (identity == 0) return next.identity == 0 ? CaptureChange.None : CaptureChange.Appeared;
            if (next.identity == 0) return CaptureChange.Disappeared;
            if (identity != next.identity) return CaptureChange.Replaced;
            if (epoch != next.epoch) return CaptureChange.Recycled;
            if (detail != next.detail) return CaptureChange.Detail;
            // Erosion commits advance HeightVersion independently of Version.
            if (height != next.height) return CaptureChange.Terrain;
            if (version == next.version) return CaptureChange.None;
            // Neither placement, mesh selection nor RestoreGrid reads stack amounts.
            return unchecked(next.version - version) == unchecked(next.amounts - amounts)
                ? CaptureChange.AmountOnly : CaptureChange.Revision;
        }

        internal string Describe(in CaptureStamp next, long key, int ring, int frame, string stage, int attempt) =>
            $"{Compare(next)} · key {key} ({Position2Int.GetX(key)}, {Position2Int.GetY(key)}) · ring {ring} · " +
            $"frame {frame} · {stage} · attempt {attempt} · identity {identity}→{next.identity} · epoch {epoch}→{next.epoch} · " +
            $"detail {detail}→{next.detail} · version {version}→{next.version} · height {height}→{next.height} · stack {amounts}→{next.amounts} · objects {objects}→{next.objects}";
    }

    // The main thread acquires the entire lattice at one MapGenerator.Update boundary.
    // Only owned copies reach the incremental builder. Stamps contain scalars, never pool references.
    internal sealed class OriginalCaptureSnapshot : IDisposable
    {
        internal sealed class Entry
        {
            internal readonly long Key;
            internal readonly int Ring;
            internal readonly ChunkData Inputs;
            internal CaptureStamp Stamp;

            internal Entry(long key, int ring, ChunkData data, bool copy, bool spawn)
            {
                Key = key;
                Ring = ring;
                Stamp = new CaptureStamp(data);
                if (copy) Inputs = new ChunkData(data, spawn);
            }
        }

        internal const long MaxBytes = 128L * 1024 * 1024;
        private readonly List<Entry> watched = new();
        private readonly List<Entry> sources = new();
        private readonly Dictionary<int, ObjectInstInfo> byCell = new();
        private readonly List<ObjectInstInfo> before = new(), after = new();
        private readonly HashSet<int> occupied = new();
        internal int Count => sources.Count;
        internal Entry this[int index] => sources[index];
        internal long Bytes { get; private set; }
        internal string FirstBenign { get; private set; }
        internal int BenignCount { get; private set; }

        internal static long InputBytes(int objects, bool spawn) =>
            (long)math.ceilpow2(Math.Max(objects, 1)) * UnsafeUtility.SizeOf<ObjectInstInfo>() +
            (spawn ? ChunkData.TerrainCells * 8L + ChunkData.BuildCells * 5L : 0L);

        internal void Add(long key, int ring, ChunkData data, bool copy, bool spawn, bool watchObjects = false)
        {
            // Retain object-only inputs for the Gameplay rings beyond the Original range.
            // Their hidden pickups can change without affecting the reference or preview.
            long size = copy || watchObjects ? InputBytes(data.Objects.Length, spawn) : 0;
            if (Bytes + size > MaxBytes)
                throw new InvalidOperationException($"Ring {ring}: capture inputs exceed {MaxBytes >> 20} MiB at key {key}.");
            var entry = new Entry(key, ring, data, copy || watchObjects, spawn);
            watched.Add(entry);
            if (copy) sources.Add(entry);
            Bytes += size;
        }

        // A removal can swap the last item into the gap. Compare exact occupants by cell and
        // level, including the position bits used by SeedOf. Order alone is not a scenery edit.
        internal bool SameScenery(Entry entry, ChunkData current, ChunkGenerator generator, Func<int, bool> included)
        {
            var old = entry.Inputs.Objects;
            var now = current.Objects;
            byCell.Clear();
            for (int i = 0; i < old.Length; i++)
            {
                var item = old[i];
                if (included(item.PrefabID)) byCell.Add((item.PrimaryIdx << ObjectInfo.LevelShift) | item.BaseLevel, item);
            }
            for (int i = 0; i < now.Length; i++)
            {
                var item = now[i];
                if (!included(item.PrefabID)) continue;
                int key = (item.PrimaryIdx << ObjectInfo.LevelShift) | item.BaseLevel;
                if (!byCell.TryGetValue(key, out var previous) || !SameInstance(previous, item)) return false;
                byCell.Remove(key);
            }
            if (byCell.Count != 0) return false;

            // Even invisible pickups can change RestoreGrid or block a new tree's footprint.
            if (!entry.Inputs.Occupancy.IsCreated) return true;
            generator.CaptureMissing(entry.Inputs, entry.Key, before, occupied);
            generator.CaptureMissing(current, entry.Key, after, occupied);
            int j = 0;
            foreach (var item in before)
            {
                if (!included(item.PrefabID)) continue;
                while (j < after.Count && !included(after[j].PrefabID)) j++;
                if (j == after.Count || !SameInstance(item, after[j++])) return false;
            }
            while (j < after.Count) if (included(after[j++].PrefabID)) return false;
            return true;
        }

        private static bool SameInstance(ObjectInstInfo a, ObjectInstInfo b) =>
            a.PrefabID == b.PrefabID && math.all(math.asuint((float3)a.Position) == math.asuint((float3)b.Position)) &&
            a.PrimaryIdx == b.PrimaryIdx && a.AppearanceId == b.AppearanceId && a.BaseLevel == b.BaseLevel;

        internal string Validate(MapGenerator map, int frame, string stage, int attempt,
            Func<Entry, ChunkData, bool> equivalent)
        {
            foreach (var entry in watched)
            {
                map.TryGetChunk(entry.Key, out var current);
                var next = new CaptureStamp(current);
                var change = entry.Stamp.Compare(next);
                if (change == CaptureChange.None) continue;
                if (change != CaptureChange.AmountOnly &&
                    !(change == CaptureChange.Revision && entry.Inputs != null && equivalent(entry, current)))
                    return entry.Stamp.Describe(next, entry.Key, entry.Ring, frame, stage, attempt);

                FirstBenign ??= entry.Stamp.Describe(next, entry.Key, entry.Ring, frame, stage, attempt);
                BenignCount++;
                entry.Stamp = next;
            }
            return null;
        }

        public void Dispose()
        {
            foreach (var entry in watched) entry.Inputs?.Dispose();
            sources.Clear();
            watched.Clear();
            byCell.Clear();
            before.Clear();
            after.Clear();
            occupied.Clear();
            Bytes = 0;
        }
    }
}
#endif
