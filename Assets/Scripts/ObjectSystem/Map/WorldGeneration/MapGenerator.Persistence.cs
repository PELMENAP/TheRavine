using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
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

        private struct CapturedChunk
        {
            public long Key;
            public ChunkData Chunk;
            public int Version;
        }

        private readonly List<CapturedChunk> capturedChunks = new();

        private async UniTask CheckpointChunksAsync(CancellationToken ct)
        {
            if (chunkStore == null || !CanPersistChunks()) return;
            ct.ThrowIfCancellationRequested();

            var batch = new List<ChunkStore.Capture>();
            capturedChunks.Clear();
            foreach (var kv in mapData)
            {
                ChunkData cd = kv.Value;
                if (!cd.NeedsSave) continue;

                CaptureChunkEcology?.Invoke(kv.Key, cd);
                randomTicks?.StampActive(kv.Key, cd);
                batch.Add(new ChunkStore.Capture(kv.Key, chunkStore.Serialize(kv.Key, cd)));
                capturedChunks.Add(new CapturedChunk { Key = kv.Key, Chunk = cd, Version = cd.Version });
                cd.EcologyDirty = false;
            }
            if (batch.Count == 0) return;

            ChunkStore store = chunkStore;
            var failed = new List<long>();
            store.BeginWrites(batch);
            try
            {
                await UniTask.RunOnThreadPool(() => store.WriteCaptured(batch, failed));
            }
            finally
            {
                await UniTask.SwitchToMainThread();
                CompleteCapture(failed);
            }
            if (failed.Count > 0) throw new System.IO.IOException($"Failed to save {failed.Count} chunks");
        }

        private void CompleteCapture(List<long> failed)
        {
            for (int i = 0; i < capturedChunks.Count; i++)
            {
                CapturedChunk captured = capturedChunks[i];
                if (!mapData.TryGetValue(captured.Key, out ChunkData current) || !ReferenceEquals(current, captured.Chunk)) continue;
                if (failed.Contains(captured.Key)) current.EcologyDirty = true;
                else current.MarkPersistedAt(captured.Version);
            }
            capturedChunks.Clear();
        }

        private void SaveModifiedChunks(bool checkpoint = false)
        {
            if (chunkStore == null || !CanPersistChunks()) return;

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
