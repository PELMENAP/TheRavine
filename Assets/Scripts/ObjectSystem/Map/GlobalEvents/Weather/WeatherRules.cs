using System;
using UnityEngine;

namespace TheRavine.Generator
{
    [Serializable]
    public sealed class WeatherRules
    {
        [Header("Step")]
        [Min(0.05f)] public float stepInterval = 0.5f;
        [Min(1)] public int maxCells = 16;

        [Header("Map")]
        [Min(8)] public int mapSide = 64;
        [Min(1f)] public float texelSize = 56f;

        [Header("Spawn")]
        [Min(0f)] public float convectivePerHour = 12f;
        [Min(0f)] public float stratiformPerHour = 16f;
        [Tooltip("Warmest phase of the DayCycle, some time after its noon at 0.25: thunderstorms gather around it.")]
        [Range(0f, 1f)] public float heatPhase = 0.36f;
        [Range(0.02f, 0.5f)] public float heatWidth = 0.14f;
        public float heatSeasonBias = 0.35f;
        public float spawnSeasonBias = 0.5f;
        [Range(0f, 1f)] public float winterPrecipitation = 0.5f;
        [Range(0f, 1f)] public float upwindShare = 0.6f;
        [Min(0f)] public float spawnMargin = 128f;

        [Header("Cells")]
        [Min(0.25f)] public float rainCloudSize = 2.6f;
        [Min(1f)] public float radiusMin = 140f;
        [Min(1f)] public float radiusMax = 420f;
        [Min(1f)] public float lifeMin = 45f;
        [Min(1f)] public float lifeMax = 240f;
        [Range(0f, 1f)] public float lifeMoistureWeight = 0.7f;
        [Tooltip("Cloud velocity per unit of mean wind on a 600 s day; shorter days move the clouds faster.")]
        [Min(0f)] public float driftFactor = 40f;
        [Min(0.1f)] public float inertiaSeconds = 20f;
        [Range(0f, 1f)] public float moistureMin = 0.1f;
        [Range(0f, 1f)] public float moistureMax = 1f;
        [Range(0f, 1f)] public float chargeMin = 0.2f;
        [Range(0f, 1f)] public float chargeMax = 1f;
        [Range(0f, 1f)] public float chargeHeatCorrelation = 0.8f;
        [Min(1f)] public float cloudSpread = 1.4f;
        [Range(0f, 1f)] public float cloudBase = 0.4f;
        [Tooltip("Visual footprint of a storm cloud relative to cell radius times cloudSpread.")]
        [Min(0.25f)] public float stormCloudScale = 1.5f;
        [Tooltip("Visual height of a full grown storm cloud above cloudPlaneY.")]
        [Min(1f)] public float stormCloudHeight = 1400f;

        [Header("Cloud layers")]
        [Tooltip("Lowest cloud elevation in world coordinates. Also used by rain shafts and lightning.")]
        public float cloudPlaneY = 1000f;
        public float middleCloudPlaneY = 2000f;
        public float cirrusCloudPlaneY = 4000f;
        [Tooltip("Greatest height of a fair cloud of the lowest layer above cloudPlaneY.")]
        [Min(1f)] public float cloudThickness = 600f;
        [Tooltip("Greatest height of a fair cloud of the middle layer above middleCloudPlaneY.")]
        [Min(1f)] public float middleCloudThickness = 500f;
        [Range(0f, 1f)] public float fairWeatherCover = 0.46f;
        [Range(0f, 1f)] public float cloudClumping = 0.85f;
        [Tooltip("Size of the two lower cloud layers; 1 is the old size.")]
        [Range(0.3f, 1.5f)] public float cloudSize = 0.75f;
        [Tooltip("Share of small separate wisps between the large clouds of the two lower layers.")]
        [Range(0f, 1f)] public float cloudWisps = 0.35f;

        [Header("Ground")]
        [Min(0f)] public float virgaStrength = 0.8f;
        [Min(0f)] public float wetnessGain = 0.04f;
        [Min(0f)] public float wetnessDryPerSecond = 0.004f;
        [Min(0f)] public float wetnessDryHeat = 1.5f;
        [Min(0f)] public float wetnessDryWind = 2f;

        [Header("Air: one node per chunk")]
        [Tooltip("Chunks along a side of the shared wind field around the window.")]
        [Range(16, 64)] public int airSide = 32;
        [Tooltip("Wind gained per chunk of cloud by the cold air that spreads from it; strongest at the edge of the cloud.")]
        [Min(0f)] public float cloudOutflow = 0.55f;
        [Tooltip("Wind gained per chunk by the air that a growing charged cloud draws in.")]
        [Min(0f)] public float cloudInflow = 1.4f;
        [Tooltip("Radius of the updraft relative to the radius of the cell.")]
        [Range(0.1f, 1.4f)] public float updraftSize = 0.7f;
        [Min(0.1f)] public float flowSeconds = 3f;
        [Min(0f)] public float maxLocalWind = 1.5f;
        [Tooltip("Largest slow turn of the prevailing wind, degrees to either side.")]
        [Range(0f, 180f)] public float prevailingVeer = 50f;
        [Range(0f, 0.9f)] public float prevailingSwing = 0.25f;
        [Min(1f)] public float prevailingSeconds = 900f;
        [Tooltip("Share of the local wind that carries a storm cell off the common cloud motion.")]
        [Range(0f, 1f)] public float cloudSteer = 0.3f;
        [Tooltip("How far a unit of local wind carries a fair cloud off its place.")]
        [Min(0f)] public float cloudBend = 500f;

        [Header("Swirl and tornadoes")]
        [Tooltip("Rotation the air has before it gathers; converging air multiplies it.")]
        [Min(0f)] public float planetSpin = 0.02f;
        [Min(0f)] public float spinStretch = 0.5f;
        [Min(0.1f)] public float spinDecaySeconds = 40f;
        [Min(0f)] public float maxSpin = 2f;
        [Range(0, AirMath.MaxTornadoes)] public int maxTornadoes = 2;
        [Min(0f)] public float tornadoLift = 0.15f;
        [Min(0f)] public float tornadoSpin = 0.5f;
        [Min(0f)] public float tornadoPerSecond = 0.02f;
        [Min(0.1f)] public float tornadoGrowSeconds = 4f;
        [Min(0.1f)] public float tornadoFadeSeconds = 6f;
        [Min(1f)] public float tornadoCore = 25f;
        [Min(0f)] public float tornadoWind = 3f;
        [Tooltip("Damage to any creature in the core, the player included. Nothing else is destroyed.")]
        [Min(0f)] public float tornadoDamagePerSecond = 20f;
        [Min(0f)] public float tornadoSenseRadius = 250f;

        [Header("Humidity and fog")]
        [Range(0f, 1f)] public float humidityBase = 0.45f;
        [Range(0f, 1f)] public float humidityLowland = 0.25f;
        [Range(0f, 1f)] public float humidityWet = 0.35f;
        [Tooltip("Height above the water at which the ground no longer feeds the fog.")]
        [Min(1f)] public float lowlandDepth = 30f;
        [Tooltip("On a 600 s day, as all the times and rates of humidity and fog.")]
        [Min(1f)] public float humiditySeconds = 200f;
        [Tooltip("Humidity a new cloud takes from the air under it.")]
        [Range(0f, 1f)] public float cloudUptake = 0.3f;
        [Tooltip("Humidity below which no cloud grows, and above which every one does.")]
        [Range(0f, 1f)] public float cloudHumidityMin = 0.2f;
        [Range(0f, 1f)] public float cloudHumidityFull = 0.55f;
        [Tooltip("Moisture a new cloud gains per unit of humidity over the full one.")]
        [Min(0f)] public float cloudHumidityGain = 0.5f;
        [Tooltip("Places compared for a new cloud; the most humid gets it.")]
        [Range(1, 16)] public int cloudCandidates = 4;
        [Tooltip("Coldest phase of the DayCycle, the middle of the dark part of the day.")]
        [Range(0f, 1f)] public float chillPhase = 0.75f;
        [Range(0.02f, 0.5f)] public float chillWidth = 0.13f;
        [Min(0f)] public float saturationWarm = 1.15f;
        [Min(0f)] public float saturationCold = 0.5f;
        [Tooltip("Share of the night cooling that a full cloud cover holds back.")]
        [Range(0f, 1f)] public float cloudBlanket = 0.6f;
        [Min(0f)] public float fogGrow = 0.2f;
        [Min(0f)] public float fogBurn = 0.05f;
        [Tooltip("Wind above this blows the fog away.")]
        [Min(0f)] public float fogCalm = 0.5f;
        [Min(0f)] public float fogWindLoss = 0.05f;
        [Min(0f)] public float fogDryLoss = 0.1f;
        [Tooltip("Metres per second of the air near the ground per unit of wind.")]
        [Min(0f)] public float groundDrift = 6f;

        [Header("Lightning")]
        [Min(0f)] public float strikesPerSecond = 0.12f;
        [Range(0f, 1f)] public float strikeThreshold = 0.25f;
        [Range(0f, 1f)] public float groundThreshold = 0.5f;
        [Min(1)] public int candidateSamples = 8;
        [Range(0.1f, 1f)] public float strikeSpread = 0.8f;
        [Min(1f)] public float strikeRadius = 24f;
        [Range(0f, 1f)] public float ignitionPerStrike = 0.25f;
        [Min(0f)] public float conductivityStrikeBonus = 12f;
        [Min(0f)] public float conductorHeightFactor = 0.05f;
        [Min(0f)] public float strikeDamage = 60f;
        [Min(0.1f)] public float creatureStrikeRadius = 3f;
        [Min(1)] public int strikeHistory = 64;

        [Header("Entropy")]
        [Tooltip("Below this world entropy, rain falls calmly with no storm charge.")]
        [Range(0f, 1f)] public float stormEntropyThreshold = 0.15f;
        [Tooltip("Below this world entropy, no natural lightning strikes occur.")]
        [Range(0f, 1f)] public float lightningEntropyThreshold = 0.2f;
        [Tooltip("Below this world entropy, no natural tornadoes form.")]
        [Range(0f, 1f)] public float tornadoEntropyThreshold = 0.4f;
        [Range(0f, 1f)] public float lightningBuildingBreakChance = 0.8f;
        [Range(0f, 1f)] public float tornadoObjectBreakChance = 0.35f;
        [Min(0f)] public float tornadoDamageLowMul = 0.3f;
        [Min(0f)] public float tornadoDamageHighMul = 2f;

        public AirParams Air => new()
        {
            Outflow = cloudOutflow,
            Inflow = cloudInflow,
            UpdraftSize = updraftSize,
            FlowSeconds = flowSeconds,
            MaxFlow = maxLocalWind,
            CloudSpread = cloudSpread,
            CloudBase = cloudBase,
            PlanetSpin = planetSpin,
            SpinStretch = spinStretch,
            SpinDecay = spinDecaySeconds,
            MaxSpin = maxSpin,
            TornadoLift = tornadoLift,
            TornadoSpin = tornadoSpin,
            HumidityBase = humidityBase,
            HumidityLowland = humidityLowland,
            HumidityWet = humidityWet,
            HumiditySeconds = humiditySeconds,
            SaturationWarm = saturationWarm,
            SaturationCold = saturationCold,
            CloudBlanket = cloudBlanket,
            FogGrow = fogGrow,
            FogBurn = fogBurn,
            FogCalm = fogCalm,
            FogMix = fogWindLoss,
            FogDry = fogDryLoss
        };

        public void Validate()
        {
            stepInterval = Mathf.Max(stepInterval, 0.05f);
            maxCells = Mathf.Max(maxCells, 1);
            mapSide = Mathf.Max(mapSide, 8);
            texelSize = Mathf.Max(texelSize, 1f);
            heatWidth = Mathf.Clamp(heatWidth, 0.02f, 0.5f);
            rainCloudSize = Mathf.Max(rainCloudSize, 0.25f);
            radiusMin = Mathf.Max(radiusMin, 1f);
            radiusMax = Mathf.Max(radiusMax, radiusMin);
            lifeMin = Mathf.Max(lifeMin, 1f);
            lifeMax = Mathf.Max(lifeMax, lifeMin);
            inertiaSeconds = Mathf.Max(inertiaSeconds, 0.1f);
            moistureMax = Mathf.Max(moistureMax, moistureMin);
            chargeMax = Mathf.Max(chargeMax, chargeMin);
            airSide = Mathf.Clamp(airSide, 16, 64);
            maxTornadoes = Mathf.Clamp(maxTornadoes, 0, AirMath.MaxTornadoes);
            cloudHumidityFull = Mathf.Max(cloudHumidityFull, cloudHumidityMin + 0.01f);
            cloudSpread = Mathf.Max(cloudSpread, 1f);
            stormCloudScale = Mathf.Max(stormCloudScale, 0.25f);
            stormCloudHeight = Mathf.Max(stormCloudHeight, 1f);
            middleCloudPlaneY = Mathf.Max(middleCloudPlaneY, cloudPlaneY + 1f);
            cirrusCloudPlaneY = Mathf.Max(cirrusCloudPlaneY, middleCloudPlaneY + 1f);
            cloudThickness = Mathf.Clamp(cloudThickness, 1f, middleCloudPlaneY - cloudPlaneY);
            middleCloudThickness = Mathf.Clamp(middleCloudThickness, 1f, cirrusCloudPlaneY - middleCloudPlaneY);
            groundThreshold = Mathf.Max(groundThreshold, strikeThreshold);
            candidateSamples = Mathf.Max(candidateSamples, 1);
            strikeHistory = Mathf.Max(strikeHistory, 1);
            tornadoDamageHighMul = Mathf.Max(tornadoDamageHighMul, tornadoDamageLowMul);
        }
    }
}
