using System;

namespace TheRavine.Generator
{
    // Brings terrain settings saved in an asset to the current shape of the world.
    // Settings of the current revision are never touched, so later tuning by hand stays.
    public static class TerrainRevision
    {
        public const int Current = 1;

        private const float HalfScale = 2f;
        private const string SnowBiome = "Tundra";

        public static bool Upgrade(ChunkGenerationSettings settings, bool valley)
        {
            if (settings == null || settings.terrainRevision >= Current) return false;

            HalveScale(settings, valley);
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
    }
}
