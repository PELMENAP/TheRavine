using System;
using System.Collections.Generic;

namespace TheRavine.Generator
{
    // The chunk object, its epoch and the two revisions identify exactly the serialized state;
    // a later completion never acknowledges what the capture did not contain.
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
        // Acknowledges only captures whose key is committed; a chunk in another object or epoch is left alone.
        // Everything else keeps its dirty state, so the next checkpoint writes it again.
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
