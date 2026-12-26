using UnityEngine;
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Unity.Mathematics;

[Serializable]
[StructLayout(LayoutKind.Sequential)]
public struct GeneticParameters
{
    public float MoveSpeedMul;
    public float BaseLearningRate;
    public float MaxGradientNorm;
    public float SoftmaxTemperature;
    public float EntropyRegularization;
    public float MaxEnergyMul;
    public float EntropyAlpha;
    public float MetabolismMul;
    public float GaussianNoise;
    public float MutationChance;
    public float DetectionRadiusMul;
    public float Sharpness;
    public float HungerOn;
    public float HungerOff;
    public float SatedFill;
    public float PanicHp;
    public float PanicDanger;
    public float BoidSeparation;
    public float BoidAlignment;
    public float BoidCohesion;
    public float MaxAgeMul;
    public float ImmuneInvestment;
    public float PlanBias0, PlanBias1, PlanBias2, PlanBias3, PlanBias4, PlanBias5, PlanBias6, PlanBias7, PlanBias8;
    public float TetherDrive;
    public float NurseryDrive;
    public float HomeDrive;
    public float PanicHome;
    public float CarryFullMul;
    public float HungryRest;
    public float HuntPersistence;
    public float PlanPatience;
    public float NightRestMul;
    public float CasteAffinityMul;
    public float CasteLearnMul;
    public float ReinterruptMul;
    public float DietCarnivory;
    public float SkillOriginX;
    public float SkillOriginY;
    public float PlastHebb;
    public float PlastStruct;
    public float PlastExplore;
    public float PlastNeed;
    public float Predisposition0, Predisposition1, Predisposition2;
    public float RecombinationRate;
    public float BuildRadius;
    public float BuildElongation;
    public float BuildWallDensity;
    public float BuildRoofShare;
    public float BuildHeight;
    public float BuildOpenings;
    public float BuildOpeningAngle;
    public float BuildStorageShare;
    public float BuildSymmetry;
    public float BuildMaterial;
    public float Obedience;
    public float HandleBias;

    public const int IdxMoveSpeedMul = 0;
    public const int IdxBaseLearningRate = 1;
    public const int IdxMaxGradientNorm = 2;
    public const int IdxSoftmaxTemperature = 3;
    public const int IdxEntropyRegularization = 4;
    public const int IdxMaxEnergyMul = 5;
    public const int IdxEntropyAlpha = 6;
    public const int IdxMetabolismMul = 7;
    public const int IdxGaussianNoise = 8;
    public const int IdxMutationChance = 9;
    public const int IdxDetectionRadiusMul = 10;
    public const int IdxSharpness = 11;
    public const int IdxHungerOn = 12;
    public const int IdxHungerOff = 13;
    public const int IdxSatedFill = 14;
    public const int IdxPanicHp = 15;
    public const int IdxPanicDanger = 16;
    public const int IdxBoidSeparation = 17;
    public const int IdxBoidAlignment = 18;
    public const int IdxBoidCohesion = 19;
    public const int IdxMaxAgeMul = 20;
    public const int IdxImmuneInvestment = 21;
    public const int IdxPlanBias0 = 22;
    public const int PlanBiasCount = 9;
    public const int IdxTetherDrive = IdxPlanBias0 + PlanBiasCount;
    public const int IdxNurseryDrive = IdxTetherDrive + 1;
    public const int IdxHomeDrive = IdxNurseryDrive + 1;
    public const int IdxPanicHome = IdxHomeDrive + 1;
    public const int IdxCarryFullMul = IdxPanicHome + 1;
    public const int IdxHungryRest = IdxCarryFullMul + 1;
    public const int IdxHuntPersistence = IdxHungryRest + 1;
    public const int IdxPlanPatience = IdxHuntPersistence + 1;
    public const int IdxNightRestMul = IdxPlanPatience + 1;
    public const int IdxCasteAffinityMul = IdxNightRestMul + 1;
    public const int IdxCasteLearnMul = IdxCasteAffinityMul + 1;
    public const int IdxReinterruptMul = IdxCasteLearnMul + 1;
    public const int IdxDietCarnivory = IdxReinterruptMul + 1;
    public const int IdxSkillOriginX = IdxDietCarnivory + 1;
    public const int IdxSkillOriginY = IdxSkillOriginX + 1;
    public const int IdxPlastHebb = IdxSkillOriginY + 1;
    public const int IdxPlastStruct = IdxPlastHebb + 1;
    public const int IdxPlastExplore = IdxPlastStruct + 1;
    public const int IdxPlastNeed = IdxPlastExplore + 1;
    public const int IdxPredisposition0 = IdxPlastNeed + 1;
    public const int PredispositionCount = 3;
    public const int IdxRecombinationRate = IdxPredisposition0 + PredispositionCount;
    public const int IdxBuildRadius = IdxRecombinationRate + 1;
    public const int IdxBuildElongation = IdxBuildRadius + 1;
    public const int IdxBuildWallDensity = IdxBuildElongation + 1;
    public const int IdxBuildRoofShare = IdxBuildWallDensity + 1;
    public const int IdxBuildHeight = IdxBuildRoofShare + 1;
    public const int IdxBuildOpenings = IdxBuildHeight + 1;
    public const int IdxBuildOpeningAngle = IdxBuildOpenings + 1;
    public const int IdxBuildStorageShare = IdxBuildOpeningAngle + 1;
    public const int IdxBuildSymmetry = IdxBuildStorageShare + 1;
    public const int IdxBuildMaterial = IdxBuildSymmetry + 1;
    public const int IdxObedience = IdxBuildMaterial + 1;
    public const int IdxHandleBias = IdxObedience + 1;

    public const float DefaultSkillOrigin = 0.5f;
    public const float DefaultPlasticity = 1f;
    public const float NeutralObedience = 1f;

    public static readonly (float min, float max, float mutationScale)[] ParameterRanges = {
        (0.5f, 2f, 0.08f),
        (0.005f, 0.5f, 0.1f),
        (0.5f, 4.0f, 0.3f),
        (0.5f, 5.0f, 0.3f),
        (0.01f, 0.3f, 0.1f),
        (0.5f, 2f, 0.08f),
        (0.05f, 0.5f, 0.1f),
        (0.5f, 2f, 0.08f),
        (0.01f, 0.2f, 0.05f),
        (0.02f, 0.7f, 0.1f),
        (0.2f, 2f, 0.08f),
        (0.2f, 2f, 0.15f),
        (0.2f, 1f, 0.05f),
        (0.3f, 1f, 0.05f),
        (0.2f, 1.3f, 0.05f),
        (0.05f, 0.7f, 0.04f),
        (0.1f, 2f, 0.1f),
        (0f, 2.4f, 0.15f),
        (0f, 2f, 0.15f),
        (0f, 2f, 0.15f),
        (0.3f, 1.7f, 0.05f),
        (0f, 1.2f, 0.1f),
        (-1.2f, 1.2f, 0.15f), (-1.2f, 1.2f, 0.15f), (-1.2f, 1.2f, 0.15f),
        (-1.2f, 1.2f, 0.15f), (-1.2f, 1.2f, 0.15f), (-1.2f, 1.2f, 0.15f),
        (-1.2f, 1.2f, 0.15f), (-1.2f, 1.2f, 0.15f), (-1.2f, 1.2f, 0.15f),
        (0f, 1.2f, 0.1f),
        (0f, 1.3f, 0.1f),
        (0f, 1.2f, 0.1f),
        (0f, 1.3f, 0.1f),
        (0.2f, 2f, 0.1f),
        (0f, 1.4f, 0.1f),
        (0.3f, 2.3f, 0.15f),
        (0.2f, 2.5f, 0.15f),
        (0f, 3f, 0.15f),
        (0f, 3f, 0.15f),
        (0.2f, 3f, 0.15f),
        (0.1f, 2.5f, 0.15f),
        (0f, 2f, 0.1f),
        (0f, 1f, 0.1f),
        (0f, 1f, 0.1f),
        (0f, 2f, 0.15f),
        (0f, 2f, 0.15f),
        (0f, 2f, 0.15f),
        (0f, 2f, 0.15f),
        (-1f, 1f, 0.1f),
        (-1f, 1f, 0.1f),
        (-1f, 1f, 0.1f),
        (0.02f, 0.5f, 0.05f),
        (2f, 7f, 0.5f),
        (0f, 1f, 0.1f),
        (0.3f, 1f, 0.08f),
        (0f, 1f, 0.1f),
        (6f, 12f, 0.5f),
        (1f, 4f, 0.3f),
        (0f, 1f, 0.1f),
        (0f, 1f, 0.1f),
        (0f, 1f, 0.1f),
        (0f, 1f, 0.12f),
        (0f, 2f, 0.1f),
        (-1.2f, 1.2f, 0.15f),
    };

    public static bool IsPhenotypic(int index)
        => index == IdxMoveSpeedMul || index == IdxMaxEnergyMul
        || index == IdxMetabolismMul || index == IdxDetectionRadiusMul
        || IsInstinct(index) || index >= IdxMaxAgeMul;

    public static bool IsInstinct(int index) => index >= IdxHungerOn && index <= IdxBoidCohesion;

    public static void CopyLearningGenes(in GeneticParameters source, ref GeneticParameters target)
    {
        var src = AsReadOnlySpan(in source);
        var dst = AsSpan(ref target);
        for (int i = 0; i < dst.Length; i++)
            if (!IsPhenotypic(i)) dst[i] = src[i];
    }

    public static void ReadPredisposition(in GeneticParameters p, float[] destination)
    {
        var src = AsReadOnlySpan(in p);
        int n = Math.Min(destination.Length, SimulationRules.PredispositionSize);
        for (int i = 0; i < n; i++) destination[i] = src[IdxPredisposition0 + i];
    }

    public readonly float PlanBias(int plan)
        => (uint)plan < PlanBiasCount ? AsReadOnlySpan(in this)[IdxPlanBias0 + plan]
         : plan == (int)PlanKind.Handle ? HandleBias : 0f;

    public static readonly int GeneCount;

    public static readonly int[][] LinkageGroups =
    {
        new[]
        {
            IdxBaseLearningRate, IdxMaxGradientNorm, IdxSoftmaxTemperature, IdxEntropyRegularization, IdxEntropyAlpha,
            IdxGaussianNoise, IdxMutationChance, IdxSharpness, IdxRecombinationRate,
        },
        new[]
        {
            IdxMoveSpeedMul, IdxMaxEnergyMul, IdxMetabolismMul, IdxDetectionRadiusMul, IdxMaxAgeMul, IdxImmuneInvestment,
            IdxDietCarnivory,
        },
        new[]
        {
            IdxHungerOn, IdxHungerOff, IdxSatedFill, IdxPanicHp, IdxPanicDanger, IdxHungryRest, IdxNightRestMul,
            IdxCarryFullMul, IdxReinterruptMul,
        },
        new[] { IdxBoidSeparation, IdxBoidAlignment, IdxBoidCohesion, IdxTetherDrive, IdxHomeDrive, IdxPanicHome },
        new[]
        {
            IdxPlanBias0, IdxPlanBias0 + 1, IdxPlanBias0 + 2, IdxPlanBias0 + 3, IdxPlanBias0 + 4, IdxPlanBias0 + 5,
            IdxPlanBias0 + 6, IdxPlanBias0 + 7, IdxPlanBias0 + 8, IdxPlanPatience, IdxHuntPersistence, IdxNurseryDrive,
            IdxObedience, IdxHandleBias,
        },
        new[]
        {
            IdxCasteAffinityMul, IdxCasteLearnMul, IdxSkillOriginX, IdxSkillOriginY, IdxPlastHebb, IdxPlastStruct,
            IdxPlastExplore, IdxPlastNeed,
        },
        new[]
        {
            IdxBuildRadius, IdxBuildElongation, IdxBuildWallDensity, IdxBuildRoofShare, IdxBuildHeight, IdxBuildOpenings,
            IdxBuildOpeningAngle, IdxBuildStorageShare, IdxBuildSymmetry, IdxBuildMaterial,
        },
        new[] { IdxPredisposition0, IdxPredisposition0 + 1, IdxPredisposition0 + 2 },
    };

    static GeneticParameters()
    {
        GeneCount = Unsafe.SizeOf<GeneticParameters>() / sizeof(float);
        if (GeneCount != ParameterRanges.Length)
            throw new InvalidOperationException(
                $"GeneticParameters: GeneCount({GeneCount}) != ParameterRanges({ParameterRanges.Length})");

        var seen = new bool[GeneCount];
        foreach (var group in LinkageGroups)
            foreach (int gene in group)
            {
                if ((uint)gene >= (uint)GeneCount || seen[gene])
                    throw new InvalidOperationException($"GeneticParameters: linkage groups are not a partition at gene {gene}");
                seen[gene] = true;
            }
        for (int i = 0; i < seen.Length; i++)
            if (!seen[i]) throw new InvalidOperationException($"GeneticParameters: gene {i} is in no linkage group");
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Span<float> AsSpan(ref GeneticParameters p)
        => MemoryMarshal.CreateSpan(
               ref Unsafe.As<GeneticParameters, float>(ref p), GeneCount);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ReadOnlySpan<float> AsReadOnlySpan(in GeneticParameters p)
        => MemoryMarshal.CreateReadOnlySpan(
               ref Unsafe.As<GeneticParameters, float>(ref Unsafe.AsRef(in p)), GeneCount);

    internal static GeneticParameters Neutral
    {
        get
        {
            GeneticParameters p = default;
            var span = AsSpan(ref p);
            for (int i = 0; i < span.Length; i++)
            {
                var (min, max, _) = ParameterRanges[i];
                span[i] = (min + max) * 0.5f;
            }
            return p;
        }
    }

    public static GeneticParameters Default
    {
        get
        {
            GeneticParameters p = default;
            var span = AsSpan(ref p);
            for (int i = 0; i < span.Length; i++)
            {
                var (min, max, _) = ParameterRanges[i];
                span[i] = RavineRandom.RangeFloat(min, max);
            }
            p.SkillOriginX = DefaultSkillOrigin;
            p.SkillOriginY = DefaultSkillOrigin;
            p.PlastHebb = DefaultPlasticity;
            p.PlastStruct = DefaultPlasticity;
            p.PlastExplore = DefaultPlasticity;
            p.PlastNeed = DefaultPlasticity;
            return p;
        }
    }

    public static void Mutate(ref GeneticParameters p)
    {
        var span = AsSpan(ref p);
        float chance = p.MutationChance;

        for (int i = 0; i < span.Length; i++)
        {
            if (RavineRandom.RangeFloat() >= chance) continue;
            var (min, max, scale) = ParameterRanges[i];
            span[i] = math.clamp(span[i] + RavineRandom.RangeFloat(-1f, 1f) * scale, min, max);
        }
    }

    public static void Crossover(in GeneticParameters a, in GeneticParameters b,
        out GeneticParameters child)
    {
        child = default;

        var sa = AsReadOnlySpan(in a);
        var sb = AsReadOnlySpan(in b);
        var sc = AsSpan(ref child);

        for (int i = 0; i < sc.Length; i++)
            sc[i] = RavineRandom.RangeBool() ? sa[i] : sb[i];
        for (int i = 0; i < PredispositionCount; i++)
            sc[IdxPredisposition0 + i] = 0.5f * (sa[IdxPredisposition0 + i] + sb[IdxPredisposition0 + i]);

        Mutate(ref child);
    }

    public static void LinkedCrossover(in GeneticParameters a, in GeneticParameters b,
        out GeneticParameters child, ref XorShift32 rng)
    {
        child = default;

        var sa = AsReadOnlySpan(in a);
        var sb = AsReadOnlySpan(in b);
        var sc = AsSpan(ref child);
        float switchChance = 0.5f * (a.RecombinationRate + b.RecombinationRate);

        foreach (var group in LinkageGroups)
        {
            bool fromA = (rng.NextUInt() & 1u) == 0u;
            for (int k = 0; k < group.Length; k++)
            {
                if (k > 0 && rng.NextFloat() < switchChance) fromA = !fromA;
                int gene = group[k];
                sc[gene] = fromA ? sa[gene] : sb[gene];
            }
        }
        for (int i = 0; i < PredispositionCount; i++)
            sc[IdxPredisposition0 + i] = 0.5f * (sa[IdxPredisposition0 + i] + sb[IdxPredisposition0 + i]);

        Mutate(ref child);
    }

    public GeneticParameters GetMutatedGeneticParameters()
    {
        var copy = this;
        Mutate(ref copy);
        return copy;
    }

    public uint ComputeHash()
    {
        var copy = this;
        var bits = MemoryMarshal.Cast<float, uint>(AsSpan(ref copy));

        uint hash = 2166136261u;
        for (int i = 0; i < bits.Length; i++)
            hash = (hash ^ bits[i]) * 16777619u;
        return hash;
    }
}

public struct XorShift32
{
    private uint state;

    public XorShift32(uint seed) => state = seed == 0 ? 0xA5A5A5A5u : seed;

    public uint NextUInt()
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return state;
    }

    public float NextFloat() => (NextUInt() >> 8) * (1f / 16777216f);

    public int Range(int minInclusive, int maxExclusive)
        => minInclusive + (int)(NextUInt() % (uint)(maxExclusive - minInclusive));
}
