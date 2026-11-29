using System;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Biosphere
{
    public sealed class ChemistryField : IDisposable
    {
        private NativeArray<float> _a;
        private NativeArray<float> _b;
        private bool _flip;

        public readonly int Side;
        public readonly int Channels;
        public readonly int Substances;

        public int CellCount => Side * Side;
        public NativeArray<float> Current => _flip ? _b : _a;
        public NativeArray<float> Spare   => _flip ? _a : _b;
        public bool IsCreated => _a.IsCreated && _b.IsCreated;

        public ChemistryField(int side, in ChemistryView view)
        {
            Side       = side;
            Channels   = view.Channels;
            Substances = view.Substances;
            int length = side * side * Channels;
            _a = new NativeArray<float>(length, Allocator.Persistent);
            _b = new NativeArray<float>(length, Allocator.Persistent);
            FillReference(in view);
        }

        public void FillReference(in ChemistryView view)
        {
            var cur = Current;
            for (int c = 0; c < CellCount; c++)
            for (int s = 0; s < Substances; s++)
                cur[c * Channels + s] = view.Reference[s];
        }

        public void Flip() => _flip = !_flip;

        public float4 ElementMass(in ChemistryView view)
        {
            float4 mass = float4.zero;
            var cur = Current;
            for (int c = 0; c < CellCount; c++) mass += ChemistryMath.ElementMass(in view, cur, c * Channels);
            return mass;
        }

        public float SubstanceTotal(int substance)
        {
            float sum = 0f;
            var cur = Current;
            for (int c = 0; c < CellCount; c++) sum += cur[c * Channels + substance];
            return sum;
        }

        public JobHandle ScheduleReactions(in ChemistryView view, float dt, float minExtent, JobHandle dependency)
            => new ChemistryReactionJob
            {
                Chem = view, Amounts = Current, Cells = CellCount, Dt = dt, MinExtent = minExtent
            }.Schedule(dependency);

        public JobHandle ScheduleDiffusion(in ChemistryView view, float dt, JobHandle dependency)
            => new ChemistryDiffusionJob
            {
                Chem = view, Read = Current, Write = Spare, Side = Side, Dt = dt
            }.Schedule(dependency);

        public JobHandle ScheduleExchange(in ChemistryView view, float dt, JobHandle dependency)
            => new ChemistryExchangeJob
            {
                Chem = view, Amounts = Spare, Cells = CellCount, Dt = dt
            }.Schedule(dependency);

        public JobHandle ScheduleStep(in ChemistryView view, float dt, float minExtent, bool exchange, JobHandle dependency)
        {
            JobHandle h = ScheduleReactions(in view, dt, minExtent, dependency);
            h = ScheduleDiffusion(in view, dt, h);
            if (exchange) h = ScheduleExchange(in view, dt, h);
            Flip();
            return h;
        }

        public void Dispose()
        {
            if (_a.IsCreated) _a.Dispose();
            if (_b.IsCreated) _b.Dispose();
        }
    }
}
