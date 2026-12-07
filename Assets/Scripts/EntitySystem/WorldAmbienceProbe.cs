using Unity.Mathematics;
using UnityEngine;
using TheRavine.Generator;
using TheRavine.SFX.AmbientSounds;

namespace TheRavine.EntityControl
{
    public sealed class WorldAmbienceProbe : IAmbientEnvironment
    {
        private readonly WeatherEvent weather;
        private readonly FireEvent fire;
        private readonly WindField wind;

        public WorldAmbienceProbe(WeatherEvent weather, FireEvent fire, WindField wind)
        {
            this.weather = weather;
            this.fire = fire;
            this.wind = wind;
        }

        public bool TryReadWind(Vector3 listener, out float speed)
        {
            float2 position = new(listener.x, listener.z);
            bool hasBaseWind = wind != null && wind.isActiveAndEnabled;
            bool hasWeather = weather != null && !weather.IsDisposed;
            float2 flow = hasBaseWind ? wind.GetSampler(SimulationClock.Time, default).Sample(position) : float2.zero;
            if (hasWeather) flow += weather.WindAt(position);
            speed = math.length(flow);
            return hasBaseWind || hasWeather;
        }

        public bool TryReadFire(Vector3 listener, float radius, out Vector3 center, out float distance)
        {
            center = default;
            distance = -1f;
            if (fire == null || fire.IsDisposed) return false;

            int cells = Mathf.Max(1, Mathf.CeilToInt(radius / MapGenerator.TerrainScale));
            if (!fire.TryFindNearestBurning(new float2(listener.x, listener.z), cells, out float2 found, out float meters)) return false;

            center = new Vector3(found.x, listener.y, found.y);
            distance = meters;
            return true;
        }
    }
}
