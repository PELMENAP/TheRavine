// The recipes a line or a colony knows, one bit for the number of an attractor. A bit without an attractor is kept and says nothing.
public struct RecipeMemory
{
    public ulong Bits;

    public RecipeMemory(ulong bits) => Bits = bits;

    public readonly bool Knows(int number) => (uint)number <= CraftAttractor.MaxNumber && (Bits >> number & 1UL) != 0UL;

    public void Learn(int number)
    {
        if ((uint)number <= CraftAttractor.MaxNumber) Bits |= 1UL << number;
    }

    public void Join(RecipeMemory other) => Bits |= other.Bits;

    // What is left to the next body of a line: everything with an heir, nothing without one.
    public readonly RecipeMemory Passed(bool heir) => heir ? this : default;
}
