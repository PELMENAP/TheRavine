using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Biosphere
{
    public enum GeneSensor { Morphogen0 = 0, Morphogen1 = 1, Morphogen2 = 2, Morphogen3 = 3, Energy = 4, Timer = 5, Always = 6 }

    public enum GeneCompare { Above = 0, Below = 1 }

    public enum GeneAction { None = 0, Produce = 1, Divide = 2, Apoptosis = 3, SetType = 4 }

    [Serializable]
    public struct CellGene
    {
        public GeneSensor  sensor;
        public GeneCompare compare;
        public GeneAction  action;
        public int         arg;
        public float       threshold;
        public float       rate;
    }

    public struct CellSense
    {
        public float4 Morphogen;
        public float  Energy;
        public float  Timer;
    }

    public struct CellDecision
    {
        public float4 Produce;
        public int    Type;
        public bool   Divide;
        public bool   Apoptosis;
    }

    public static class CellProgram
    {
        public const int GenomeSize    = 8;
        public const int MaxMorphogens = 4;
        public const int MaxTypes      = 8;
        public const int MaxSpecies    = 8;

        public static float Read(in CellSense sense, GeneSensor sensor)
        {
            switch (sensor)
            {
                case GeneSensor.Morphogen0: return sense.Morphogen.x;
                case GeneSensor.Morphogen1: return sense.Morphogen.y;
                case GeneSensor.Morphogen2: return sense.Morphogen.z;
                case GeneSensor.Morphogen3: return sense.Morphogen.w;
                case GeneSensor.Energy:     return sense.Energy;
                case GeneSensor.Timer:      return sense.Timer;
                case GeneSensor.Always:     return 1f;
                default:                    return 0f;
            }
        }

        public static unsafe CellDecision Step(NativeArray<CellGene> genes, int offset, in CellSense sense, int morphogens, int types)
            => Step((CellGene*)genes.GetUnsafeReadOnlyPtr(), offset, in sense, morphogens, types);

        public static unsafe CellDecision Step(CellGene* genes, int offset, in CellSense sense, int morphogens, int types)
        {
            var d = default(CellDecision);
            for (int g = 0; g < GenomeSize; g++)
            {
                CellGene gene = genes[offset + g];
                if (gene.action == GeneAction.None) continue;

                float v = Read(in sense, gene.sensor);
                bool fire = gene.compare == GeneCompare.Above ? v > gene.threshold : v < gene.threshold;
                if (!fire) continue;

                switch (gene.action)
                {
                    case GeneAction.Produce:
                        if ((uint)gene.arg < (uint)morphogens) d.Produce[gene.arg] += math.max(gene.rate, 0f);
                        break;
                    case GeneAction.Divide:
                        d.Divide = true;
                        break;
                    case GeneAction.Apoptosis:
                        d.Apoptosis = true;
                        break;
                    case GeneAction.SetType:
                        if ((uint)gene.arg < (uint)types) d.Type = gene.arg;
                        break;
                }
            }
            return d;
        }
    }
}
