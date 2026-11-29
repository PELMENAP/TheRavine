using System;
using Unity.Jobs;

namespace TheRavine.EntitySystem.Biosphere
{
    public sealed class ChunkBiosphere : IDisposable
    {
        public readonly long Key;
        public readonly ChemistryField Field;
        public int Stamp;

        public ChunkBiosphere(long key, int fieldSide, in ChemistryView view)
        {
            Key   = key;
            Field = new ChemistryField(fieldSide, in view);
        }

        public JobHandle Schedule(in ChemistryView view, float dt, float minExtent, bool exchange, JobHandle dependency)
            => Field.ScheduleStep(in view, dt, minExtent, exchange, dependency);

        public void Dispose() => Field.Dispose();
    }
}
