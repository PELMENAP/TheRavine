using System;
using Unity.Collections;
using Unity.Mathematics;
using TheRavine.EntityControl.Virology;

namespace TheRavine.EntitySystem.Critters
{
    public static class CritterState
    {
        public const byte Alive         = 1;
        public const byte DeadHunger    = 2;
        public const byte DeadAge       = 3;
        public const byte KilledCritter = 4;
        public const byte KilledCreature = 5;
        public const byte DeadToxic     = 6;
    }

    public static class CritterIntent
    {
        public const byte Eat       = 1;
        public const byte Attack    = 2;
        public const byte Reproduce = 4;
    }

    // Direction index: 0 = +x, counter-clockwise by 45 degrees.
    public static class CritterHeading
    {
        public const float Angle = math.PI / 4f;

        public static int2 StepOf(byte heading)
        {
            int h = heading & 7;
            int dx = (h == 7 || h == 0 || h == 1) ? 1 : (h >= 3 && h <= 5) ? -1 : 0;
            int dz = (h >= 1 && h <= 3) ? 1 : (h >= 5 && h <= 7) ? -1 : 0;
            return new int2(dx, dz);
        }

        // The heading whose step points most nearly along the cell offset.
        public static byte Toward(int2 delta)
            => (byte)(((int)math.round(math.atan2(delta.y, delta.x) * (4f / math.PI))) & 7);

        public static int Chebyshev(int2 a, int2 b) => math.max(math.abs(a.x - b.x), math.abs(a.y - b.y));

        // Unit vector in world axes (x, z).
        public static float2 Forward(byte heading)
        {
            float a = (heading & 7) * Angle;
            return new float2(math.cos(a), math.sin(a));
        }
    }

    public sealed class CritterStore : IDisposable
    {
        public static int LiveStores { get; private set; }
        private const int MinBuckets = 1024;

        // _pos is derived from the terrain cell (cell centre in world units) and written wherever the cell changes.
        private NativeArray<int2>   _cell;
        private NativeArray<int2>   _prev;
        private NativeArray<float2> _pos;
        private NativeArray<byte>   _heading;
        private NativeArray<float>  _headAcc;
        private NativeArray<float>  _stepAcc;
        private NativeArray<float>  _ground;
        private NativeArray<int>    _gutBlock;
        private NativeArray<float>  _gutTimer;
        private NativeArray<float>  _gutEnergy;
        private NativeArray<int2>   _stepTo;
        private NativeArray<byte>   _wantStep;
        private NativeArray<byte>   _moved;
        private NativeArray<float>  _speed;
        private NativeArray<float>  _energy;
        private NativeArray<float>  _age;
        private NativeArray<byte>   _species;
        private NativeArray<byte>   _state;
        private NativeArray<float>  _genome;
        // A stable id per critter (generation << 32 | handle slot); the store reorders on removal.
        private NativeArray<long>   _id;
        private NativeArray<int>    _handleDense;
        private NativeArray<int>    _handleGen;
        private NativeArray<int>    _handleFree;
        private int _handleNext;
        private int _handleFreeCount;
        private NativeArray<byte>   _grazing;
        private NativeArray<float>  _load;
        private ViralPayload[]      _strain;
        private NativeArray<byte>   _flee;
        // A committed movement leg: the target cell and the seconds left; the leg is active while LegTime is above 0.
        private NativeArray<int2>   _legTarget;
        private NativeArray<float>  _legTime;
        // Time that passed but is not lived yet: a far critter waits and then lives all of it in one step.
        private NativeArray<float>  _owed;
        private NativeArray<byte>   _owedTicks;
        // What this tick covers for the critter, 0 while it waits, and whether it decides anew.
        private NativeArray<float>  _lived;
        private NativeArray<byte>   _livedTicks;
        private NativeArray<byte>   _thinks;
        private NativeArray<byte>   _sinceThought;
        private NativeArray<byte>   _sinceSearch;
        private NativeArray<byte>   _strainHost;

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

        public NativeArray<int2>   Cell => _cell;
        public NativeArray<int2>   Prev => _prev;
        public NativeArray<float2> Pos => _pos;
        public NativeArray<byte>   Heading => _heading;
        public NativeArray<float>  HeadAcc => _headAcc;
        public NativeArray<float>  StepAcc => _stepAcc;
        public NativeArray<float>  Ground => _ground;
        public NativeArray<int>    GutBlock => _gutBlock;
        public NativeArray<float>  GutTimer => _gutTimer;
        public NativeArray<float>  GutEnergy => _gutEnergy;
        public NativeArray<int2>   StepTo => _stepTo;
        public NativeArray<byte>   WantStep => _wantStep;
        public NativeArray<byte>   Moved => _moved;
        public NativeArray<float>  Speed => _speed;
        public NativeArray<float>  Energy => _energy;
        public NativeArray<float>  Age => _age;
        public NativeArray<byte>   Species => _species;
        public NativeArray<byte>   State => _state;
        public NativeArray<float>  Genome => _genome;
        public NativeArray<long>   Id => _id;
        public NativeArray<byte>   Grazing => _grazing;
        public NativeArray<float>  Load => _load;
        public NativeArray<byte>   Flee => _flee;
        public NativeArray<int2>   LegTarget => _legTarget;
        public NativeArray<float>  LegTime => _legTime;
        public NativeArray<float>  Owed => _owed;
        public NativeArray<byte>   OwedTicks => _owedTicks;
        public NativeArray<float>  Lived => _lived;
        public NativeArray<byte>   LivedTicks => _livedTicks;
        public NativeArray<byte>   Thinks => _thinks;
        public NativeArray<byte>   SinceThought => _sinceThought;
        public NativeArray<byte>   SinceSearch => _sinceSearch;
        public ViralPayload[]      Strain => _strain;
        // The species the strain of a carrier is adapted to.
        public NativeArray<byte>   StrainHost => _strainHost;

        public bool TryFind(long id, out int index)
        {
            index = -1;
            int slot = (int)(id & 0xFFFFFFFFL);
            if ((uint)slot >= (uint)_handleNext || (int)(id >> 32) != _handleGen[slot]) return false;
            int dense = _handleDense[slot];
            if ((uint)dense >= (uint)Count || _id[dense] != id) return false;
            index = dense;
            return true;
        }

        public void SetStrain(int index, ref ViralPayload payload, byte host)
        {
            _strainHost[index] = host;
            if (_strain == null) _strain = new ViralPayload[Capacity];
            else if (_strain.Length < Capacity) Array.Resize(ref _strain, Capacity);
            ViralPayloadPool.Release(ref _strain[index]);
            _strain[index] = payload;
            payload = default;
        }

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

        public static int2 CellOf(float2 position)
            => new int2((int)math.floor(position.x * CritterWorldView.CellScale), (int)math.floor(position.y * CritterWorldView.CellScale));

        public static float2 CenterOf(int2 cell)
            => new float2((cell.x + 0.5f) * TheRavine.Generator.MapGenerator.TerrainScale, (cell.y + 0.5f) * TheRavine.Generator.MapGenerator.TerrainScale);

        public static byte HeadingOf(float radians)
            => (byte)(((int)math.round(radians * (4f / math.PI))) & 7);

        public int Add(float2 position, float heading, byte species, float energy)
            => AddCell(CellOf(position), HeadingOf(heading), species, energy);

        public int AddCell(int2 cell, byte heading, byte species, float energy)
        {
            EnsureCapacity(Count + 1);
            int i = Count++;
            _cell[i]     = cell;
            _prev[i]     = cell;
            _pos[i]      = CenterOf(cell);
            _heading[i]  = (byte)(heading & 7);
            _headAcc[i]  = 0f;
            _stepAcc[i]  = 0f;
            _ground[i]   = 1f;
            _gutBlock[i] = -1;
            _gutTimer[i] = 0f;
            _gutEnergy[i] = 0f;
            _stepTo[i]   = cell;
            _wantStep[i] = 0;
            _moved[i]    = 0;
            _speed[i]    = 0f;
            _energy[i]   = energy;
            _age[i]      = 0f;
            _species[i]  = species;
            _state[i]    = CritterState.Alive;
            _intent[i]   = 0;
            _target[i]   = -1;
            _drain[i]    = 0f;
            _grazing[i]  = 0;
            _load[i]     = 0f;
            _flee[i]     = 0;
            _legTarget[i] = cell;
            _legTime[i]  = 0f;
            _owed[i]     = 0f;
            _owedTicks[i] = 0;
            _lived[i]    = 0f;
            _livedTicks[i] = 0;
            _thinks[i]   = 0;
            if (_strain != null) _strain[i] = default;

            int slot;
            if (_handleFreeCount > 0) slot = _handleFree[--_handleFreeCount];
            else slot = _handleNext++;
            _handleDense[slot] = i;
            _id[i] = ((long)_handleGen[slot] << 32) | (uint)slot;
            // Longer than any interval, so the first tick thinks and searches; the slot spreads the later ones over the ticks.
            _sinceThought[i] = _sinceSearch[i] = (byte)(128 | (slot & 63));
            return i;
        }

        public void RemoveSwapBack(int index)
        {
            int last = Count - 1;
            if ((uint)index > (uint)last) return;

            // A strain still held here goes back to the pool; a corpse inheriting it is taken out first.
            if (_strain != null) ViralPayloadPool.Release(ref _strain[index]);
            int freed = (int)(_id[index] & 0xFFFFFFFFL);
            _handleGen[freed]++;
            _handleFree[_handleFreeCount++] = freed;
            if (index != last)
            {
                _id[index] = _id[last];
                _handleDense[(int)(_id[index] & 0xFFFFFFFFL)] = index;
                _grazing[index] = _grazing[last];
                _load[index] = _load[last];
                _flee[index] = _flee[last];
                _legTarget[index] = _legTarget[last];
                _legTime[index] = _legTime[last];
                _owed[index] = _owed[last];
                _owedTicks[index] = _owedTicks[last];
                _sinceThought[index] = _sinceThought[last];
                _sinceSearch[index] = _sinceSearch[last];
                _strainHost[index] = _strainHost[last];
                if (_strain != null)
                {
                    _strain[index] = _strain[last];
                    _strain[last] = default;
                }
                _cell[index]    = _cell[last];
                _prev[index]    = _prev[last];
                _pos[index]     = _pos[last];
                _heading[index] = _heading[last];
                _headAcc[index] = _headAcc[last];
                _stepAcc[index] = _stepAcc[last];
                _ground[index]  = _ground[last];
                _gutBlock[index] = _gutBlock[last];
                _gutTimer[index] = _gutTimer[last];
                _gutEnergy[index] = _gutEnergy[last];
                _stepTo[index]  = _stepTo[last];
                _wantStep[index] = _wantStep[last];
                _moved[index]   = _moved[last];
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
                // A decision outlives its tick, so it moves with the critter.
                NativeArray<float>.Copy(_sense, last * CritterSense.Count, _sense, index * CritterSense.Count, CritterSense.Count);
                NativeArray<float>.Copy(_output, last * CritterOutput.Count, _output, index * CritterOutput.Count, CritterOutput.Count);
            }
            Count = last;
        }

        // The block grid has one bucket per 8x8 food block of every world slot.
        // Call it before a job reads the grid.
        public void EnsureBuckets(int buckets)
        {
            if (_cellEnd.IsCreated && _cellEnd.Length > buckets) return;
            if (_cellEnd.IsCreated) _cellEnd.Dispose();
            _cellEnd = new NativeArray<int>(math.max(buckets, MinBuckets) + 1, Allocator.Persistent, NativeArrayOptions.ClearMemory);
        }

        private void ReleaseStrains()
        {
            if (_strain == null) return;
            for (int i = 0; i < Count && i < _strain.Length; i++) ViralPayloadPool.Release(ref _strain[i]);
        }

        public void Clear()
        {
            ReleaseStrains();
            for (int s = 0; s < _handleNext; s++) _handleGen[s]++;
            _handleNext = 0;
            _handleFreeCount = 0;
            Count = 0;
        }

        private void Allocate(int capacity, int keep)
        {
            var cell    = new NativeArray<int2>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var prev    = new NativeArray<int2>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var pos     = new NativeArray<float2>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var heading = new NativeArray<byte>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var headAcc = new NativeArray<float>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var stepAcc = new NativeArray<float>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var ground  = new NativeArray<float>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var gutBlock = new NativeArray<int>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var gutTimer = new NativeArray<float>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var gutEnergy = new NativeArray<float>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var stepTo  = new NativeArray<int2>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var wantStep = new NativeArray<byte>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var moved   = new NativeArray<byte>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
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
            var id      = new NativeArray<long>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var handleDense = new NativeArray<int>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var handleGen = new NativeArray<int>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var handleFree = new NativeArray<int>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var grazing = new NativeArray<byte>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var load    = new NativeArray<float>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var flee    = new NativeArray<byte>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var legTarget = new NativeArray<int2>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var legTime = new NativeArray<float>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var owed = new NativeArray<float>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var owedTicks = new NativeArray<byte>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var lived = new NativeArray<float>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var livedTicks = new NativeArray<byte>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var thinks = new NativeArray<byte>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var sinceThought = new NativeArray<byte>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var sinceSearch = new NativeArray<byte>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            var strainHost = new NativeArray<byte>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);

            int buckets = math.max(MinBuckets, _cellEnd.IsCreated ? _cellEnd.Length - 1 : 0);
            var cellEnd = new NativeArray<int>(buckets + 1, Allocator.Persistent, NativeArrayOptions.ClearMemory);

            if (keep > 0)
            {
                NativeArray<int2>.Copy(_cell, cell, keep);
                NativeArray<int2>.Copy(_prev, prev, keep);
                NativeArray<float2>.Copy(_pos, pos, keep);
                NativeArray<byte>.Copy(_heading, heading, keep);
                NativeArray<float>.Copy(_headAcc, headAcc, keep);
                NativeArray<float>.Copy(_stepAcc, stepAcc, keep);
                NativeArray<float>.Copy(_ground, ground, keep);
                NativeArray<int>.Copy(_gutBlock, gutBlock, keep);
                NativeArray<float>.Copy(_gutTimer, gutTimer, keep);
                NativeArray<float>.Copy(_gutEnergy, gutEnergy, keep);
                NativeArray<int2>.Copy(_stepTo, stepTo, keep);
                NativeArray<byte>.Copy(_wantStep, wantStep, keep);
                NativeArray<byte>.Copy(_moved, moved, keep);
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
                NativeArray<long>.Copy(_id, id, keep);
                NativeArray<byte>.Copy(_grazing, grazing, keep);
                NativeArray<float>.Copy(_load, load, keep);
                NativeArray<byte>.Copy(_flee, flee, keep);
                NativeArray<int2>.Copy(_legTarget, legTarget, keep);
                NativeArray<float>.Copy(_legTime, legTime, keep);
                NativeArray<float>.Copy(_owed, owed, keep);
                NativeArray<byte>.Copy(_owedTicks, owedTicks, keep);
                NativeArray<byte>.Copy(_sinceThought, sinceThought, keep);
                NativeArray<byte>.Copy(_sinceSearch, sinceSearch, keep);
                NativeArray<byte>.Copy(_strainHost, strainHost, keep);
            }
            if (_handleDense.IsCreated)
            {
                int used = math.min(_handleNext, _handleDense.Length);
                NativeArray<int>.Copy(_handleDense, handleDense, used);
                NativeArray<int>.Copy(_handleGen, handleGen, used);
                NativeArray<int>.Copy(_handleFree, handleFree, math.min(_handleFreeCount, _handleFree.Length));
            }
            if (_strain != null && _strain.Length < capacity) Array.Resize(ref _strain, capacity);

            DisposeArrays();

            _cell = cell; _prev = prev; _headAcc = headAcc; _stepAcc = stepAcc; _ground = ground; _stepTo = stepTo;
            _gutBlock = gutBlock; _gutTimer = gutTimer; _gutEnergy = gutEnergy;
            _wantStep = wantStep; _moved = moved;
            _pos = pos; _heading = heading; _speed = speed; _energy = energy; _age = age;
            _species = species; _state = state; _genome = genome;
            _sense = sense; _output = output; _intent = intent; _target = target; _targetDist = targetDist;
            _id = id; _handleDense = handleDense; _handleGen = handleGen; _handleFree = handleFree;
            _grazing = grazing; _load = load; _flee = flee; _legTarget = legTarget; _legTime = legTime;
            _owed = owed; _owedTicks = owedTicks; _lived = lived; _livedTicks = livedTicks;
            _thinks = thinks; _sinceThought = sinceThought; _sinceSearch = sinceSearch; _strainHost = strainHost;
            _drain = drain; _bucketOf = bucketOf; _items = items; _cellEnd = cellEnd;
            Capacity = capacity;
        }

        private void DisposeArrays()
        {
            if (_cell.IsCreated) _cell.Dispose();
            if (_prev.IsCreated) _prev.Dispose();
            if (_headAcc.IsCreated) _headAcc.Dispose();
            if (_stepAcc.IsCreated) _stepAcc.Dispose();
            if (_ground.IsCreated) _ground.Dispose();
            if (_gutBlock.IsCreated) _gutBlock.Dispose();
            if (_gutTimer.IsCreated) _gutTimer.Dispose();
            if (_gutEnergy.IsCreated) _gutEnergy.Dispose();
            if (_stepTo.IsCreated) _stepTo.Dispose();
            if (_wantStep.IsCreated) _wantStep.Dispose();
            if (_moved.IsCreated) _moved.Dispose();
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
            if (_id.IsCreated) _id.Dispose();
            if (_handleDense.IsCreated) _handleDense.Dispose();
            if (_handleGen.IsCreated) _handleGen.Dispose();
            if (_handleFree.IsCreated) _handleFree.Dispose();
            if (_grazing.IsCreated) _grazing.Dispose();
            if (_load.IsCreated) _load.Dispose();
            if (_flee.IsCreated) _flee.Dispose();
            if (_legTarget.IsCreated) _legTarget.Dispose();
            if (_legTime.IsCreated) _legTime.Dispose();
            if (_owed.IsCreated) _owed.Dispose();
            if (_owedTicks.IsCreated) _owedTicks.Dispose();
            if (_lived.IsCreated) _lived.Dispose();
            if (_livedTicks.IsCreated) _livedTicks.Dispose();
            if (_thinks.IsCreated) _thinks.Dispose();
            if (_sinceThought.IsCreated) _sinceThought.Dispose();
            if (_sinceSearch.IsCreated) _sinceSearch.Dispose();
            if (_strainHost.IsCreated) _strainHost.Dispose();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ReleaseStrains();
            DisposeArrays();
            LiveStores--;
        }
    }
}
