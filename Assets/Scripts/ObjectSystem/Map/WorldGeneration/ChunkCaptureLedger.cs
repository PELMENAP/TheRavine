using System;
using System.Collections.Generic;

namespace TheRavine.Generator
{
    // What one checkpoint captured of a chunk. The chunk object, its epoch and the two revisions identify exactly the state
    // that was serialized, so a later completion cannot acknowledge anything the capture did not contain.
    public readonly struct ChunkCapture
    {
        public readonly long Key;
        public readonly ChunkData Chunk;
        public readonly int Version, Epoch, EcologyRevision;

        public ChunkCapture(long key, ChunkData chunk)
        {
            Key = key;
            Chunk = chunk;
            Version = chunk.Version;
            Epoch = chunk.Epoch;
            EcologyRevision = chunk.EcologyRevision;
        }
    }

    public static class ChunkCaptureLedger
    {
        // Acknowledges only captures whose key is in committed (written, or superseded by a newer synchronous write).
        // The chunk must still be the same object in the same epoch: a recycled or replaced chunk is left alone.
        // Everything else keeps its dirty state, so the next checkpoint or the eviction writes it again.
        public static int Acknowledge(List<ChunkCapture> captures, ICollection<long> committed, Func<long, ChunkData> live)
        {
            int acknowledged = 0;
            for (int i = 0; i < captures.Count; i++)
            {
                ChunkCapture capture = captures[i];
                if (!committed.Contains(capture.Key)) continue;
                ChunkData current = live(capture.Key);
                if (!ReferenceEquals(current, capture.Chunk) || current.Epoch != capture.Epoch) continue;
                current.MarkPersistedAt(capture.Version);
                current.MarkEcologyPersistedAt(capture.EcologyRevision);
                acknowledged++;
            }
            captures.Clear();
            return acknowledged;
        }
    }
}
