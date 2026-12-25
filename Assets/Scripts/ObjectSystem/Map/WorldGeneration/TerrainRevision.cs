using System;

namespace TheRavine.Generator
{
    // Brings terrain settings saved in an asset to the current shape of the world.
    // Settings of the current revision are never touched, so later tuning by hand stays.
    public static class TerrainRevision
    {
        public const int Current = 4;

        private const float HalfScale = 2f;
        private const float LargeScale = 0.25f;
        private const float BiomeScale = 0.15f;
        private const float WarpScale = 2f;
        private const float HillGain = 1.5f;
        private const float HillyFrom = 0.6f;
        private const float LakeDepth = 0.55f;
        private const string SnowBiome = "Tundra";

        public static bool Upgrade(ChunkGenerationSettings settings, bool valley)
        {
            if (settings == null || settings.terrainRevision >= Current) return false;

            if (settings.terrainRevision < 1) HalveScale(settings, valley);
            if (settings.terrainRevision < 2) EnlargeScale(settings, valley);
            if (settings.terrainRevision < 3) AddLocalRelief(settings);
            if (settings.terrainRevision < 4) GatherRocks(settings);
            settings.terrainRevision = Current;
            return true;
        }

        // Hills, waters, rivers and biomes take half the ground, large mountains stand apart from them.
        private static void HalveScale(ChunkGenerationSettings settings, bool valley)
        {
            settings.heightNoiseSettings.frequency *= HalfScale;
            settings.riverNoiseSettings.frequency *= HalfScale;
            settings.temperatureSettings.frequency *= HalfScale;
            settings.moistureSettings.frequency *= HalfScale;
            settings.continentalnessSettings.frequency *= HalfScale;
            settings.ruggednessSettings.frequency *= HalfScale;

            settings.ridgeNoiseSettings.frequency = 0.0035f;
            settings.ridgeNoiseSettings.octaves = 4;
            settings.ridgeNoiseSettings.gain = 0.45f;

            // Wider blending keeps the slopes of the larger scale: narrow borders of half the length are cliffs.
            settings.landformBlendRadius = 0.45f;
            settings.landformBaseWeight = 0.2f;
            settings.biomeBaseWeight = 0.3f;

            settings.massifHeight = valley ? 6.5f : 0f;

            if (settings.biomesSettings == null) return;
            settings.biomesSettings = (BiomeSettings[])settings.biomesSettings.Clone();
            for (int i = 0; i < settings.biomesSettings.Length; i++)
                if (string.Equals(settings.biomesSettings[i].name, SnowBiome, StringComparison.Ordinal))
                    settings.biomesSettings[i] = BiomePresets.HeatherMoor;
        }

        // Hills, rivers, biomes and massifs take several times the ground; oceans and plains gather most of the lakes.
        private static void EnlargeScale(ChunkGenerationSettings settings, bool valley)
        {
            settings.heightNoiseSettings.frequency *= LargeScale;
            settings.riverNoiseSettings.frequency *= LargeScale;
            settings.continentalnessSettings.frequency *= LargeScale;
            settings.ruggednessSettings.frequency *= LargeScale;

            // Two more octaves keep small hills on top of the large ones.
            settings.heightNoiseSettings.octaves += 2;

            settings.temperatureSettings = LargeBiomes(settings.temperatureSettings);
            settings.moistureSettings = LargeBiomes(settings.moistureSettings);

            settings.ridgeNoiseSettings.frequency = 0.0014f;
            settings.ridgeNoiseSettings.octaves = 5;
            settings.massifNoiseSettings.frequency = 0.0002f;
            if (valley) settings.massifHeight = 8.5f;

            settings.landformWarpSettings.frequency /= WarpScale;
            if (settings.landforms != null)
            {
                settings.landforms = (LandformSettings[])settings.landforms.Clone();
                for (int i = 0; i < settings.landforms.Length; i++)
                {
                    // Hills four times as wide need more height to stay hills; flat lands keep theirs, low lands rise to hold fewer lakes.
                    if (settings.landforms[i].heightOffset >= 0f && settings.landforms[i].heightScale >= HillyFrom)
                        settings.landforms[i].heightScale *= HillGain;
                    if (settings.landforms[i].heightOffset < 0f) settings.landforms[i].heightOffset *= LakeDepth;
                    settings.landforms[i].warpAmplitude *= WarpScale;
                    settings.landforms[i].riverWarp *= WarpScale;
                }
            }

            settings.seaStrength = valley ? 1f : 0f;
            CorrectGroundLayers(settings);
        }

        // One wide octave for the biome and a faint fine one for rare small patches near the borders.
        private static NoiseLayerSettings LargeBiomes(NoiseLayerSettings noise)
        {
            noise.frequency *= BiomeScale;
            noise.fractalType = FastNoiseLite.FractalType.FBm;
            noise.octaves = 2;
            noise.lacunarity = 4f;
            noise.gain = 0.2f;
            return noise;
        }

        // The layers of saved biomes did not follow the order of the ground texture array.
        private static void CorrectGroundLayers(ChunkGenerationSettings settings)
        {
            if (settings.biomesSettings == null) return;
            settings.biomesSettings = (BiomeSettings[])settings.biomesSettings.Clone();
            for (int i = 0; i < settings.biomesSettings.Length; i++)
                foreach (var preset in BiomePresets.All)
                    if (string.Equals(settings.biomesSettings[i].name, preset.name, StringComparison.Ordinal))
                        settings.biomesSettings[i].albedoLayer = preset.albedoLayer;
        }

        // Each biome gets relief of its own; the landforms keep more of their shape between narrower borders.
        private static void AddLocalRelief(ChunkGenerationSettings settings)
        {
            settings.localRelief ??= new LocalReliefSettings();
            settings.localRelief.enabled = true;
            settings.landformBlendRadius = 0.32f;
            settings.landformBaseWeight = 0.05f;
            settings.biomeBaseWeight = 0.1f;

            if (settings.biomesSettings == null) return;
            settings.biomesSettings = (BiomeSettings[])settings.biomesSettings.Clone();
            for (int i = 0; i < settings.biomesSettings.Length; i++)
                foreach (var preset in BiomePresets.All)
                    if (string.Equals(settings.biomesSettings[i].name, preset.name, StringComparison.Ordinal))
                        settings.biomesSettings[i].relief = preset.relief;
        }

        // Rock outcrops stand in the stony biomes only.
        private static void GatherRocks(ChunkGenerationSettings settings)
        {
            if (settings.biomesSettings == null) return;
            settings.biomesSettings = (BiomeSettings[])settings.biomesSettings.Clone();
            for (int i = 0; i < settings.biomesSettings.Length; i++)
                foreach (var preset in BiomePresets.All)
                    if (string.Equals(settings.biomesSettings[i].name, preset.name, StringComparison.Ordinal))
                        settings.biomesSettings[i].rocks = preset.rocks;
        }
    }
}
