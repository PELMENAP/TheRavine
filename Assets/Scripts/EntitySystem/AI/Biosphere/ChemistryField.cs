using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Biosphere
{
    public sealed class ChemistryField : IDisposable
    {
        private NativeArray<float> _a;
        private NativeArray<float> _b;
        private bool _flip;
        private bool _uniform = true;
        internal ChunkBiosphere Owner;

        public readonly int Side;
        public readonly int Channels;
        public readonly int Substances;

        public int CellCount => Side * Side;
        public bool IsCreated => _a.IsCreated;
        public bool HasSpatialBuffers => _b.IsCreated;
        public bool IsUniform { get { Owner?.CompletePending(); return _uniform; } }
        public bool Flipped { get { Owner?.CompletePending(); return _flip; } }
        private NativeArray<float> Read => _flip && _b.IsCreated ? _b : _a;

        // A writable spatial view escapes here. Only the job can prove uniformity again, at extinction.
        public NativeArray<float> Current { get { Materialize(); return Read; } }
        public NativeArray<float> Spare { get { Materialize(); return _flip ? _a : _b; } }

        public ChemistryField(int side, in ChemistryView view)
        {
            Side       = side;
            Channels   = view.Channels;
            Substances = view.Substances;
            _a = new NativeArray<float>(Channels, Allocator.Persistent);
            FillReference(in view);
        }

        public void FillReference(in ChemistryView view)
        {
            Owner?.CompletePending();
            var cur = Read;
            int cells = _uniform ? 1 : CellCount;
            for (int c = 0; c < cells; c++)
            for (int s = 0; s < Substances; s++)
                cur[c * Channels + s] = view.Reference[s];
        }

        public void Flip() => SetFlipped(!_flip);
        public void SetFlipped(bool flipped) => _flip = flipped;

        internal void Apply(in ChunkSlot slot)
        {
            _flip = slot.Flip != 0;
            _uniform = slot.Uniform != 0;
        }

        private unsafe void Materialize()
        {
            Owner?.CompletePending();
            if (!_uniform) return;
            if (!_b.IsCreated)
            {
                int length = CellCount * Channels;
                var vector = _a;
                var current = new NativeArray<float>(length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                var spare = new NativeArray<float>(length, Allocator.Persistent);
                NativeArray<float>.Copy(vector, current, Channels);
                _a = _flip ? spare : current;
                _b = _flip ? current : spare;
                vector.Dispose();
            }

            // After a return to uniform mode the first vector is authoritative. Reuse both allocations.
            float* first = (float*)Read.GetUnsafePtr();
            if (CellCount > 1) UnsafeUtility.MemCpyReplicate(first + Channels, first, Channels * sizeof(float), CellCount - 1);
            _uniform = false;
        }

        internal unsafe void Prepare(ref ChunkSlot slot, bool needsSpatial)
        {
            // Uniform mode is entered only with zero living cells. A queued seed can change that this tick.
            if (_uniform && needsSpatial) Materialize();
            // The compact slot aliases both sides. Refresh it on first binding or after materialization, even by a tool.
            if (slot.FieldA == null || (slot.FieldA == slot.FieldB && _b.IsCreated))
            {
                slot.FieldA = (float*)_a.GetUnsafePtr();
                slot.FieldB = _b.IsCreated ? (float*)_b.GetUnsafePtr() : slot.FieldA;
            }
            slot.Flip = (byte)(_flip ? 1 : 0);
            slot.Uniform = (byte)(_uniform ? 1 : 0);
        }

        public float4 ElementMass(in ChemistryView view)
        {
            Owner?.CompletePending();
            var cur = Read;
            if (_uniform) return ChemistryMath.ElementMass(in view, cur, 0) * CellCount;
            float4 mass = float4.zero;
            for (int c = 0; c < CellCount; c++) mass += ChemistryMath.ElementMass(in view, cur, c * Channels);
            return mass;
        }

        public float SubstanceTotal(int substance)
        {
            Owner?.CompletePending();
            var cur = Read;
            if (_uniform) return cur[substance] * CellCount;
            float sum = 0f;
            for (int c = 0; c < CellCount; c++) sum += cur[c * Channels + substance];
            return sum;
        }

        public JobHandle ScheduleDiffusion(in ChemistryView view, float dt, JobHandle dependency)
            => new ChemistryDiffusionJob
            {
                Chem = view, Read = Current, Write = Spare, Side = Side, Dt = dt
            }.Schedule(dependency);

        public void Dispose()
        {
            Owner?.CompletePending();
            Owner = null;
            if (_a.IsCreated) _a.Dispose();
            if (_b.IsCreated) _b.Dispose();
        }
    }
}
