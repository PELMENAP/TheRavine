using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Unity.Profiling;
using TheRavine.Base;
using TheRavine.Generator.EndlessGenerators;

namespace TheRavine.Generator
{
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
            if (registry.InScene && WorldAuthority.IsAuthority) chunkStore.BeginSession();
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
            return !replicaWorld && (boundRegistry == null || boundRegistry.CanWriteSession);
        }

        public void BindChunkEcology(Action<long, ChunkData> capture, Action<long> restore)
        {
            CaptureChunkEcology = capture;
            restoreChunkEcology = restore;
            foreach (var kv in mapData)
                if (kv.Value.EcologyPending) restoreChunkEcology?.Invoke(kv.Key);
        }

        private readonly List<ChunkCapture> capturedChunks = new();
        private readonly List<ChunkStore.Capture> checkpointBatch = new();
        private readonly ChunkImages checkpointImages = new();
        private static readonly ProfilerMarker CheckpointMarker = new("MapGenerator.CaptureChunks");

        private async UniTask CheckpointChunksAsync(CancellationToken ct)
        {
            if (chunkStore == null || !CanPersistChunks()) return;
            ct.ThrowIfCancellationRequested();
            string stage = boundRegistry?.CheckpointStage;
            if (stage == null) SaveExplored();
            else if (explored != null) explored.Stage(stage, seed, boundRegistry);

            var batch = checkpointBatch;
            batch.Clear();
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
            if (batch.Count == 0 && stage == null) return;

            ChunkStore store = chunkStore;
            // Dirty flags of a captured chunk stay set until its own write is confirmed.
            // A failed or aborted worker therefore leaves the changes to the next checkpoint or eviction.
            var failed = new List<long>();
            var committed = new HashSet<long>();
            int expected = capturedChunks.Count;
            store.BeginWrites(batch);
            try
            {
                await UniTask.RunOnThreadPool(() =>
                {
                    if (batch.Count != 0) store.WriteCaptured(batch, failed, committed, stage);
                    if (stage != null) store.StageEvictions(stage);
                });
            }
            finally
            {
                await UniTask.SwitchToMainThread();
                // Only the ledger is needed for deferred acknowledgement.
                batch.Clear();
                checkpointImages.Clear();
                if (stage == null) ChunkCaptureLedger.Acknowledge(capturedChunks, committed, LiveChunk);
                else if (boundRegistry != null)
                {
                    boundRegistry.AfterCheckpoint(store.CommitEvictions);
                    boundRegistry.AfterCheckpoint(() => ChunkCaptureLedger.Acknowledge(capturedChunks, committed, LiveChunk));
                }
            }
            if (committed.Count != expected) throw new System.IO.IOException($"Failed to save {expected - committed.Count} chunks");
        }

        private void SaveExplored() => explored?.Save(ExploredRelief.PathFor(boundWorldId), seed);

        private ChunkData LiveChunk(long key) => mapData.TryGetValue(key, out ChunkData chunk) ? chunk : null;

        internal void SaveModifiedChunks(bool checkpoint = false)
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
