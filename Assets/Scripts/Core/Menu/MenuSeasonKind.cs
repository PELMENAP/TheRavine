using System;
using UnityEngine;

namespace TheRavine.Base
{
    public enum MenuSeasonKind
    {
        Spring = 0,
        Summer = 1,
        Autumn = 2,
        Winter = 3
    }

    public enum MenuQualityTier
    {
        Ordinary = 0,
        LowCost = 1
    }

    public static class MenuSeasonResolver
    {
        public static MenuSeasonKind Resolve(
            MenuSeasonKind fallback,
            bool useUiSeasonProvider,
            bool hasSelectedSaveSeason,
            MenuSeasonKind selectedSaveSeason)
        {
            if (hasSelectedSaveSeason && Enum.IsDefined(typeof(MenuSeasonKind), selectedSaveSeason))
                return selectedSaveSeason;

            if (useUiSeasonProvider)
            {
                int uiSeason = SlavicMotifs.CurrentSeason;
                if ((uint)uiSeason <= 3u)
                    return (MenuSeasonKind)uiSeason;
            }

            return Enum.IsDefined(typeof(MenuSeasonKind), fallback) ? fallback : MenuSeasonKind.Summer;
        }

        public static MenuQualityTier ResolveQualityTier(GraphicsPreset preset, bool forceLowCost)
        {
            if (forceLowCost || preset == GraphicsPreset.Low)
                return MenuQualityTier.LowCost;
            return MenuQualityTier.Ordinary;
        }

        public static string DisplayKey(MenuSeasonKind season) => season switch
        {
            MenuSeasonKind.Spring => "spring",
            MenuSeasonKind.Summer => "summer",
            MenuSeasonKind.Autumn => "autumn",
            MenuSeasonKind.Winter => "winter",
            _ => "summer"
        };
    }

    [Serializable]
    public struct MenuSeasonLighting
    {
        public Color sunColor;
        public float sunIntensity;
        public Vector3 sunEuler;
        public Color ambientSky;
        public Color ambientEquator;
        public Color ambientGround;
        public bool fogEnabled;
        public Color fogColor;
        public float fogDensity;
        public float nightBlend;
        public float skyExposure;
        public Color skyTint;
        public Color skyTintUpward;
        public Color skyFogColor;

        public static MenuSeasonLighting DefaultFor(MenuSeasonKind season) => season switch
        {
            MenuSeasonKind.Spring => new MenuSeasonLighting
            {
                sunColor = new Color(0.98f, 0.96f, 0.91f, 1f),
                sunIntensity = 1.45f,
                sunEuler = new Vector3(24f, -38f, 0f),
                ambientSky = new Color(0.56f, 0.67f, 0.78f, 1f),
                ambientEquator = new Color(0.46f, 0.50f, 0.48f, 1f),
                ambientGround = new Color(0.24f, 0.25f, 0.21f, 1f),
                fogEnabled = true,
                fogColor = new Color(0.68f, 0.76f, 0.80f, 1f),
                fogDensity = 0.0042f,
                nightBlend = 0f,
                skyExposure = 1.05f,
                skyTint = new Color(0.56f, 0.69f, 0.86f, 1f),
                skyTintUpward = new Color(0.24f, 0.44f, 0.76f, 1f),
                skyFogColor = new Color(0.75f, 0.82f, 0.86f, 1f)
            },
            MenuSeasonKind.Autumn => new MenuSeasonLighting
            {
                sunColor = new Color(1.00f, 0.80f, 0.56f, 1f),
                sunIntensity = 1.60f,
                sunEuler = new Vector3(17f, -48f, 0f),
                ambientSky = new Color(0.54f, 0.58f, 0.66f, 1f),
                ambientEquator = new Color(0.48f, 0.40f, 0.30f, 1f),
                ambientGround = new Color(0.25f, 0.19f, 0.13f, 1f),
                fogEnabled = true,
                fogColor = new Color(0.72f, 0.64f, 0.54f, 1f),
                fogDensity = 0.0048f,
                nightBlend = 0.04f,
                skyExposure = 0.98f,
                skyTint = new Color(0.68f, 0.60f, 0.56f, 1f),
                skyTintUpward = new Color(0.25f, 0.36f, 0.58f, 1f),
                skyFogColor = new Color(0.76f, 0.66f, 0.55f, 1f)
            },
            MenuSeasonKind.Winter => new MenuSeasonLighting
            {
                sunColor = new Color(0.86f, 0.91f, 1.00f, 1f),
                sunIntensity = 1.15f,
                sunEuler = new Vector3(13f, -32f, 0f),
                ambientSky = new Color(0.62f, 0.70f, 0.80f, 1f),
                ambientEquator = new Color(0.58f, 0.63f, 0.68f, 1f),
                ambientGround = new Color(0.38f, 0.42f, 0.46f, 1f),
                fogEnabled = true,
                fogColor = new Color(0.78f, 0.83f, 0.88f, 1f),
                fogDensity = 0.0062f,
                nightBlend = 0.08f,
                skyExposure = 0.96f,
                skyTint = new Color(0.66f, 0.74f, 0.84f, 1f),
                skyTintUpward = new Color(0.38f, 0.50f, 0.66f, 1f),
                skyFogColor = new Color(0.82f, 0.86f, 0.90f, 1f)
            },
            _ => new MenuSeasonLighting
            {
                sunColor = new Color(1.00f, 0.92f, 0.78f, 1f),
                sunIntensity = 1.75f,
                sunEuler = new Vector3(22f, -42f, 0f),
                ambientSky = new Color(0.52f, 0.65f, 0.80f, 1f),
                ambientEquator = new Color(0.45f, 0.48f, 0.42f, 1f),
                ambientGround = new Color(0.21f, 0.23f, 0.18f, 1f),
                fogEnabled = true,
                fogColor = new Color(0.66f, 0.73f, 0.78f, 1f),
                fogDensity = 0.0036f,
                nightBlend = 0f,
                skyExposure = 1.05f,
                skyTint = new Color(0.52f, 0.66f, 0.88f, 1f),
                skyTintUpward = new Color(0.18f, 0.40f, 0.78f, 1f),
                skyFogColor = new Color(0.72f, 0.79f, 0.84f, 1f)
            }
        };
    }

    [CreateAssetMenu(fileName = "MenuSeasonPreset", menuName = "TheRavine/Menu/Season Preset")]
    public sealed class MenuSeasonPreset : ScriptableObject
    {
        [Header("Identity")]
        public MenuSeasonKind season = MenuSeasonKind.Summer;
        public string label = "Summer";

        [Header("Lighting & Sky")]
        public MenuSeasonLighting lighting = MenuSeasonLighting.DefaultFor(MenuSeasonKind.Summer);

        [Header("Foliage & Ground Masks")]
        public Color foliagePrimary = new(0.32f, 0.47f, 0.20f, 1f);
        public Color foliageSecondary = new(0.48f, 0.56f, 0.24f, 1f);
        public Color grassTint = new(0.34f, 0.48f, 0.22f, 1f);
        public Color groundTint = new(0.46f, 0.43f, 0.34f, 1f);
        [Range(0f, 1f)] public float leafDensity = 1f;
        [Range(0f, 1f)] public float frostAmount = 0f;
        [Range(0f, 1f)] public float wetnessAmount = 0.25f;
        [Range(0f, 1f)] public float fallenLeavesAmount = 0.15f;

        [Header("Water")]
        public Color waterShallow = new(0.24f, 0.38f, 0.40f, 1f);
        public Color waterDeep = new(0.06f, 0.15f, 0.22f, 1f);
        [Range(0f, 1f)] public float waterIceAmount = 0f;
        [Range(0f, 1f)] public float waterRippleScale = 0.28f;
        [Range(0f, 1f)] public float waterReflectionStrength = 0.78f;

        [Header("Wind & Ambient Motion")]
        public Vector2 windDirection = new(0.86f, 0.51f);
        [Range(0f, 2f)] public float windStrength = 0.38f;
        [Range(0f, 2f)] public float windPulse = 0.55f;
        public Color particleColor = new(0.85f, 0.88f, 0.60f, 0.45f);
        [Range(0f, 1f)] public float particleDensity = 0.15f;
        public float particleFallSpeed = 0.35f;

        [Header("Birds")]
        public Color birdColorNear = new(0.18f, 0.20f, 0.23f, 1f);
        public Color birdColorFar = new(0.46f, 0.52f, 0.58f, 1f);
        [Range(0.1f, 1f)] public float birdCountScale = 1f;
        [Range(0.2f, 1.5f)] public float birdSpeedScale = 1f;

        [Header("Plate Grading")]
        public Color plateTint = Color.white;
        public float plateExposure = 1f;
        [Range(0f, 1f)] public float plateSaturation = 1f;

        public void ApplyDefaults(MenuSeasonKind targetSeason)
        {
            season = targetSeason;
            label = targetSeason.ToString();
            lighting = MenuSeasonLighting.DefaultFor(targetSeason);

            switch (targetSeason)
            {
                case MenuSeasonKind.Spring:
                    foliagePrimary = new Color(0.46f, 0.58f, 0.24f, 1f);
                    foliageSecondary = new Color(0.64f, 0.70f, 0.34f, 1f);
                    grassTint = new Color(0.44f, 0.56f, 0.26f, 1f);
                    groundTint = new Color(0.44f, 0.40f, 0.34f, 1f);
                    leafDensity = 0.58f;
                    frostAmount = 0.14f;
                    wetnessAmount = 0.68f;
                    fallenLeavesAmount = 0.22f;
                    waterShallow = new Color(0.28f, 0.43f, 0.46f, 1f);
                    waterDeep = new Color(0.08f, 0.18f, 0.26f, 1f);
                    waterIceAmount = 0.08f;
                    waterRippleScale = 0.32f;
                    waterReflectionStrength = 0.80f;
                    windDirection = new Vector2(0.82f, 0.57f);
                    windStrength = 0.42f;
                    windPulse = 0.65f;
                    particleColor = new Color(0.92f, 0.94f, 0.80f, 0.38f);
                    particleDensity = 0.20f;
                    particleFallSpeed = 0.25f;
                    birdColorNear = new Color(0.20f, 0.23f, 0.27f, 1f);
                    birdColorFar = new Color(0.50f, 0.58f, 0.66f, 1f);
                    birdCountScale = 1.0f;
                    birdSpeedScale = 1.05f;
                    plateTint = new Color(0.96f, 1.00f, 1.02f, 1f);
                    plateExposure = 1.02f;
                    plateSaturation = 0.94f;
                    break;

                case MenuSeasonKind.Autumn:
                    foliagePrimary = new Color(0.70f, 0.39f, 0.14f, 1f);
                    foliageSecondary = new Color(0.84f, 0.61f, 0.20f, 1f);
                    grassTint = new Color(0.56f, 0.44f, 0.20f, 1f);
                    groundTint = new Color(0.46f, 0.35f, 0.24f, 1f);
                    leafDensity = 0.72f;
                    frostAmount = 0.05f;
                    wetnessAmount = 0.45f;
                    fallenLeavesAmount = 0.92f;
                    waterShallow = new Color(0.24f, 0.32f, 0.33f, 1f);
                    waterDeep = new Color(0.06f, 0.12f, 0.18f, 1f);
                    waterIceAmount = 0f;
                    waterRippleScale = 0.34f;
                    waterReflectionStrength = 0.74f;
                    windDirection = new Vector2(0.92f, 0.39f);
                    windStrength = 0.52f;
                    windPulse = 0.72f;
                    particleColor = new Color(0.78f, 0.42f, 0.16f, 0.85f);
                    particleDensity = 0.55f;
                    particleFallSpeed = 0.62f;
                    birdColorNear = new Color(0.16f, 0.15f, 0.16f, 1f);
                    birdColorFar = new Color(0.44f, 0.40f, 0.36f, 1f);
                    birdCountScale = 0.90f;
                    birdSpeedScale = 0.95f;
                    plateTint = new Color(1.04f, 0.94f, 0.86f, 1f);
                    plateExposure = 0.98f;
                    plateSaturation = 1.02f;
                    break;

                case MenuSeasonKind.Winter:
                    foliagePrimary = new Color(0.52f, 0.56f, 0.60f, 1f);
                    foliageSecondary = new Color(0.78f, 0.82f, 0.88f, 1f);
                    grassTint = new Color(0.62f, 0.64f, 0.62f, 1f);
                    groundTint = new Color(0.76f, 0.80f, 0.86f, 1f);
                    leafDensity = 0.0f;
                    frostAmount = 0.92f;
                    wetnessAmount = 0.12f;
                    fallenLeavesAmount = 0.08f;
                    waterShallow = new Color(0.44f, 0.54f, 0.62f, 1f);
                    waterDeep = new Color(0.11f, 0.20f, 0.28f, 1f);
                    waterIceAmount = 0.78f;
                    waterRippleScale = 0.14f;
                    waterReflectionStrength = 0.66f;
                    windDirection = new Vector2(0.74f, 0.67f);
                    windStrength = 0.26f;
                    windPulse = 0.38f;
                    particleColor = new Color(0.92f, 0.95f, 1.00f, 0.65f);
                    particleDensity = 0.40f;
                    particleFallSpeed = 0.42f;
                    birdColorNear = new Color(0.14f, 0.16f, 0.20f, 1f);
                    birdColorFar = new Color(0.54f, 0.60f, 0.68f, 1f);
                    birdCountScale = 0.42f;
                    birdSpeedScale = 0.72f;
                    plateTint = new Color(0.90f, 0.95f, 1.05f, 1f);
                    plateExposure = 0.94f;
                    plateSaturation = 0.58f;
                    break;

                default:
                    foliagePrimary = new Color(0.30f, 0.46f, 0.19f, 1f);
                    foliageSecondary = new Color(0.48f, 0.58f, 0.24f, 1f);
                    grassTint = new Color(0.34f, 0.48f, 0.22f, 1f);
                    groundTint = new Color(0.46f, 0.42f, 0.33f, 1f);
                    leafDensity = 1.0f;
                    frostAmount = 0.0f;
                    wetnessAmount = 0.22f;
                    fallenLeavesAmount = 0.16f;
                    waterShallow = new Color(0.24f, 0.38f, 0.40f, 1f);
                    waterDeep = new Color(0.06f, 0.15f, 0.22f, 1f);
                    waterIceAmount = 0.0f;
                    waterRippleScale = 0.26f;
                    waterReflectionStrength = 0.78f;
                    windDirection = new Vector2(0.86f, 0.51f);
                    windStrength = 0.36f;
                    windPulse = 0.52f;
                    particleColor = new Color(0.94f, 0.92f, 0.72f, 0.32f);
                    particleDensity = 0.16f;
                    particleFallSpeed = 0.20f;
                    birdColorNear = new Color(0.18f, 0.20f, 0.23f, 1f);
                    birdColorFar = new Color(0.48f, 0.54f, 0.60f, 1f);
                    birdCountScale = 1.0f;
                    birdSpeedScale = 1.0f;
                    plateTint = Color.white;
                    plateExposure = 1.0f;
                    plateSaturation = 1.0f;
                    break;
            }
        }
    }
}
