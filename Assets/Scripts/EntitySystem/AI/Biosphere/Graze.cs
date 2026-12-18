using Unity.Mathematics;

namespace TheRavine.EntitySystem.Biosphere
{
    // A critter standing on a living cell asks to graze it. Critter is the store's stable id, not an index: the store reorders.
    public struct GrazeRequest
    {
        public int  Pos;
        public long Critter;
    }

    // What one graze took from the cell: energy that left it and the toxin dose of the substances that went with it.
    public struct GrazeResult
    {
        public long   Critter;
        public float  Energy;
        public float  Dose;
        public float2 Position;
        public int    Pos;
    }

    // The biosphere side of grazing. Requests join the chunk queues before the next tick; results wait here until the critter system takes them.
    public interface IGrazeSite
    {
        bool TryQueueGraze(float2 position, long critter);
        int TakeGrazeResults(ref GrazeResult[] buffer);
        // Energy the cells have already given up that no critter holds yet: part of the stock of the critters.
        float GrazeInTransit { get; }
    }
}
