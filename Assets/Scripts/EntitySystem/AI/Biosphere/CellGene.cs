using System;
using Unity.Collections;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Biosphere
{
    public enum GeneSensor { Morphogen0 = 0, Morphogen1 = 1, Morphogen2 = 2, Morphogen3 = 3, Energy = 4, Timer = 5, Always = 6, Bonds = 7, Detritus = 8 }

    public enum GeneCompare { Above = 0, Below = 1 }

    public enum GeneAction { None = 0, Produce = 1, Divide = 2, Apoptosis = 3, SetType = 4, Spore = 5, Adhere = 6, Orient = 7 }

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

    public struct GeneParameters
    {
        public float threshold;
        public float rate;

        public GeneParameters(in CellGene gene)
        {
            threshold = gene.threshold;
            rate = gene.rate;
        }
    }

    public readonly struct GeneInstruction
    {
        public readonly GeneSensor sensor;
        public readonly GeneCompare compare;
        public readonly GeneAction action;
        public readonly int arg;

        public GeneInstruction(in CellGene gene)
        {
            sensor = gene.sensor;
            compare = gene.compare;
            action = gene.action;
            arg = gene.arg;
        }

        public bool Matches(in CellGene gene)
            => sensor == gene.sensor && compare == gene.compare && action == gene.action && arg == gene.arg;

        public CellGene With(in GeneParameters values) => new CellGene
        {
            sensor = sensor, compare = compare, action = action, arg = arg,
            threshold = values.threshold, rate = values.rate
        };
    }

    public struct CellSense
    {
        public float4 Morphogen;
        public float  Energy;
        public float  Timer;
        // Share of the eight neighbour cells this one is bonded to.
        public float  Detritus;
        public float  Bonds;
    }

    public struct CellDecision
    {
        public float4 Produce;
        public int    Type;
        public bool   Divide;
        public bool   Apoptosis;
        // Largest rate of a firing Spore gene, 0..1 of biosphereSporeMaxCells; 0 means no spore.
        public float  Spore;
        // Strength of the strongest firing Adhere gene, 0..1, and its adhesin: cells bond only when both hold the same one.
        public float  Adhesion;
        public float Polarity;
        public int Direction;
        public int    Adhesin;
    }

    public static class CellProgram
    {
        public const int GenomeSize    = 8;
        public const int MaxMorphogens = 4;
        public const int MaxTypes      = 8;
        public const int MaxSpecies    = 16;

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
                case GeneSensor.Detritus: return sense.Detritus;
                case GeneSensor.Bonds:      return sense.Bonds;
                case GeneSensor.Always:     return 1f;
                default:                    return 0f;
            }
        }

        public static unsafe CellDecision Step(NativeArray<CellGene> genes, int offset, in CellSense sense, int morphogens, int types)
        {
            GeneInstruction* program = stackalloc GeneInstruction[GenomeSize];
            GeneParameters* values = stackalloc GeneParameters[GenomeSize];
            for (int g = 0; g < GenomeSize; g++)
            {
                program[g] = new GeneInstruction(genes[offset + g]);
                values[g] = new GeneParameters(genes[offset + g]);
            }
            return Step(program, values, in sense, morphogens, types);
        }

        public static unsafe CellDecision Step(GeneInstruction* program, GeneParameters* values, in CellSense sense, int morphogens, int types)
        {
            var d = default(CellDecision);
            for (int g = 0; g < GenomeSize; g++)
            {
                GeneInstruction gene = program[g];
                if (gene.action == GeneAction.None) continue;

                float v = Read(in sense, gene.sensor);
                bool fire = gene.compare == GeneCompare.Above ? v > values[g].threshold : v < values[g].threshold;
                if (!fire) continue;

                switch (gene.action)
                {
                    case GeneAction.Produce:
                        if ((uint)gene.arg < (uint)morphogens) d.Produce[gene.arg] += math.max(values[g].rate, 0f);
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
                    case GeneAction.Spore:
                        d.Spore = math.max(d.Spore, math.saturate(values[g].rate));
                        break;
                    case GeneAction.Orient:
                        d.Polarity = math.saturate(values[g].rate);
                        d.Direction = gene.arg & 7;
                        break;
                    case GeneAction.Adhere:
                        if (!(values[g].rate > d.Adhesion)) break;
                        d.Adhesion = math.saturate(values[g].rate);
                        d.Adhesin = gene.arg;
                        break;
                }
            }
            return d;
        }
    }
}
