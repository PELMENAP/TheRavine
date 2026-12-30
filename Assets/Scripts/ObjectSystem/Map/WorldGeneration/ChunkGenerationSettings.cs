using System;
using Unity.Mathematics;
using UnityEngine;

namespace TheRavine.Generator
{
    [Serializable]
    public struct TerrainType
    {
        public float height;
    }


    [Serializable]
    public class ChunkGenerationSettings
    {
        // Which TerrainRevision the values below belong to; 0 is terrain from before the revisions.
        [HideInInspector] public int terrainRevision;

        public bool isRiver;
        public bool[] endlessFlag;

        public NoiseLayerSettings heightNoiseSettings = NoiseLayerSettings.DefaultHeight;
        public NoiseLayerSettings riverNoiseSettings  = NoiseLayerSettings.DefaultRiver;
        public NoiseLayerSettings temperatureSettings = NoiseLayerSettings.DefaultTemperature;
        public NoiseLayerSettings moistureSettings    = NoiseLayerSettings.DefaultMoisture;

        public NoiseLayerSettings continentalnessSettings = NoiseLayerSettings.DefaultContinentalness;
        public NoiseLayerSettings ruggednessSettings      = NoiseLayerSettings.DefaultRuggedness;
        public NoiseLayerSettings ridgeNoiseSettings      = NoiseLayerSettings.DefaultRidge;
        public NoiseLayerSettings landformWarpSettings    = NoiseLayerSettings.DefaultLandformWarp;
        public LandformSettings[] landforms = (LandformSettings[])LandformPresets.All.Clone();
        public float landformBlendRadius = 0.3f;
        public float landformBaseWeight  = 0.05f;
        public float landformContrast    = 1.6f;

        // Rare large mountains over the landforms; height in shares of maxTerrainHeight, 0 leaves them out.
        public NoiseLayerSettings massifNoiseSettings = NoiseLayerSettings.DefaultMassif;
        [Range(0f, 0.95f)] public float massifThreshold = 0.68f;
        [Min(0f)] public float massifHeight;
        // Share of massifHeight that the peaks reach: the mask and the ridges seldom peak together.
        private const float MassifReach = 0.75f;

        // Where water gathers: oceans at high values of the mask, wide dry plains at low ones, lakes between.
        public NoiseLayerSettings seaNoiseSettings = NoiseLayerSettings.DefaultSea;
        [Tooltip("0 leaves lakes to the landforms alone, 1 gives oceans and plains their full shape")]
        [Range(0f, 1f)] public float seaStrength;
        [Tooltip("Mask value where the shore starts and where the ocean is full")]
        public Vector2 seaOcean = new(0.63f, 0.74f);
        [Tooltip("Mask value where the plain is full and where it ends")]
        public Vector2 seaPlain = new(0.36f, 0.48f);
        [Tooltip("Ocean floor and mean height of the plain, in shares of maxTerrainHeight")]
        public Vector2 seaHeights = new(-0.45f, 0.14f);
        [Tooltip("Share of the relief left on the ocean floor and on the plain")]
        public Vector2 seaRelief = new(0.25f, 0.2f);
        [Tooltip("Metres around the world origin kept as dry plain, so that life does not start in the ocean")]
        [Min(0f)] public float startLandRadius = 1000f;

        [Header("Local Relief")]
        public LocalReliefSettings localRelief = new();

        public int mountainRegionIndex = 8;

        public TerrainType[] regions;
        public BiomeSettings[] biomesSettings = BiomePresets.All;
        public float biomeBlendRadius = 0.25f;
        [Min(0.001f)] public float biomeBaseWeight = 0.05f;
        public float altitudeCooling = 0.35f;

        [Header("Snow")]
        [Tooltip("World height where snow starts and where it is full, in the valley")]
        public Vector2 snowValley = new(170f, 260f);
        [Tooltip("The same on the ravine wall and above it")]
        public Vector2 snowWall = new(2800f, 4500f);
        [Tooltip("Up component of the normal where snow starts to hold and where it is full")]
        public Vector2 snowSlope = new(0.45f, 0.75f);
        [Tooltip("Metres the line moves up in summer and down in winter")]
        [Min(0f)] public float snowSeasonShift = 40f;

        public ErosionSettings erosion;
        public ObjectSpawnProfileSO[] spawnProfiles;
        public int maxObjectsPerChunk = 2048;

        [Header("Structures")]
        public GenerationSettingsSO[] structurePresets;
        [Min(1)] public int maxStructurePlacements = 4096;

        [Header("Streaming")]
        [Min(0.5f)] public float frameBudgetMs = 4f;
        [Min(0)] public int maxLodRing = 4;
        public int[] lodSteps = { 4, 8, 16, 32 };
        [Min(0f)] public float skirtDepth = 1.5f;
        [Range(8, 128)] public int waterCells = 128;

        [Header("Near Construction")]
        public ConstructionRenderMode constructionRendering;

        [Header("Chunk Lifecycle")]
        [Min(2)] public int retainRadius = 3;
        [Min(0)] public int evictionHysteresis = 2;
        [Min(0)] public int evictionIdleFrames = 120;
        [Min(1)] public int evictionSavesPerFrame = 4;
        [Min(0.1f)] public float evictionScanInterval = 5f;
        [Min(0)] public int chunkPoolCapacity = 64;
        [Range(0f, 0.5f)] public float lookaheadEdgeFraction = 0.35f;

        [Header("Ravine")]
        [Min(0f)] public float ravineHalfWidth = 10000f;
        [Min(0f)] public float ravineWallHeight = 5000f;
        [Tooltip("Width of the mountain range between the valley and the plateau")]
        [Min(512f)] public float ravineRangeRun = 7680f;
        [Tooltip("Mean height of the crest; peaks are about a sixth higher")]
        [Min(0f)] public float ravineCrestHeight = 5700f;
        [Tooltip("Mean distance from the crest to the edge of the plateau")]
        [Min(500f)] public float ravineCrestGap = 730f;
        [Tooltip("How deep rivers cut the range: more gives longer spurs and gentler valleys between them")]
        [Min(0f)] public float ravineIncision = 0.02f;
        [Tooltip("Steepest slope of the range, height over run")]
        [Min(0.1f)] public float ravineTalus = 1.5f;
        [Tooltip("Height of the rock face under the crest that closes the way up")]
        [Min(0f)] public float ravineHeadwall = 800f;
        [Tooltip("Slope of the rock face. Well above 2.75 (70 degrees) nobody climbs it")]
        [Min(1f)] public float ravineHeadwallSlope = 9f;
        [Tooltip("Share of the valley relief left on the range. Much more of it opens ways through the rock face")]
        [Range(0f, 0.25f)] public float ravineReliefShare = 0.15f;

        [Header("Ravine Backdrop")]
        [Min(16f)] public float backdropStep = 64f;
        [Min(0f)] public float backdropReach = 20000f;
        [Min(0f)] public float backdropPlateauReach = 12000f;
        [Min(0f)] public float backdropHazeDensity = 0.00008f;

        [Header("Levels")]
        [Min(0.01f)] public float levelHeight = 1f;

        [Header("Far Objects")]
        [Min(1)] public int farMaxInstances = 65536;
        [Min(0f)] public float farShadowDistance = 500f;
        [Min(1)] public int farRebuildIntervalFrames = 30;
        [Min(1)] public int farContentRebuildIntervalFrames = 300;

        [Header("Fallen Leaves")]
        public bool fallenLeavesEnabled = true;
        [Range(0, 4)] public int fallenLeavesChunkRadius = 2;
        [Range(1, 32)] public int fallenLeavesPerTree = 12;
        [Min(0.5f)] public float fallenLeavesSpreadRadius = 5.5f;
        [Min(0.05f)] public float fallenLeavesMinSize = 0.22f;
        [Min(0.05f)] public float fallenLeavesMaxSize = 0.42f;
        [Min(0.005f)] public float fallenLeavesSurfaceOffset = 0.03f;
        [Range(0f, 1f)] public float fallenLeavesMinSlopeNormalY = 0.72f;
        [Min(64)] public int fallenLeavesMaxCount = 8192;
        [Min(1f)] public float fallenLeavesFadeStart = 45f;
        [Min(1f)] public float fallenLeavesFadeEnd = 85f;

        // Highest relief above the ravine elevation, in shares of maxTerrainHeight.
        public float ReliefCeiling => 1f + math.max(massifHeight, 0f) * MassifReach;

        public ChunkGenerationSettings ShallowCopy() => (ChunkGenerationSettings)MemberwiseClone();
    }
}
