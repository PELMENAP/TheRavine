using System;
using Unity.Collections;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Critters
{
    public static class CritterState
    {
        public const byte Alive         = 1;
        public const byte DeadHunger    = 2;
        public const byte DeadAge       = 3;
        public const byte KilledCritter = 4;
        public const byte KilledCreature = 5;
    }

    public static class CritterIntent
    {
        public const byte Eat       = 1;
        public const byte Attack    = 2;
        public const byte Reproduce = 4;
    }

    public sealed class CritterStore : IDisposable
    {
        public static int LiveStores { get; private set; }

        private NativeArray<float2> _pos;
        private NativeArray<float>  _heading;
        private NativeArray<float>  _speed;
        private NativeArray<float>  _energy;
        private NativeArray<float>  _age;
        private NativeArray<byte>   _species;
        private NativeArray<byte>   _state;
        private NativeArray<float>  _genome;

        private NativeArray<float> _sense;
        private NativeArray<float> _output;
        private NativeArray<byte>  _intent;
        private NativeArray<int>   _target;
        private NativeArray<float> _targetDist;
        private NativeArray<float> _drain;
        private NativeArray<int>   _bucketOf;
        private NativeArray<int>   _items;
        private NativeArray<int>   _cellEnd;

        private bool _disposed;

        public int Count { get; private set; }
        public int Capacity { get; private set; }
        public int Mask { get; private set; }

        public NativeArray<float2> Pos => _pos;
        public NativeArray<float>  Heading => _heading;
        public NativeArray<float>  Speed => _speed;
        public NativeArray<float>  Energy => _energy;
        public NativeArray<float>  Age => _age;
        public NativeArray<byte>   Species => _species;
        public NativeArray<byte>   State => _state;
        public NativeArray<float>  Genome => _genome;

        public NativeArray<float> Sense => _sense;
        public NativeArray<float> Output => _output;
        public NativeArray<byte>  Intent => _intent;
        public NativeArray<int>   Target => _target;
        public NativeArray<float> TargetDist => _targetDist;
        public NativeArray<float> Drain => _drain;
        public NativeArray<int>   BucketOf => _bucketOf;
        public NativeArray<int>   Items => _items;
        public NativeArray<int>   CellEnd => _cellEnd;

        public CritterStore(int capacity)
        {
            Capacity = math.max(capacity, 16);
            Allocate(Capacity, 0);
            LiveStores++;
        }

        public static int GenomeOffset(int index) => index * CritterGenome.Count;

        public void EnsureCapacity(int needed)
        {
            if (needed <= Capacity) return;
            int capacity = Capacity;
            while (capacity < needed) capacity *= 2;
            Allocate(capacity, Count);
        }

        public int Add(float2 position, float heading, byte species, float energy)
        {
            EnsureCapacity(Count + 1);
            int i = Count++;
            _pos[i]     = position;
            _heading[i] = heading;
            _speed[i]   = 0f;
            _energy[i]  = energy;
            _age[i]     = 0f;
            _species[i] = species;
            _state[i]   = CritterState.Alive;
            _intent[i]  = 0;
            _target[i]  = -1;
            _drain[i]   = 0f;
            return i;
        }

        public void RemoveSwapBack(int index)
        {
            int last = Count - 1;
            if ((uint)index > (uint)last) return;
            if (index != last)
            {
                _pos[index]     = _pos[last];
                _heading[index] = _heading[last];
                _speed[index]   = _speed[last];
                _energy[index]  = _energy[last];
                _age[index]     = _age[last];
                _species[index] = _species[last];
                _state[index]   = _state[last];
                _intent[index]  = _intent[last];
                _target[index]  = _target[last];
                _drain[index]   = _drain[last];
                int src = last * CritterGenome.Count;
                int dst = index * CritterGenome.Count;
                for (int g = 0; g < CritterGenome.Count; g++) _genome[dst + g] = _genome[src + g];
            }
            Count = last;
        }

        public void Clear() => Count = 0;

        private void Allocate(int capacity, int keep)
        {
            var pos     = new NativeArray<float2>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var heading = new NativeArray<float>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var speed   = new NativeArray<float>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var energy  = new NativeArray<float>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var age     = new NativeArray<float>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var species = new NativeArray<byte>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var state   = new NativeArray<byte>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var genome  = new NativeArray<float>(capacity * CritterGenome.Count, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var sense   = new NativeArray<float>(capacity * CritterSense.Count, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var output  = new NativeArray<float>(capacity * CritterOutput.Count, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var intent  = new NativeArray<byte>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var target  = new NativeArray<int>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var targetDist = new NativeArray<float>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var drain   = new NativeArray<float>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var bucketOf = new NativeArray<int>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var items   = new NativeArray<int>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);

            int buckets = math.max(64, math.ceilpow2(capacity / 2));
            var cellEnd = new NativeArray<int>(buckets + 1, Allocator.Persistent, NativeArrayOptions.ClearMemory);

            if (keep > 0)
            {
                NativeArray<float2>.Copy(_pos, pos, keep);
                NativeArray<float>.Copy(_heading, heading, keep);
                NativeArray<float>.Copy(_speed, speed, keep);
                NativeArray<float>.Copy(_energy, energy, keep);
                NativeArray<float>.Copy(_age, age, keep);
                NativeArray<byte>.Copy(_species, species, keep);
                NativeArray<byte>.Copy(_state, state, keep);
                NativeArray<float>.Copy(_genome, genome, keep * CritterGenome.Count);
                NativeArray<float>.Copy(_sense, sense, keep * CritterSense.Count);
                NativeArray<float>.Copy(_output, output, keep * CritterOutput.Count);
                NativeArray<byte>.Copy(_intent, intent, keep);
                NativeArray<int>.Copy(_target, target, keep);
                NativeArray<float>.Copy(_targetDist, targetDist, keep);
                NativeArray<float>.Copy(_drain, drain, keep);
            }

            DisposeArrays();

            _pos = pos; _heading = heading; _speed = speed; _energy = energy; _age = age;
            _species = species; _state = state; _genome = genome;
            _sense = sense; _output = output; _intent = intent; _target = target; _targetDist = targetDist;
            _drain = drain; _bucketOf = bucketOf; _items = items; _cellEnd = cellEnd;
            Capacity = capacity;
            Mask = buckets - 1;
        }

        private void DisposeArrays()
        {
            if (_pos.IsCreated) _pos.Dispose();
            if (_heading.IsCreated) _heading.Dispose();
            if (_speed.IsCreated) _speed.Dispose();
            if (_energy.IsCreated) _energy.Dispose();
            if (_age.IsCreated) _age.Dispose();
            if (_species.IsCreated) _species.Dispose();
            if (_state.IsCreated) _state.Dispose();
            if (_genome.IsCreated) _genome.Dispose();
            if (_sense.IsCreated) _sense.Dispose();
            if (_output.IsCreated) _output.Dispose();
            if (_intent.IsCreated) _intent.Dispose();
            if (_target.IsCreated) _target.Dispose();
            if (_targetDist.IsCreated) _targetDist.Dispose();
            if (_drain.IsCreated) _drain.Dispose();
            if (_bucketOf.IsCreated) _bucketOf.Dispose();
            if (_items.IsCreated) _items.Dispose();
            if (_cellEnd.IsCreated) _cellEnd.Dispose();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            DisposeArrays();
            LiveStores--;
        }
    }
}
