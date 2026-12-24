using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Events;

using TheRavine.Extensions;
using TheRavine.Base;
using TheRavine.ObjectControl;
using TheRavine.EntityControl;
using TheRavine.Events;
using TheRavine.ViewControl;
using R3;

namespace TheRavine.Generator
{
    using EndlessGenerators;
    using TheRavine.Base;
    using Unity.Mathematics;

    public partial class MapGenerator
    {
        private void FlushDirty()
        {
            if (endless == null) return;
            while (dirtyHead != null)
            {
                ChunkData chunk = dirtyHead;
                long key = chunk.DirtyKey;
                int epoch = chunk.Epoch;
                for (int e = 0; e < endless.Length; e++)
                    endless[e]?.OnChunkDirty(key);
                if (chunk.DirtyQueued && chunk.DirtyKey == key && chunk.Epoch == epoch) UnqueueDirty(chunk);
            }
        }

        private void BindChunkStore(WorldRegistry registry)
        {
            boundRegistry = registry;
            boundWorldId = registry.GetCurrentWorldId();
            chunkStore = ChunkStore.ForWorld(boundWorldId, seed, Ravine);
            registry.WorldRenamed += OnWorldRenamed;
        }

        private void OnWorldRenamed(string oldId, string newId)
        {
            if (chunkStore == null || oldId != boundWorldId) return;

            boundWorldId = newId;
            chunkStore.Rebind(newId);
        }

        private Action<long, ChunkData> CaptureChunkEcology;
        private Action<long> restoreChunkEcology;
        private bool replicaWorld;

        private bool CanPersistChunks()
        {
            if (WorldAuthority.IsRemoteClient) replicaWorld = true;
            return !replicaWorld;
        }

        public void BindChunkEcology(Action<long, ChunkData> capture, Action<long> restore)
        {
            CaptureChunkEcology = capture;
            restoreChunkEcology = restore;
            foreach (var kv in mapData)
                if (kv.Value.EcologyPending) restoreChunkEcology?.Invoke(kv.Key);
        }

        private readonly List<ChunkCapture> capturedChunks = new();
        private readonly ChunkImages checkpointImages = new();
        private static readonly ProfilerMarker CheckpointMarker = new("MapGenerator.CaptureChunks");

        private async UniTask CheckpointChunksAsync(CancellationToken ct)
        {
            if (chunkStore == null || !CanPersistChunks()) return;
            ct.ThrowIfCancellationRequested();
            SaveExplored();

            var batch = new List<ChunkStore.Capture>();
            capturedChunks.Clear();
            checkpointImages.Clear();
            using (CheckpointMarker.Auto())
                foreach (var kv in mapData)
                {
                    ChunkData cd = kv.Value;
                    if (!cd.NeedsSave) continue;

                    CaptureChunkEcology?.Invoke(kv.Key, cd);
                    randomTicks?.StampActive(kv.Key, cd);
                    batch.Add(new ChunkStore.Capture(kv.Key, checkpointImages, checkpointImages.Add(kv.Key, cd)));
                    capturedChunks.Add(new ChunkCapture(kv.Key, cd));
                }
            if (batch.Count == 0) return;

            ChunkStore store = chunkStore;
            // Dirty flags of a captured chunk stay set until its own write is confirmed.
            // A failed or aborted worker therefore leaves the changes to the next checkpoint or eviction.
            var failed = new List<long>();
            var committed = new HashSet<long>();
            int expected = capturedChunks.Count;
            store.BeginWrites(batch);
            try
            {
                await UniTask.RunOnThreadPool(() => store.WriteCaptured(batch, failed, committed));
            }
            finally
            {
                await UniTask.SwitchToMainThread();
                ChunkCaptureLedger.Acknowledge(capturedChunks, committed, LiveChunk);
            }
            if (committed.Count != expected) throw new System.IO.IOException($"Failed to save {expected - committed.Count} chunks");
        }

        private void SaveExplored() => explored?.Save(ExploredRelief.PathFor(boundWorldId), seed);

        private ChunkData LiveChunk(long key) => mapData.TryGetValue(key, out ChunkData chunk) ? chunk : null;

        private void SaveModifiedChunks(bool checkpoint = false)
        {
            if (chunkStore == null || !CanPersistChunks()) return;
            SaveExplored();

            foreach (var kv in mapData)
            {
                ChunkData cd = kv.Value;
                if (!cd.NeedsSave) continue;

                CaptureChunkEcology?.Invoke(kv.Key, cd);
                randomTicks?.StampActive(kv.Key, cd);
                if (chunkStore.TrySave(kv.Key, cd))
                    cd.MarkPersisted();
                else if (checkpoint) throw new System.IO.IOException($"Failed to save chunk {kv.Key}");
            }
        }
    }
}
