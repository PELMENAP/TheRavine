using System;
using UnityEngine;

namespace TheRavine.Generator
{
    [Serializable]
    public struct NoiseLayerSettings
    {
        public FastNoiseLite.NoiseType noiseType;
        public FastNoiseLite.FractalType fractalType;
        
        [Range(0.0001f, 1f)] public float frequency;
        [Range(1, 8)] public int octaves;
        [Range(1f, 4f)] public float lacunarity;
        [Range(0f, 1f)] public float gain;
        [Range(0f, 1f)] public float weightedStrength;

        public readonly static NoiseLayerSettings DefaultHeight = new()
        {
            noiseType = FastNoiseLite.NoiseType.OpenSimplex2,
            fractalType = FastNoiseLite.FractalType.FBm,
            frequency = 0.005f,
            octaves = 4,
            lacunarity = 2f,
            gain = 0.5f,
            weightedStrength = 0f
        };

        public readonly static NoiseLayerSettings DefaultRiver = new()
        {
            noiseType = FastNoiseLite.NoiseType.OpenSimplex2,
            fractalType = FastNoiseLite.FractalType.FBm,
            frequency = 0.0025f,
            octaves = 3,
            lacunarity = 2f,
            gain = 0.5f,
            weightedStrength = 0f
        };

        public readonly static NoiseLayerSettings DefaultTemperature = new()
        {
            noiseType        = FastNoiseLite.NoiseType.OpenSimplex2,
            fractalType      = FastNoiseLite.FractalType.FBm,
            frequency        = 0.002f,
            octaves          = 2,
            lacunarity       = 2f,
            gain             = 0.30f,
            weightedStrength = 0f
        };

        public readonly static NoiseLayerSettings DefaultMoisture = new()
        {
            noiseType        = FastNoiseLite.NoiseType.OpenSimplex2,
            fractalType      = FastNoiseLite.FractalType.FBm,
            frequency        = 0.003f,
            octaves          = 3,
            lacunarity       = 2f,
            gain             = 0.45f,
            weightedStrength = 0.1f
        };

        public readonly static NoiseLayerSettings DefaultContinentalness = new()
        {
            noiseType        = FastNoiseLite.NoiseType.OpenSimplex2,
            fractalType      = FastNoiseLite.FractalType.FBm,
            frequency        = 0.0007f,
            octaves          = 2,
            lacunarity       = 2f,
            gain             = 0.5f,
            weightedStrength = 0f
        };

        public readonly static NoiseLayerSettings DefaultRuggedness = new()
        {
            noiseType        = FastNoiseLite.NoiseType.OpenSimplex2,
            fractalType      = FastNoiseLite.FractalType.FBm,
            frequency        = 0.0011f,
            octaves          = 2,
            lacunarity       = 2f,
            gain             = 0.5f,
            weightedStrength = 0f
        };

        public readonly static NoiseLayerSettings DefaultRidge = new()
        {
            noiseType        = FastNoiseLite.NoiseType.OpenSimplex2,
            fractalType      = FastNoiseLite.FractalType.Ridged,
            frequency        = 0.004f,
            octaves          = 4,
            lacunarity       = 2f,
            gain             = 0.5f,
            weightedStrength = 0f
        };

        public readonly static NoiseLayerSettings DefaultMassif = new()
        {
            noiseType        = FastNoiseLite.NoiseType.OpenSimplex2,
            fractalType      = FastNoiseLite.FractalType.FBm,
            frequency        = 0.0004f,
            octaves          = 3,
            lacunarity       = 2f,
            gain             = 0.45f,
            weightedStrength = 0f
        };

        public readonly static NoiseLayerSettings DefaultSea = new()
        {
            noiseType        = FastNoiseLite.NoiseType.OpenSimplex2,
            fractalType      = FastNoiseLite.FractalType.FBm,
            frequency        = 0.00015f,
            octaves          = 4,
            lacunarity       = 2f,
            gain             = 0.4f,
            weightedStrength = 0f
        };

        public readonly static NoiseLayerSettings DefaultLandformWarp = new()
        {
            noiseType        = FastNoiseLite.NoiseType.OpenSimplex2,
            fractalType      = FastNoiseLite.FractalType.None,
            frequency        = 0.012f,
            octaves          = 1,
            lacunarity       = 2f,
            gain             = 0.5f,
            weightedStrength = 0f
        };
    }

    [Serializable]
    public struct RiverBlendSettings
    {
        [Range(0f, 1f)] public float riverMin;
        [Range(0f, 1f)] public float riverMax;
        [Range(0f, 0.3f)] public float influenceWidth;
        [Range(0f, 0.3f)] public float riverBedHeight;

        public readonly static RiverBlendSettings Default = new()
        {
            riverMin = 0.45f,
            riverMax = 0.60f,
            influenceWidth = 0.15f,
            riverBedHeight = 0.05f
        };
    }


    // Height of each kind of local relief in a biome, in metres; pools are a share 0..1. Zero leaves the kind out.
    [Serializable]
    public struct BiomeRelief
    {
        [Min(0f)] public float hills;
        [Min(0f)] public float crags;
        [Min(0f)] public float mesas;
        [Min(0f)] public float dunes;
        [Min(0f)] public float gullies;
        [Range(0f, 1f)] public float pools;

        public readonly BiomeRelief InShares(float unit) => new()
        {
            hills = hills / unit,
            crags = crags / unit,
            mesas = mesas / unit,
            dunes = dunes / unit,
            gullies = gullies / unit,
            pools = pools
        };
    }

    [Serializable]
    public class LocalReliefSettings
    {
        public bool enabled;
        // Coordinates are divided by the size of the relief before the noise, so its frequency is 1.
        public NoiseLayerSettings detailNoise = new()
        {
            noiseType = FastNoiseLite.NoiseType.OpenSimplex2,
            fractalType = FastNoiseLite.FractalType.FBm,
            frequency = 1f,
            octaves = 3,
            lacunarity = 2f,
            gain = 0.4f
        };
        public NoiseLayerSettings patchNoise = new()
        {
            noiseType = FastNoiseLite.NoiseType.OpenSimplex2,
            fractalType = FastNoiseLite.FractalType.None,
            frequency = 1f,
            octaves = 1,
            lacunarity = 2f,
            gain = 0.5f
        };

        [Header("Sizes, metres")]
        [Min(16f)] public float hillSize = 320f;
        [Min(16f)] public float cragSize = 260f;
        [Min(16f)] public float mesaSize = 620f;
        [Min(16f)] public float duneSize = 90f;
        [Min(16f)] public float gullySize = 800f;
        [Min(16f)] public float poolSize = 140f;

        [Header("Patches")]
        [Tooltip("Distance between patches of one kind of relief, metres")]
        [Min(64f)] public float patchSize = 2600f;
        [Tooltip("Mask value where a patch starts and where it is full: lower values leave less quiet ground")]
        public Vector2 patch = new(0.35f, 0.6f);
        [Tooltip("How much the large plains quiet the local relief")]
        [Range(0f, 1f)] public float plainCalm = 0.5f;

        [Tooltip("Metres beside the ravine wall over which the local relief fades out")]
        [Min(1f)] public float wallMargin = 300f;

        [Header("Archipelagos")]
        [Tooltip("Distance between groups of islands, metres")]
        [Min(64f)] public float archipelagoSize = 6000f;
        [Tooltip("Mask value where a group starts and where it is full")]
        public Vector2 archipelago = new(0.45f, 0.65f);
        [Min(16f)] public float islandSize = 700f;
        [Tooltip("Mean height of an island above zero height, metres; 0 leaves islands out")]
        [Min(0f)] public float islandHeight = 26f;
    }

    [Serializable]
    public struct BiomeSettings
    {
        public string name;

        [Range(0f, 1f)] public float minTemperature, maxTemperature;
        [Range(0f, 1f)] public float minMoisture,    maxMoisture;

        public float heightScale;
        public float heightOffset;

        public bool              hasRivers;
        public RiverBlendSettings riverBlend;

        public BiomeRelief relief;

        [Tooltip("Share of the rock outcrops that stand in this biome, 0: none")]
        [Range(0f, 1f)] public float rocks;

        [Min(0)] public int albedoLayer;
        public Color tint;
        public Color grassTint;
        public readonly Vector2 Center => new(
            (minTemperature + maxTemperature) * 0.5f,
            (minMoisture    + maxMoisture)    * 0.5f);
            
    }

    [Serializable]
    public struct LandformSettings
    {
        public string name;

        [Range(0f, 1f)] public float continentalness;
        [Range(0f, 1f)] public float ruggedness;

        public float heightScale;
        public float heightOffset;
        [Range(0f, 1f)] public float ridgeWeight;
        [Min(0f)] public float warpAmplitude;
        [Range(0f, 1f)] public float terraceWeight;
        [Min(0f)] public float terraceStep;

        [Min(0f)] public float riverWidth;
        [Range(0f, 1f)] public float riverCarve;
        [Min(0f)] public float riverWarp;

        [Min(0f)] public float erosion;
    }
}
