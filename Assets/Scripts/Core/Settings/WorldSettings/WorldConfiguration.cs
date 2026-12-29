using UnityEngine;
using System;

namespace TheRavine.Base
{
    public partial class WorldConfiguration : IEquatable<WorldConfiguration>
    {
        public const float MinTimeScale = 0.1f;
        public const float MaxTimeScale = 5f;
        public const int MinEntityCount = 100;
        public const int MaxEntityCount = 5000;
        public const int MinParticleCount = 50;
        public const int MaxParticleCount = 1000;
        public const int MaxAutosaveInterval = 300;

        public string worldName = "New World";
        public int autosaveInterval = 120;
        public float timeScale = 1.0f;
        public int maxEntityCount = 1000;
        public int maxParticleCount = 500;
        public bool generateStructures = false;
        public bool generateRivers = false;
        public bool featureKnowledge = true;
        public bool featureFission = true;
        public bool featureMateLoci = true;
        public bool featureStressSources = true;
        public bool featureSocialRelief = true;
        public bool featureStressContagion = true;
        public bool featurePlayerStress = true;
        public bool featureShelters = true;
        public bool featureBuildings = true;
        public bool featureTransplantTrainGuests = true;
        public bool featurePeriodicGenotype = true;
        public DifficultyLevel difficulty = DifficultyLevel.Normal;
        public long createdTime;
        public long lastModifiedTime;
        public string version = "1.0";
        // Last on purpose: a world saved before this switch reads it as off.
        public bool featureEconomy = true;
        public int startingSettlements = 3;

        public WorldConfiguration()
        {
            var now = DateTimeOffset.Now.ToUnixTimeSeconds();
            createdTime = now;
            lastModifiedTime = now;
        }

        public void CopyFrom(WorldConfiguration other)
        {
            worldName = other.worldName;
            autosaveInterval = other.autosaveInterval;
            timeScale = other.timeScale;
            maxEntityCount = other.maxEntityCount;
            maxParticleCount = other.maxParticleCount;
            generateStructures = other.generateStructures;
            generateRivers = other.generateRivers;
            featureKnowledge = other.featureKnowledge;
            featureFission = other.featureFission;
            featureMateLoci = other.featureMateLoci;
            featureStressSources = other.featureStressSources;
            featureSocialRelief = other.featureSocialRelief;
            featureStressContagion = other.featureStressContagion;
            featurePlayerStress = other.featurePlayerStress;
            featureShelters = other.featureShelters;
            featureBuildings = other.featureBuildings;
            featureTransplantTrainGuests = other.featureTransplantTrainGuests;
            featurePeriodicGenotype = other.featurePeriodicGenotype;
            difficulty = other.difficulty;
            version = other.version;
            createdTime = other.createdTime;
            lastModifiedTime = other.lastModifiedTime;
            featureEconomy = other.featureEconomy;
            startingSettlements = other.startingSettlements;
        }

        public WorldConfiguration Clone()
        {
            var clone = new WorldConfiguration();
            clone.CopyFrom(this);
            return clone;
        }

        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(worldName))
                worldName = "New World";
            
            autosaveInterval = Mathf.Clamp(autosaveInterval, 0, MaxAutosaveInterval);
            timeScale = Mathf.Clamp(timeScale, MinTimeScale, MaxTimeScale);
            maxEntityCount = Mathf.Clamp(maxEntityCount, MinEntityCount, MaxEntityCount);
            maxParticleCount = Mathf.Clamp(maxParticleCount, MinParticleCount, MaxParticleCount);
        }

        public bool Equals(WorldConfiguration other)
        {
            if (other == null) return false;
            
            return worldName == other.worldName &&
                   autosaveInterval == other.autosaveInterval &&
                   Mathf.Approximately(timeScale, other.timeScale) &&
                   maxEntityCount == other.maxEntityCount &&
                   maxParticleCount == other.maxParticleCount &&
                   generateStructures == other.generateStructures &&
                   generateRivers == other.generateRivers &&
                   featureKnowledge == other.featureKnowledge &&
                   featureFission == other.featureFission &&
                   featureMateLoci == other.featureMateLoci &&
                   featureStressSources == other.featureStressSources &&
                   featureSocialRelief == other.featureSocialRelief &&
                   featureStressContagion == other.featureStressContagion &&
                   featurePlayerStress == other.featurePlayerStress &&
                   featureShelters == other.featureShelters &&
                   featureBuildings == other.featureBuildings &&
                   featureTransplantTrainGuests == other.featureTransplantTrainGuests &&
                   featurePeriodicGenotype == other.featurePeriodicGenotype &&
                   startingSettlements == other.startingSettlements &&
                   featureEconomy == other.featureEconomy &&
                   difficulty == other.difficulty;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as WorldConfiguration);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(worldName, autosaveInterval, timeScale, 
                                   maxEntityCount, difficulty);
        }

        public static bool operator ==(WorldConfiguration left, WorldConfiguration right)
        {
            return Equals(left, right);
        }

        public static bool operator !=(WorldConfiguration left, WorldConfiguration right)
        {
            return !Equals(left, right);
        }
    }

    [Serializable]
    public enum DifficultyLevel
    {
        Easy = 0,
        Normal = 1,
        Hard = 2,
        Extreme = 3
    }
}