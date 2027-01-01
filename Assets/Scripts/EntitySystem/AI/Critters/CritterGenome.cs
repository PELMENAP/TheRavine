using Unity.Collections;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Critters
{
    public readonly struct CritterGenes
    {
        public readonly float DietPlant;
        public readonly float DietFruit;
        public readonly float DietMeat;
        public readonly float DietCarrion;
        public readonly float DietCell;
        public readonly float DietWood;
        public readonly float DietStone;
        public readonly float Immune;
        public readonly float Speed;
        public readonly float Size;
        public readonly float MaxAge;
        public readonly float LitterEnergy;
        public readonly float MutationScale;

        public CritterGenes(NativeArray<float> block, int offset)
        {
            float plant = math.max(block[offset + CritterGenome.IdxDietPlant], 0f);
            float fruit = math.max(block[offset + CritterGenome.IdxDietFruit], 0f);
            float meat  = math.max(block[offset + CritterGenome.IdxDietMeat], 0f);
            float carrion = math.max(block[offset + CritterGenome.IdxDietCarrion], 0f);
            float cell  = math.max(block[offset + CritterGenome.IdxDietCell], 0f);
            float wood  = math.max(block[offset + CritterGenome.IdxDietWood], 0f);
            float stone = math.max(block[offset + CritterGenome.IdxDietStone], 0f);
            float sum   = plant + fruit + meat + carrion + cell + wood + stone;
            if (sum > 1e-6f)
            {
                float inv = 1f / sum;
                DietPlant = plant * inv;
                DietFruit = fruit * inv;
                DietMeat  = meat * inv;
                DietCarrion = carrion * inv;
                DietCell = cell * inv;
                DietWood = wood * inv;
                DietStone = stone * inv;
            }
            else
            {
                DietPlant = 1f;
                DietFruit = 0f;
                DietMeat  = 0f;
                DietCarrion = 0f;
                DietCell = 0f;
                DietWood = 0f;
                DietStone = 0f;
            }
            Immune        = math.saturate(block[offset + CritterGenome.IdxImmune]);
            Speed         = CritterGenome.SpeedOf(block, offset);
            Size          = math.max(block[offset + CritterGenome.IdxSize], 0.05f);
            MaxAge        = math.max(block[offset + CritterGenome.IdxMaxAge], 1f);
            LitterEnergy  = math.max(block[offset + CritterGenome.IdxLitterEnergy], 0f);
            MutationScale = math.saturate(block[offset + CritterGenome.IdxMutationScale]);
        }
    }

    public static class CritterGenome
    {
        public const int MaxSpecies = 16;
        public const int MaxSense   = 24;
        public const int MaxOutput  = 6;

        public const int WeightsOffset = 0;
        public const int BiasOffset    = MaxOutput * MaxSense;
        public const int ControllerCount = BiasOffset + MaxOutput;

        public const int IdxDietPlant     = ControllerCount;
        public const int IdxDietFruit     = IdxDietPlant + 1;
        public const int IdxDietMeat      = IdxDietFruit + 1;
        public const int IdxSize          = IdxDietMeat + 1;
        public const int IdxMaxAge        = IdxSize + 1;
        public const int IdxLitterEnergy  = IdxMaxAge + 1;
        public const int IdxMutationScale = IdxLitterEnergy + 1;
        public const int IdxDietCarrion   = IdxMutationScale + 1;
        public const int IdxDietCell      = IdxDietCarrion + 1;
        public const int IdxImmune        = IdxDietCell + 1;
        public const int IdxSpeed         = IdxImmune + 1;
        public const int IdxDietWood      = IdxSpeed + 1;
        public const int IdxDietStone     = IdxDietWood + 1;
        public const int Count            = IdxDietStone + 1;

        // Sense slots of the controller arrays written before the wood and stone senses.
        private const int LegacySense = 16;
        private const int LegacyControllerCount = MaxOutput * LegacySense + MaxOutput;

        public const float WeightLimit = 4f;
        public const float SpeedMin = 0.5f;
        public const float SpeedMax = 2f;

        private static readonly float2[] GeneRanges =
        {
            new float2(0f, 1f),
            new float2(0f, 1f),
            new float2(0f, 1f),
            new float2(0.3f, 3f),
            new float2(20f, 2000f),
            new float2(2f, 200f),
            new float2(0f, 1f),
            new float2(0f, 1f),
            new float2(0f, 1f),
            new float2(0f, 1f),
            new float2(SpeedMin, SpeedMax),
            new float2(0f, 1f),
            new float2(0f, 1f),
        };

        // A controller of the old layout re-laid to the present one, weight for weight; any other array is returned as it is.
        public static float[] Upgrade(float[] controller)
        {
            if (controller == null || controller.Length != LegacyControllerCount) return controller;
            var result = new float[ControllerCount];
            for (int o = 0; o < MaxOutput; o++)
            {
                for (int s = 0; s < LegacySense; s++) result[WeightIndex(o, s)] = controller[o * LegacySense + s];
                result[BiasIndex(o)] = controller[MaxOutput * LegacySense + o];
            }
            return result;
        }

        public static float SpeedOf(NativeArray<float> block, int offset)
            => math.clamp(block[offset + IdxSpeed], SpeedMin, SpeedMax);

        public static int WeightIndex(int output, int sense) => WeightsOffset + output * MaxSense + sense;

        public static int BiasIndex(int output) => BiasOffset + output;

        public static float2 RangeOf(int gene)
            => gene < ControllerCount ? new float2(-WeightLimit, WeightLimit) : GeneRanges[gene - ControllerCount];

        public static void Mutate(NativeArray<float> source, int sourceOffset, NativeArray<float> target, int targetOffset,
            float chance, float sigma, ref Random rng)
        {
            float scale = math.saturate(source[sourceOffset + IdxMutationScale]);
            for (int g = 0; g < Count; g++)
            {
                float value = source[sourceOffset + g];
                if (rng.NextFloat() < chance)
                {
                    float2 range = RangeOf(g);
                    value += Gaussian(ref rng) * sigma * scale * (range.y - range.x);
                    value = math.clamp(value, range.x, range.y);
                }
                target[targetOffset + g] = value;
            }
        }

        public static float Gaussian(ref Random rng)
        {
            float u = math.max(rng.NextFloat(), 1e-6f);
            float v = rng.NextFloat();
            return math.sqrt(-2f * math.log(u)) * math.cos(2f * math.PI * v);
        }

        // predatorTurn: the Turn weight on SmallerLat that a meat-eating template gets when it has none.
        public static void WriteTemplate(in SimulationRules.CritterSpeciesRule rule, NativeArray<float> block, int offset, float predatorTurn = 0f)
        {
            for (int g = 0; g < Count; g++) block[offset + g] = 0f;
            var controller = Upgrade(rule.controller);
            if (controller != null)
            {
                int n = math.min(controller.Length, ControllerCount);
                for (int g = 0; g < n; g++) block[offset + g] = math.clamp(controller[g], -WeightLimit, WeightLimit);
            }
            int turnToPrey = offset + WeightIndex(CritterOutput.Turn, CritterSense.SmallerLat);
            if (rule.dietMeat > 0f && predatorTurn > 0f && block[turnToPrey] == 0f) block[turnToPrey] = math.min(predatorTurn, WeightLimit);
            block[offset + IdxDietPlant]     = rule.dietPlant;
            block[offset + IdxDietFruit]     = rule.dietFruit;
            block[offset + IdxDietMeat]      = rule.dietMeat;
            block[offset + IdxDietCarrion]   = rule.dietCarrion;
            block[offset + IdxDietCell]      = rule.dietCell;
            block[offset + IdxDietWood]      = math.saturate(rule.dietWood);
            block[offset + IdxDietStone]     = math.saturate(rule.dietStone);
            block[offset + IdxImmune]        = rule.immune;
            block[offset + IdxSpeed]         = rule.speed > 0f ? math.clamp(rule.speed, SpeedMin, SpeedMax) : 1f;
            block[offset + IdxSize]          = math.clamp(rule.size, 0.3f, 3f);
            block[offset + IdxMaxAge]        = math.clamp(rule.maxAge, 20f, 2000f);
            block[offset + IdxLitterEnergy]  = math.clamp(rule.litterEnergy, 2f, 200f);
            block[offset + IdxMutationScale] = math.saturate(rule.mutationScale);
        }

        public static void Wire(float[] controller, int output, int sense, float weight) => controller[WeightIndex(output, sense)] = weight;

        public static void WireBias(float[] controller, int output, float bias) => controller[BiasIndex(output)] = bias;
    }
}
