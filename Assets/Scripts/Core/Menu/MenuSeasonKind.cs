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
}
