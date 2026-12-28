using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.AI.Perception
{
    public sealed partial class SpatialMemory : IDisposable
    {
        // Single owner, main thread only. No ref into a buffer survives growth of that buffer.
        private unsafe struct Buffer<T> where T : unmanaged
        {
            private T* _data;
            public int Length { get; private set; }

            public ref T this[int index]
            {
                get
                {
                    if ((uint)index >= (uint)Length) throw new IndexOutOfRangeException();
                    return ref _data[index];
                }
            }

            public void Ensure(int count)
            {
                if (count <= Length) return;
                int size = math.ceilpow2(count);
                T* next = (T*)UnsafeUtility.Malloc((long)size * sizeof(T), UnsafeUtility.AlignOf<T>(), Allocator.Persistent);
                if (_data != null)
                {
                    UnsafeUtility.MemCpy(next, _data, (long)Length * sizeof(T));
                    UnsafeUtility.Free(_data, Allocator.Persistent);
                }
                UnsafeUtility.MemClear(next + Length, (long)(size - Length) * sizeof(T));
                _data = next;
                Length = size;
            }

            public void Clear()
            {
                if (_data != null) UnsafeUtility.MemClear(_data, (long)Length * sizeof(T));
            }

            public void Dispose()
            {
                if (_data != null) UnsafeUtility.Free(_data, Allocator.Persistent);
                this = default;
            }
        }

        private Buffer<Region> _cells;
        private Buffer<short> _heads;
        private Buffer<int> _path;
        private bool _disposed;
        public int Count { get; private set; }
        public int Capacity { get; }
        public int Reserved => _cells.Length;
        private int Bucket(int2 k) => (int)(math.hash(k) & (uint)(_heads.Length - 1));

        private bool Find(int2 key, out int index)
        {
            index = Count == 0 ? -1 : _heads[Bucket(key)] - 1;
            while (index >= 0)
            {
                if (Cell(index).Equals(key)) return true;
                index = _cells[index].Next - 1;
            }
            return false;
        }

        private void AddIndex(int2 key, int slot)
        {
            ref short head = ref _heads[Bucket(key)];
            _cells[slot].Next = head;
            head = (short)(slot + 1);
        }

        private void RemoveIndex(int2 key, int slot)
        {
            ref short link = ref _heads[Bucket(key)];
            while (link != slot + 1) link = ref _cells[link - 1].Next;
            link = _cells[slot].Next;
        }

        private void Reserve(int required)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(SpatialMemory));
            if (required <= Reserved) return;
            _cells.Ensure(required);
            _heads.Ensure(required);
            _heads.Clear();
            for (int i = 0; i < Count; i++) AddIndex(Cell(i), i);
        }

        public void Dispose()
        {
            if (_disposed) return;
            Invalidate();
            if (_scheduler != null) _scheduler.Retired.Add(this);
            _disposed = true;
            Count = 0;
            _current = -1;
            _work?.Dispose();
            _work = null;
            _cells.Dispose();
            _heads.Dispose();
            _path.Dispose();
            _edges.Dispose();
        }
    }
}
