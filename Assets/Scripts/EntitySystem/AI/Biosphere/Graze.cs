using Unity.Mathematics;

namespace TheRavine.EntitySystem.Biosphere
{
    // A critter on a living cell asks to graze it. Critter is the store's stable id, not an index: the store reorders.
    public struct GrazeRequest
    {
        public int  Pos;
        public long Critter;
    }

    public struct GrazeResult
    {
        public long   Critter;
        public float  Energy;
        public float  Dose;
        public float2 Position;
        public int    Pos;
    }

    public interface IGrazeSite
    {
        bool TryQueueGraze(float2 position, long critter);
        int TakeGrazeResults(ref GrazeResult[] buffer);
        float GrazeInTransit { get; }
    }
}
