using System;
using Unity.Collections;

namespace TheRavine.EntitySystem.Biosphere
{
    // One library per world. Only offsets survive a tick, so growing the list between jobs cannot invalidate a cell.
    public sealed class CellPrograms : IDisposable
    {
        private const int Size = CellProgram.GenomeSize;
        private NativeList<GeneInstruction> _code = new(CellProgram.MaxSpecies * Size, Allocator.Persistent);
        private NativeArray<int> _founders = new(CellProgram.MaxSpecies, Allocator.Persistent);

        internal NativeArray<GeneInstruction> Code => _code.AsArray();
        internal NativeArray<int> Founders => _founders;

        public void BindFounders(NativeArray<CellGene> genes)
        {
            for (int k = 0; k < genes.Length / Size; k++)
                _founders[k] = Intern(genes, k * Size);
        }

        // Only founders and incoming seeds can introduce instructions. Division never needs a lookup.
        internal int Intern(NativeArray<CellGene> genes, int start)
        {
            int end = _code.Length;
            for (int offset = 0; offset < end; offset += Size)
            {
                int g = 0;
                while (g < Size && _code[offset + g].Matches(genes[start + g])) g++;
                if (g == Size) return offset;
            }
            for (int g = 0; g < Size; g++) _code.Add(new GeneInstruction(genes[start + g]));
            return end;
        }

        public void Dispose()
        {
            if (_code.IsCreated) _code.Dispose();
            if (_founders.IsCreated) _founders.Dispose();
        }
    }
}
