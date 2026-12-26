using System;
using UnityEngine;

namespace TheRavine.Generator
{
    [CreateAssetMenu(fileName = "MapEventRules", menuName = "World/Map Event Rules")]
    public sealed class MapEventRules : ScriptableObject
    {
        public FireRules fire = new();
        public WildWindRules wildWind = new();
        public WeatherRules weather = new();

        private void OnValidate()
        {
            wildWind ??= new WildWindRules();
            wildWind.Validate();
            weather ??= new WeatherRules();
            weather.Validate();
            fire ??= new FireRules();
            fire.maxSize = Mathf.Max(fire.maxSize, fire.minSize);
            fire.defaultSize = Mathf.Clamp(fire.defaultSize, fire.minSize, fire.maxSize);
            fire.spreadMaxReach = Mathf.Max(fire.spreadMaxReach, 1f);
            fire.highEntropySpreadMul = Mathf.Max(fire.highEntropySpreadMul, fire.lowEntropySpreadMul);
            fire.highEntropyReachMul = Mathf.Max(fire.highEntropyReachMul, fire.lowEntropyReachMul);
            fire.highEntropyIgnitionMul = Mathf.Max(fire.highEntropyIgnitionMul, fire.lowEntropyIgnitionMul);
        }
    }

    [Serializable]
    public sealed class FireRules
    {
        [Range(0f, 1f)] public float ignitionChance = 0f;
        public float seasonBias = 0.5f;
        [Min(0.05f)] public float stepInterval = 0.5f;
        [Min(1)] public int maxBurning = 512;

        [Header("Size")]
        [Min(0.01f)] public float defaultSize = 1f;
        [Min(0.01f)] public float minSize = 0.25f;
        [Min(0.01f)] public float maxSize = 8f;

        [Header("Burning")]
        [Min(0.1f)] public float burnSeconds = 6f;
        [Min(0f)] public float burnSizeExponent = 0.5f;
        [Min(0f)] public float damagePerSecond = 8f;
        [Min(0f)] public float heatRadiusPerSize = 0.5f;

        [Header("Spread")]
        [Range(0f, 1f)] public float spreadChance = 0.25f;
        [Min(0f)] public float windBias = 0.8f;
        [Min(0f)] public float spreadReachPerSize = 1.5f;
        [Min(1f)] public float spreadMaxReach = 6f;
        [Min(0f)] public float spreadAttemptsPerSize = 8f;
        [Min(1)] public int spreadMaxAttempts = 32;

        [Header("Rain")]
        [Min(0f)] public float quenchPerSize = 1.6f;
        [Min(0f)] public float quenchSizeExponent = 1.5f;
        [Range(0f, 1f)] public float rainSpreadDamp = 1f;
        [Range(0f, 1f)] public float rainSlow = 0.7f;
        [Range(0.01f, 1f)] public float wetIgnitionLimit = 0.7f;

        [Header("Entropy")]
        [Range(0f, 1f)] public float lowEntropySpreadMul = 0.15f;
        [Min(0f)] public float highEntropySpreadMul = 2.5f;
        [Range(0.1f, 1f)] public float lowEntropyReachMul = 0.35f;
        [Min(0.1f)] public float highEntropyReachMul = 4f;
        [Range(0f, 1f)] public float lowEntropyIgnitionMul = 0.05f;
        [Min(0f)] public float highEntropyIgnitionMul = 3f;
    }
}
