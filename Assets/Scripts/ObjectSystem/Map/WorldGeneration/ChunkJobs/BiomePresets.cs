using TheRavine.Generator;
using UnityEngine;

// Biome coordinates are (temperature, moisture) on the Whittaker scheme.

public static class BiomePresets
{   
    private static RiverBlendSettings WideRiver => new()
    {
        riverMin          = 0.42f,
        riverMax          = 0.58f,
        influenceWidth    = 0.18f,
        riverBedHeight    = 0.04f
    };

    private static RiverBlendSettings NarrowRiver => new()
    {
        riverMin          = 0.47f,
        riverMax          = 0.53f,
        influenceWidth    = 0.08f,
        riverBedHeight    = 0.06f
    };

    private static RiverBlendSettings WadiRiver => new()
    {
        riverMin          = 0.48f,
        riverMax          = 0.52f,
        influenceWidth    = 0.05f,
        riverBedHeight    = 0.02f
    };

    private static RiverBlendSettings SwampRiver => new()
    {
        riverMin          = 0.38f,
        riverMax          = 0.62f,
        influenceWidth    = 0.22f,
        riverBedHeight    = 0.08f
    };

    // Cold ground without snow, also the slopes of the mountains below the snow line.
    public static BiomeSettings HeatherMoor => new()
    {
        name             = "Heather Moor",
        minTemperature   = 0.00f,
        maxTemperature   = 0.25f,
        minMoisture      = 0.00f,
        maxMoisture      = 1.00f,
        heightScale      = 0.85f,
        heightOffset     = 0.08f,
        hasRivers        = true,
        riverBlend       = NarrowRiver,
        relief           = new BiomeRelief { hills = 20f, crags = 32f },
        rocks            = 0.5f,
        albedoLayer      = 2,
        tint             = new Color(0.86f, 0.68f, 0.84f, 1f),
        grassTint        = new Color(0.78f, 0.42f, 0.72f, 1f)
    };

    public static BiomeSettings BorealForest => new()
    {
        name             = "Boreal Forest (Taiga)",
        minTemperature   = 0.10f,
        maxTemperature   = 0.38f,
        minMoisture      = 0.35f,
        maxMoisture      = 0.75f,
        heightScale      = 0.75f,
        heightOffset     = 0.08f,
        hasRivers        = true,
        riverBlend       = NarrowRiver,
        relief           = new BiomeRelief { hills = 38f, crags = 34f },
        albedoLayer      = 2
    };

    public static BiomeSettings Steppe => new()
    {
        name             = "Temperate Grassland / Steppe",
        minTemperature   = 0.28f,
        maxTemperature   = 0.60f,
        minMoisture      = 0.00f,
        maxMoisture      = 0.38f,
        heightScale      = 0.65f,
        heightOffset     = 0.10f,
        hasRivers        = true,
        riverBlend       = NarrowRiver,
        relief           = new BiomeRelief { hills = 8f, gullies = 24f },
        albedoLayer      = 1
    };

    public static BiomeSettings TemperateForest => new()
    {
        name             = "Temperate Deciduous Forest",
        minTemperature   = 0.30f,
        maxTemperature   = 0.62f,
        minMoisture      = 0.38f,
        maxMoisture      = 0.72f,
        heightScale      = 0.90f,
        heightOffset     = 0.06f,
        hasRivers        = true,
        riverBlend       = WideRiver,
        relief           = new BiomeRelief { hills = 48f, crags = 16f },
        albedoLayer      = 3
    };

    public static BiomeSettings TemperateRainforest => new()
    {
        name             = "Temperate Rainforest",
        minTemperature   = 0.22f,
        maxTemperature   = 0.52f,
        minMoisture      = 0.70f,
        maxMoisture      = 1.00f,
        heightScale      = 1.10f,
        heightOffset     = 0.04f,
        hasRivers        = true,
        riverBlend       = WideRiver,
        relief           = new BiomeRelief { hills = 26f, crags = 45f, gullies = 24f },
        albedoLayer      = 4
    };

    public static BiomeSettings Desert => new()
    {
        name             = "Hot Desert",
        minTemperature   = 0.62f,
        maxTemperature   = 1.00f,
        minMoisture      = 0.00f,
        maxMoisture      = 0.28f,
        heightScale      = 0.55f,
        heightOffset     = 0.12f,
        hasRivers        = true,
        riverBlend       = WadiRiver,
        relief           = new BiomeRelief { mesas = 48f, dunes = 14f },
        rocks            = 0.6f,
        albedoLayer      = 8
    };

    public static BiomeSettings Savanna => new()
    {
        name             = "Savanna",
        minTemperature   = 0.60f,
        maxTemperature   = 0.92f,
        minMoisture      = 0.22f,
        maxMoisture      = 0.52f,
        heightScale      = 0.62f,
        heightOffset     = 0.09f,
        hasRivers        = true,
        riverBlend       = NarrowRiver,
        relief           = new BiomeRelief { hills = 6f, crags = 26f, mesas = 36f },
        rocks            = 0.3f,
        albedoLayer      = 0
    };

    public static BiomeSettings TropicalForest => new()
    {
        name             = "Tropical Forest",
        minTemperature   = 0.72f,
        maxTemperature   = 1.00f,
        minMoisture      = 0.45f,
        maxMoisture      = 0.72f,
        heightScale      = 0.85f,
        heightOffset     = 0.07f,
        hasRivers        = true,
        riverBlend       = WideRiver,
        relief           = new BiomeRelief { hills = 42f, gullies = 32f },
        albedoLayer      = 5
    };

    public static BiomeSettings TropicalRainforest => new()
    {
        name             = "Tropical Rainforest",
        minTemperature   = 0.78f,
        maxTemperature   = 1.00f,
        minMoisture      = 0.70f,
        maxMoisture      = 1.00f,
        heightScale      = 1.15f,
        heightOffset     = 0.05f,
        hasRivers        = true,
        riverBlend       = WideRiver,
        relief           = new BiomeRelief { hills = 18f, crags = 75f },
        albedoLayer      = 6
    };

    public static BiomeSettings Wetlands => new()
    {
        name             = "Wetlands / Swamp",
        minTemperature   = 0.38f,
        maxTemperature   = 0.78f,
        minMoisture      = 0.78f,
        maxMoisture      = 1.00f,
        heightScale      = 0.45f,
        heightOffset     = 0.05f,
        hasRivers        = true,
        riverBlend       = SwampRiver,
        relief           = new BiomeRelief { hills = 5f, pools = 1f },
        albedoLayer      = 9
    };

    public readonly static BiomeSettings[] All = new[]
    {
        HeatherMoor,
        BorealForest,
        Steppe,
        TemperateForest,
        TemperateRainforest,
        Desert,
        Savanna,
        TropicalForest,
        TropicalRainforest,
        Wetlands
    };
}