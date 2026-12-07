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

        public WorldAmbienceProbe(WeatherEvent weather, FireEvent fire)
        {
            this.weather = weather;
            this.fire = fire;
        }

        public bool TryReadWind(Vector3 listener, out float speed)
        {
            speed = 0f;
            if (weather == null || weather.IsDisposed) return false;
            speed = math.length(weather.WindAt(new float2(listener.x, listener.z)));
            return true;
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
