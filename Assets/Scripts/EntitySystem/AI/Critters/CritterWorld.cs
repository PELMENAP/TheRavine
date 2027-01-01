using System;
using Unity.Collections;
using Unity.Mathematics;
using TheRavine.Extensions;
using TheRavine.Generator;

namespace TheRavine.EntitySystem.Critters
{
    public struct CritterWorldView
    {
        public const int ChunkShift = 6;
        public const int ChunkSize = 64;
        public const int LandCells = ChunkSize * ChunkSize;
        public const int Blocks = 64;
        public const float CellScale = 1f / MapGenerator.TerrainScale;

        [ReadOnly] public NativeHashMap<long, int>.ReadOnly Slots;
        [ReadOnly] public NativeArray<byte> Land;
        [ReadOnly] public NativeArray<byte> Plant;
        [ReadOnly] public NativeArray<byte> Fruit;
        [ReadOnly] public NativeArray<float> Danger;
        [ReadOnly] public NativeArray<byte> Wood;
        [ReadOnly] public NativeArray<byte> Stone;

        public bool TryLocate(float2 position, out int slot, out int cellIndex, out int block)
        {
            int cx = (int)math.floor(position.x * CellScale);
            int cz = (int)math.floor(position.y * CellScale);
            cellIndex = ((cz & (ChunkSize - 1)) << ChunkShift) + (cx & (ChunkSize - 1));
            block = (((cz & (ChunkSize - 1)) >> 3) << 3) + ((cx & (ChunkSize - 1)) >> 3);
            return Slots.TryGetValue(Position2Int.Pack(cx >> ChunkShift, cz >> ChunkShift), out slot);
        }

        public bool TryLocateCell(int2 cell, out int slot, out int cellIndex, out int block)
        {
            cellIndex = ((cell.y & (ChunkSize - 1)) << ChunkShift) + (cell.x & (ChunkSize - 1));
            block = (((cell.y & (ChunkSize - 1)) >> 3) << 3) + ((cell.x & (ChunkSize - 1)) >> 3);
            return Slots.TryGetValue(Position2Int.Pack(cell.x >> ChunkShift, cell.y >> ChunkShift), out slot);
        }

        public int BucketOfBlock(int bx, int bz)
        {
            if (!Slots.TryGetValue(Position2Int.Pack(bx >> 3, bz >> 3), out int slot)) return -1;
            return slot * Blocks + ((bz & 7) << 3) + (bx & 7);
        }

        public bool IsLand(float2 position)
        {
            if (!TryLocate(position, out int slot, out int cell, out _)) return false;
            return Land[slot * LandCells + cell] != 0;
        }

        public float PlantAt(float2 position, float norm)
        {
            if (!TryLocate(position, out int slot, out _, out int block)) return 0f;
            return math.saturate(Plant[slot * Blocks + block] / norm);
        }

        public float WoodAt(float2 position, float norm)
        {
            if (!TryLocate(position, out int slot, out _, out int block)) return 0f;
            return math.saturate(Wood[slot * Blocks + block] / norm);
        }

        public float StoneAt(float2 position, float norm)
        {
            if (!TryLocate(position, out int slot, out _, out int block)) return 0f;
            return math.saturate(Stone[slot * Blocks + block] / norm);
        }

        public float DangerAt(float2 position)
        {
            if (!TryLocate(position, out int slot, out _, out int block)) return 0f;
            return Danger[slot * Blocks + block];
        }

        public float FruitAt(float2 position, float norm)
        {
            if (!TryLocate(position, out int slot, out _, out int block)) return 0f;
            return math.saturate(Fruit[slot * Blocks + block] / norm);
        }
    }

    public sealed class CritterWorld : IDisposable
    {
        private NativeHashMap<long, int> _slots;
        private NativeArray<byte>  _land;
        private NativeArray<byte>  _plant;
        private NativeArray<byte>  _fruit;
        private NativeArray<byte>  _wood;
        private NativeArray<byte>  _stone;
        private NativeArray<ulong> _foodRows;
        private NativeArray<ulong> _woodRows;
        private NativeArray<ulong> _stoneRows;
        private NativeArray<float> _danger;
        private bool[] _dangerSet = new bool[16];
        private NativeArray<float> _height;
        private NativeArray<byte>  _occupancy;
        private NativeArray<byte>  _maskScratch;
        private NativeArray<float> _heightScratch;
        private long[] _keys = new long[16];
        private long[] _fruitCells = new long[16];
        private long[] _slotKey = new long[16];
        private bool[] _slotUsed = new bool[16];
        private int[] _free = new int[16];
        private int _freeCount;
        private int _slotCount;
        private int _capacity;
        private bool _disposed;

        public float InitialBudget;
        public float[] Budget = new float[16];
        public int[] ChunkCount = new int[16];
        public int[] SpeciesCount = new int[16 * CritterGenome.MaxSpecies];
        public int[] LandCellCount = new int[16];

        public int SlotCount => _slotCount;
        public int Capacity => _capacity;
        public int ChunkTotal { get; private set; }

        public CritterWorld()
        {
            _capacity = 16;
            _slots = new NativeHashMap<long, int>(32, Allocator.Persistent);
            _land  = new NativeArray<byte>(_capacity * CritterWorldView.LandCells, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            _plant = new NativeArray<byte>(_capacity * CritterWorldView.Blocks, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            _fruit = new NativeArray<byte>(_capacity * CritterWorldView.Blocks, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            _danger = new NativeArray<float>(_capacity * CritterWorldView.Blocks, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            _wood = new NativeArray<byte>(_capacity * CritterWorldView.Blocks, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            _stone = new NativeArray<byte>(_capacity * CritterWorldView.Blocks, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            _foodRows  = new NativeArray<ulong>(_capacity * CritterWorldView.ChunkSize, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            _woodRows  = new NativeArray<ulong>(_capacity * CritterWorldView.ChunkSize, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            _stoneRows = new NativeArray<ulong>(_capacity * CritterWorldView.ChunkSize, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            _height = new NativeArray<float>(_capacity * CritterWorldView.LandCells, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            _occupancy = new NativeArray<byte>(_capacity * CritterWorldView.LandCells, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            _maskScratch   = new NativeArray<byte>(CritterWorldView.LandCells, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            _heightScratch = new NativeArray<float>(CritterWorldView.LandCells, Allocator.Persistent, NativeArrayOptions.ClearMemory);
        }

        public CritterWorldView View => new CritterWorldView
        {
            Slots = _slots.AsReadOnly(),
            Land  = _land,
            Plant = _plant,
            Fruit = _fruit,
            Danger = _danger,
            Wood = _wood,
            Stone = _stone,
        };

        // Rows of 64 cells per slot, as of the last RefreshReach.
        public NativeArray<ulong> FoodRows => _foodRows;
        public NativeArray<ulong> WoodRows => _woodRows;
        public NativeArray<ulong> StoneRows => _stoneRows;
        public NativeArray<float> Heights => _height;

        public bool TryGetSlot(long chunkKey, out int slot) => _slots.TryGetValue(chunkKey, out slot);

        public long KeyOfSlot(int slot) => _slotKey[slot];

        public bool SlotUsed(int slot) => (uint)slot < (uint)_slotCount && _slotUsed[slot];

        public bool SlotOf(float2 position, out int slot)
        {
            int cx = (int)math.floor(position.x * CritterWorldView.CellScale);
            int cz = (int)math.floor(position.y * CritterWorldView.CellScale);
            return _slots.TryGetValue(Position2Int.Pack(cx >> CritterWorldView.ChunkShift, cz >> CritterWorldView.ChunkShift), out slot);
        }

        public float HeightAt(float2 position)
        {
            int cx = (int)math.floor(position.x * CritterWorldView.CellScale);
            int cz = (int)math.floor(position.y * CritterWorldView.CellScale);
            if (!_slots.TryGetValue(Position2Int.Pack(cx >> CritterWorldView.ChunkShift, cz >> CritterWorldView.ChunkShift), out int slot)) return 0f;
            int cell = ((cz & (CritterWorldView.ChunkSize - 1)) << CritterWorldView.ChunkShift) + (cx & (CritterWorldView.ChunkSize - 1));
            return _height[slot * CritterWorldView.LandCells + cell];
        }

        // Recounted by the step job every tick and raised by the placements in between.
        public NativeArray<byte> Occupancy => _occupancy;
        public int BucketCount => _capacity * CritterWorldView.Blocks;

        public bool TryOccupy(int slot, int cellIndex, int capacity)
        {
            int at = slot * CritterWorldView.LandCells + cellIndex;
            if (_occupancy[at] >= capacity) return false;
            _occupancy[at]++;
            return true;
        }

        public bool CellFree(int2 cell, int capacity, out int slot, out int cellIndex)
        {
            if (!TryLocateCellManaged(cell, out slot, out cellIndex)) return false;
            return _land[slot * CritterWorldView.LandCells + cellIndex] != 0 && _occupancy[slot * CritterWorldView.LandCells + cellIndex] < capacity;
        }

        public bool TryLocateCellManaged(int2 cell, out int slot, out int cellIndex)
        {
            cellIndex = ((cell.y & (CritterWorldView.ChunkSize - 1)) << CritterWorldView.ChunkShift) + (cell.x & (CritterWorldView.ChunkSize - 1));
            return _slots.TryGetValue(Position2Int.Pack(cell.x >> CritterWorldView.ChunkShift, cell.y >> CritterWorldView.ChunkShift), out slot);
        }

        public bool TryPlaceNear(int2 cell, int capacity, out int2 placed)
        {
            placed = cell;
            if (CellFree(cell, capacity, out int slot, out int idx)) { TryOccupy(slot, idx, capacity); return true; }
            for (int d = 0; d < 8; d++)
            {
                int2 c = cell + CritterHeading.StepOf((byte)d);
                if (!CellFree(c, capacity, out slot, out idx)) continue;
                TryOccupy(slot, idx, capacity);
                placed = c;
                return true;
            }
            return false;
        }

        public bool SlotOfCell(int2 cell, out int slot)
            => _slots.TryGetValue(Position2Int.Pack(cell.x >> CritterWorldView.ChunkShift, cell.y >> CritterWorldView.ChunkShift), out slot);

        public NativeSlice<byte> LandOf(int slot) => _land.Slice(slot * CritterWorldView.LandCells, CritterWorldView.LandCells);

        public void Sync(ICritterEnvironment env, bool refreshFood)
        {
            int n = env.CopyChunkKeys(ref _keys);

            for (int s = 0; s < _slotCount; s++) _slotUsedMark[s] = false;

            for (int i = 0; i < n; i++)
            {
                long key = _keys[i];
                if (_slots.TryGetValue(key, out int slot)) { _slotUsedMark[slot] = true; continue; }

                if (!env.FillLandMask(key, _maskScratch, _heightScratch)) continue;
                slot = Allocate(key);
                _slotUsedMark[slot] = true;
                NativeArray<byte>.Copy(_maskScratch, 0, _land, slot * CritterWorldView.LandCells, CritterWorldView.LandCells);
                NativeArray<float>.Copy(_heightScratch, 0, _height, slot * CritterWorldView.LandCells, CritterWorldView.LandCells);
                int land = 0;
                for (int c = 0; c < CritterWorldView.LandCells; c++) land += _maskScratch[c];
                LandCellCount[slot] = land;
                refreshFood = true;
            }

            for (int s = 0; s < _slotCount; s++)
            {
                if (!_slotUsed[s] || _slotUsedMark[s]) continue;
                Release(s);
            }

            if (refreshFood) RefreshFood(env);
        }

        private bool[] _slotUsedMark = new bool[16];

        public void RefreshDanger(ICritterEnvironment env)
        {
            for (int s = 0; s < _slotCount; s++)
            {
                if (!_slotUsed[s]) continue;
                var blocks = _danger.GetSubArray(s * CritterWorldView.Blocks, CritterWorldView.Blocks);
                if (env.FillDanger(_slotKey[s], blocks)) { _dangerSet[s] = true; continue; }
                if (!_dangerSet[s]) continue;
                for (int b = 0; b < CritterWorldView.Blocks; b++) blocks[b] = 0f;
                _dangerSet[s] = false;
            }
        }

        // Right before the eating: within that pass the rows only lose cells, so an empty 3x3 stays empty.
        public void RefreshReach(ICritterEnvironment env)
        {
            const int rows = CritterWorldView.ChunkSize;
            for (int s = 0; s < _slotCount; s++)
            {
                if (!_slotUsed[s]) continue;
                var food = _foodRows.GetSubArray(s * rows, rows);
                var wood = _woodRows.GetSubArray(s * rows, rows);
                var stone = _stoneRows.GetSubArray(s * rows, rows);
                if (env.FillReachRows(_slotKey[s], food, wood, stone)) continue;
                for (int r = 0; r < rows; r++) food[r] = wood[r] = stone[r] = ulong.MaxValue;
            }
        }

        private readonly byte[] _noFruit = new byte[CritterWorldView.Blocks];

        private void RefreshFood(ICritterEnvironment env)
        {
            ChunkTotal = 0;
            for (int s = 0; s < _slotCount; s++)
            {
                if (!_slotUsed[s]) continue;
                ChunkTotal++;
                env.FillFoodBlocks(_slotKey[s], _plant.GetSubArray(s * CritterWorldView.Blocks, CritterWorldView.Blocks));
                NativeArray<byte>.Copy(_noFruit, 0, _fruit, s * CritterWorldView.Blocks, CritterWorldView.Blocks);
                env.FillGnawBlocks(_slotKey[s], _wood.GetSubArray(s * CritterWorldView.Blocks, CritterWorldView.Blocks),
                    _stone.GetSubArray(s * CritterWorldView.Blocks, CritterWorldView.Blocks));
            }

            int count = env.CopyFruitCells(ref _fruitCells);
            for (int i = 0; i < count; i++)
            {
                long cell = _fruitCells[i];
                int x = Position2Int.GetX(cell);
                int z = Position2Int.GetY(cell);
                if (!_slots.TryGetValue(Position2Int.Pack(x >> CritterWorldView.ChunkShift, z >> CritterWorldView.ChunkShift), out int slot)) continue;

                int block = (((z & 63) >> 3) << 3) + ((x & 63) >> 3);
                int at = slot * CritterWorldView.Blocks + block;
                if (_fruit[at] < 255) _fruit[at]++;
                if (_plant[at] > 0) _plant[at]--;
            }
        }

        private int Allocate(long key)
        {
            int slot;
            if (_freeCount > 0) slot = _free[--_freeCount];
            else
            {
                slot = _slotCount++;
                if (slot >= _capacity) Grow(_capacity * 2);
                if (slot >= _slotKey.Length) GrowManaged(slot + 1);
            }
            _slotKey[slot] = key;
            _slotUsed[slot] = true;
            for (int c = 0; c < CritterWorldView.LandCells; c++) _occupancy[slot * CritterWorldView.LandCells + c] = 0;
            Budget[slot] = InitialBudget;
            ChunkCount[slot] = 0;
            for (int s = 0; s < CritterGenome.MaxSpecies; s++) SpeciesCount[slot * CritterGenome.MaxSpecies + s] = 0;
            for (int b = 0; b < CritterWorldView.Blocks; b++) _danger[slot * CritterWorldView.Blocks + b] = 0f;
            _dangerSet[slot] = false;
            _slots[key] = slot;
            return slot;
        }

        private void Release(int slot)
        {
            _slots.Remove(_slotKey[slot]);
            _slotUsed[slot] = false;
            ChunkCount[slot] = 0;
            if (_freeCount >= _free.Length) Array.Resize(ref _free, _free.Length * 2);
            _free[_freeCount++] = slot;
        }

        private void GrowManaged(int needed)
        {
            int size = math.max(needed, _slotKey.Length * 2);
            Array.Resize(ref _slotKey, size);
            Array.Resize(ref _slotUsed, size);
            Array.Resize(ref _slotUsedMark, size);
            Array.Resize(ref _dangerSet, size);
            Array.Resize(ref Budget, size);
            Array.Resize(ref ChunkCount, size);
            Array.Resize(ref LandCellCount, size);
            Array.Resize(ref SpeciesCount, size * CritterGenome.MaxSpecies);
        }

        private void Grow(int capacity)
        {
            Resize(ref _land, capacity * CritterWorldView.LandCells);
            Resize(ref _occupancy, capacity * CritterWorldView.LandCells);
            Resize(ref _plant, capacity * CritterWorldView.Blocks);
            Resize(ref _fruit, capacity * CritterWorldView.Blocks);
            Resize(ref _wood, capacity * CritterWorldView.Blocks);
            Resize(ref _stone, capacity * CritterWorldView.Blocks);
            Resize(ref _foodRows, capacity * CritterWorldView.ChunkSize);
            Resize(ref _woodRows, capacity * CritterWorldView.ChunkSize);
            Resize(ref _stoneRows, capacity * CritterWorldView.ChunkSize);
            var danger = new NativeArray<float>(capacity * CritterWorldView.Blocks, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            NativeArray<float>.Copy(_danger, danger, _danger.Length);
            _danger.Dispose();
            _danger = danger;
            var height = new NativeArray<float>(capacity * CritterWorldView.LandCells, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            NativeArray<float>.Copy(_height, height, _height.Length);
            _height.Dispose();
            _height = height;
            _capacity = capacity;
        }

        private static void Resize<T>(ref NativeArray<T> array, int length) where T : struct
        {
            var next = new NativeArray<T>(length, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            NativeArray<T>.Copy(array, next, array.Length);
            array.Dispose();
            array = next;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_slots.IsCreated) _slots.Dispose();
            if (_land.IsCreated) _land.Dispose();
            if (_plant.IsCreated) _plant.Dispose();
            if (_fruit.IsCreated) _fruit.Dispose();
            if (_wood.IsCreated) _wood.Dispose();
            if (_stone.IsCreated) _stone.Dispose();
            if (_foodRows.IsCreated) _foodRows.Dispose();
            if (_woodRows.IsCreated) _woodRows.Dispose();
            if (_stoneRows.IsCreated) _stoneRows.Dispose();
            if (_danger.IsCreated) _danger.Dispose();
            if (_height.IsCreated) _height.Dispose();
            if (_occupancy.IsCreated) _occupancy.Dispose();
            if (_maskScratch.IsCreated) _maskScratch.Dispose();
            if (_heightScratch.IsCreated) _heightScratch.Dispose();
        }
    }
}
