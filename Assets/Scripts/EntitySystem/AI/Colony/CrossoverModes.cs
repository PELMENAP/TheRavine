public static class CrossoverModes
{
    private static readonly string[] Names = { "uniform", "linked" };

    public static string Name(CrossoverMode mode) => (uint)mode < (uint)Names.Length ? Names[(int)mode] : Names[0];

    public static CrossoverMode Draw(SimulationRules rules, bool wild)
        => !wild && RavineRandom.RangeFloat() < rules.LinkedCrossoverFraction ? CrossoverMode.Linked : CrossoverMode.Uniform;

    public static CrossoverMode Of(ColonyState colony) => colony != null ? colony.Crossover : CrossoverMode.Uniform;

    public static void Recombine(CrossoverMode mode, in GeneticParameters a, in GeneticParameters b, out GeneticParameters child)
    {
        if (mode == CrossoverMode.Linked)
        {
            var rng = new XorShift32((uint)RavineRandom.RangeInt(1, int.MaxValue));
            GeneticParameters.LinkedCrossover(in a, in b, out child, ref rng);
        }
        else GeneticParameters.Crossover(in a, in b, out child);
    }
}
