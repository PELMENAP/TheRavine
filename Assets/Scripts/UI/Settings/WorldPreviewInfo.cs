using System.Globalization;
using System.Text;
using UnityEngine;

namespace TheRavine.Base
{
    public readonly struct WorldPreviewData
    {
        public readonly bool HasData;
        public readonly int Seed;
        public readonly int CycleCount;
        public readonly int Generation;
        public readonly float TimeScale;
        public readonly float Entropy;
        public readonly DifficultyLevel Difficulty;
        public readonly bool GenerateRivers;
        public readonly bool GenerateStructures;
        public readonly bool FeatureEconomy;
        public readonly int StartingSettlements;
        public readonly int MaxEntityCount;

        public WorldPreviewData(
            bool hasData,
            int seed,
            int cycleCount,
            int generation,
            float timeScale,
            float entropy,
            DifficultyLevel difficulty,
            bool generateRivers,
            bool generateStructures,
            bool featureEconomy,
            int startingSettlements,
            int maxEntityCount)
        {
            HasData = hasData;
            Seed = seed;
            CycleCount = cycleCount;
            Generation = generation;
            TimeScale = timeScale;
            Entropy = entropy;
            Difficulty = difficulty;
            GenerateRivers = generateRivers;
            GenerateStructures = generateStructures;
            FeatureEconomy = featureEconomy;
            StartingSettlements = startingSettlements;
            MaxEntityCount = maxEntityCount;
        }

        public static WorldPreviewData From(WorldState state, WorldConfiguration config)
        {
            if (state == null) return default;
            float entropy = float.IsFinite(state.entropy) ? Mathf.Clamp01(state.entropy) : 0f;
            bool hasConfig = config != null;
            return new WorldPreviewData(
                true,
                state.seed,
                Mathf.Max(0, state.cycleCount),
                Mathf.Max(0, state.lineGeneration),
                hasConfig ? config.timeScale : 1f,
                entropy,
                hasConfig ? config.difficulty : DifficultyLevel.Normal,
                hasConfig && config.generateRivers,
                hasConfig && config.generateStructures,
                hasConfig && config.featureEconomy,
                hasConfig ? Mathf.Max(0, config.startingSettlements) : 0,
                hasConfig ? Mathf.Max(0, config.maxEntityCount) : 0);
        }

        public static string DifficultyLabel(DifficultyLevel difficulty) => difficulty switch
        {
            DifficultyLevel.Easy => Loc.Get("worlds.easy"),
            DifficultyLevel.Hard => Loc.Get("worlds.hard"),
            DifficultyLevel.Extreme => Loc.Get("worlds.extreme"),
            _ => Loc.Get("worlds.normal"),
        };

        public static string FeaturesSummary(WorldConfiguration config)
        {
            if (config == null) return Loc.Get("worlds.features_none");
            var sb = new StringBuilder();
            void Append(string key)
            {
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append(Loc.Get(key));
            }
            if (config.generateRivers) Append("worlds.rivers");
            if (config.generateStructures) Append("worlds.structures");
            if (config.featureEconomy) Append("worlds.economy");
            return sb.Length > 0 ? sb.ToString() : Loc.Get("worlds.features_none");
        }

        public static string FormatPercent(float value)
            => Mathf.RoundToInt(Mathf.Clamp01(value) * 100f).ToString(CultureInfo.InvariantCulture) + "%";

        // Deterministic ridge sample in [0..1] derived strictly from the world seed.
        public static float SampleRidge(int seed, float t, float layerOffset)
        {
            uint h = unchecked((uint)seed * 0x9E3779B9u + 0x85EBCA6Bu);
            h ^= h >> 13;
            h *= 0xC2B2AE35u;
            h ^= h >> 16;
            float p1 = (h & 0xFFFFu) / 65535f * 6.2831853f;
            float p2 = ((h >> 16) & 0xFFFFu) / 65535f * 6.2831853f;
            float x = Mathf.Clamp01(t);
            float baseWave = Mathf.Sin(x * 6.2831853f * 1.35f + p1 + layerOffset) * 0.24f;
            float detailWave = Mathf.Sin(x * 6.2831853f * 3.1f + p2 - layerOffset * 1.7f) * 0.11f;
            float valley = -Mathf.Exp(-Mathf.Pow((x - (0.35f + 0.3f * Mathf.Sin(p1))) * 4.2f, 2f)) * 0.22f;
            return Mathf.Clamp01(0.56f + baseWave + detailWave + valley);
        }
    }
}
