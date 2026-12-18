using Unity.Collections;
using Unity.Mathematics;
using TheRavine.EntitySystem.Biosphere;

// Genome blocks of the cells that fruits came from. A block lives from the fruit's birth until the fruit rots or is eaten;
// an eater that swallows the seed keeps the block until it drops it. Blocks and the free list grow by doubling, never per tick.
public sealed class FruitOrigin
{
    public const int None = -1;
    private const int GenomeSize = CellProgram.GenomeSize;

    private CellGene[] _genes = new CellGene[32 * GenomeSize];
    private int[] _species = new int[32];
    private float[] _toxin = new float[32];
    private int[] _free = new int[32];
    private int _freeCount;
    private int _next;

    public int Live { get; private set; }
    public CellGene[] Genes => _genes;

    public static int OffsetOf(int block) => block * GenomeSize;

    public int SpeciesOf(int block) => (uint)block < (uint)_next ? _species[block] : 0;

    // The toxin dose the fruit carries from the cell that made it; every eater pays it by the same rule.
    public float ToxinOf(int block) => (uint)block < (uint)_next ? _toxin[block] : 0f;

    public int Rent(int species, NativeArray<CellGene> source, int offset, float toxin = 0f)
    {
        int block;
        if (_freeCount > 0) block = _free[--_freeCount];
        else
        {
            block = _next++;
            if (block >= _species.Length)
            {
                int size = _species.Length * 2;
                System.Array.Resize(ref _species, size);
                System.Array.Resize(ref _toxin, size);
                System.Array.Resize(ref _genes, size * GenomeSize);
            }
        }
        _species[block] = species;
        _toxin[block] = toxin;
        int at = block * GenomeSize;
        for (int g = 0; g < GenomeSize; g++) _genes[at + g] = source[offset + g];
        Live++;
        return block;
    }

    public void Release(int block)
    {
        if ((uint)block >= (uint)_next) return;
        if (_freeCount >= _free.Length) System.Array.Resize(ref _free, _free.Length * 2);
        _free[_freeCount++] = block;
        Live--;
    }
}

// Where a swallowed seed is dropped. The biosphere implements it; with no biosphere there is no sink and seeds return to the soil.
public interface ISeedSink
{
    bool TryPlantSeed(float2 position, CellGene[] genes, int offset, int species, float energy);
}

// What a body that carries a seed needs from the world: a place to plant it, the soil to return it to, the block pool.
public interface ISeedSite
{
    bool TryPlantSeed(float2 position, int block, float energy);
    float ReturnSeedToSoil(float2 position, float amount);
    void FreeOrigin(int block);
    float ToxinOf(int block);
}

// One slot of gut: the genome block of a swallowed seed, seconds left, the energy held. Block < 0 is empty.
public struct SeedGut
{
    public int   Block;
    public float Timer;
    public float Energy;

    public static SeedGut Empty => new SeedGut { Block = FruitOrigin.None };
    public readonly bool Held => Block >= 0;
}
