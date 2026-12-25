using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using TheRavine.SFX.AmbientSounds;
using TheRavine.SFX.Audio;

namespace TheRavine.EntityControl
{
    public sealed class WorldAmbienceProbe : IAmbientEnvironment
    {
        private const int WaterDirections = 12;
        private const int CliffTries = 10;
        // Humidity of the climate at which plants begin to rustle and at which they stand dense.
        private const float SparseHumidity = 0.2f, LushHumidity = 0.55f;
        private const float BareNightLife = 0.4f;
        private static readonly float[] WaterRings = { 0.05f, 0.12f, 0.22f, 0.35f, 0.5f, 0.7f, 0.9f };

        private readonly WeatherEvent weather;
        private readonly FireEvent fire;
        private readonly WindField wind;
        private readonly MapGenerator map;
        private readonly ObjectInfoRegistry registry;
        private readonly List<int> radios = new();
        private int radiosRevision = -1;

        public WorldAmbienceProbe(MapGenerator map, ObjectInfoRegistry registry, WeatherEvent weather, FireEvent fire, WindField wind)
        {
            this.map = map;
            this.registry = registry;
            this.weather = weather;
            this.fire = fire;
            this.wind = wind;
        }

        public bool TryReadWind(Vector3 listener, out float speed, out float exposure)
        {
            float2 position = new(listener.x, listener.z);
            bool hasBaseWind = wind != null && wind.isActiveAndEnabled;
            bool hasWeather = weather != null && !weather.IsDisposed;
            speed = math.length(WindField.Read(hasBaseWind ? wind : null, weather, SimulationClock.Time, default).Sample(position));
            exposure = 0f;
            if (map != null && map.TrySampleHeightBilinear(listener.x, listener.z, out float height))
            {
                var settings = map.Settings;
                int mountain = settings.mountainRegionIndex;
                if (mountain > 1 && mountain < settings.regions.Length)
                {
                    float relief = (height - map.Ravine.Surface(listener.x, listener.z)) / MapGenerator.maxTerrainHeight;
                    exposure = Mathf.InverseLerp(settings.regions[mountain - 2].height, settings.regions[mountain - 1].height, relief);
                }
            }
            return hasBaseWind || hasWeather;
        }

        public float WaterDepth(Vector3 listener)
            => map != null && listener.y < map.WaterSurfaceY(listener.z)
                && map.TryGetWaterSurface(listener.x, listener.z, out float surface)
                ? surface - listener.y
                : 0f;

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

        public bool TryReadTornado(Vector3 listener, float radius, out Vector3 center, out float distance, out float strength)
        {
            center = default;
            distance = radius;
            strength = 0f;
            if (weather == null || weather.IsDisposed) return false;

            float2 self = new(listener.x, listener.z);
            float since = (float)math.max(SimulationClock.TimeD - weather.StepTime, 0d);
            bool found = false;
            for (int i = 0; i < weather.TornadoCount; i++)
            {
                float2 at = weather.TornadoPosition(i, since);
                float d = math.distance(self, at);
                if (d >= distance) continue;
                distance = d;
                center = new Vector3(at.x, listener.y, at.y);
                strength = weather.TornadoAt(i).Strength;
                found = true;
            }
            return found;
        }

        public bool TryReadWildWind(Vector3 listener, float radius, out Vector3 center, out float distance)
        {
            center = default;
            distance = radius;
            WildWindEvent gusts = map != null && map.Events != null ? map.Events.Wind : null;
            if (gusts == null || gusts.IsDisposed || !gusts.Active) return false;

            bool found = false;
            for (int i = 0; i < gusts.GustCount; i++)
            {
                float3 at = gusts.GustPosition(i);
                float d = math.distance((float3)listener, at);
                if (d >= distance) continue;
                distance = d;
                center = at;
                found = true;
            }
            return found;
        }

        // Rings around the listener: the first one that touches water gives the distance, the middle of its wet points the direction.
        public bool TryReadWater(Vector3 listener, float radius, out Vector3 center, out float distance, out float flow)
        {
            center = listener;
            distance = 0f;
            flow = 0f;
            if (map == null) return false;

            if (map.TryGetWaterSurface(listener.x, listener.z, out float surface))
            {
                center.y = surface;
                distance = math.abs(listener.y - surface);
                flow = RiverAt(listener.x, listener.z);
                return distance < radius;
            }

            for (int ring = 0; ring < WaterRings.Length; ring++)
            {
                float reach = WaterRings[ring] * radius;
                float3 sum = float3.zero;
                float river = 0f;
                int wet = 0;
                for (int d = 0; d < WaterDirections; d++)
                {
                    math.sincos(d * (2f * math.PI / WaterDirections), out float sin, out float cos);
                    float x = listener.x + cos * reach, z = listener.z + sin * reach;
                    if (!map.TryGetWaterSurface(x, z, out surface)) continue;
                    sum += new float3(x, surface, z);
                    river = math.max(river, RiverAt(x, z));
                    wet++;
                }
                if (wet == 0) continue;

                center = sum / wet;
                flow = river;
                distance = math.length(new float2(reach, listener.y - center.y));
                return distance < radius;
            }
            return false;
        }

        public bool TryReadBlaze(Vector3 listener, float radius, out Vector3 center, out float cells)
        {
            center = listener;
            cells = 0f;
            if (fire == null || fire.IsDisposed || fire.BurningCount == 0) return false;

            cells = fire.BlazeAround(new float2(listener.x, listener.z), radius, out float2 middle);
            center = new Vector3(middle.x, listener.y, middle.y);
            return cells > 0f;
        }

        public float ReadRain(Vector3 listener)
            => weather != null && !weather.IsDisposed ? weather.RainAt(new float2(listener.x, listener.z)) : 0f;

        public float ReadGreenery(Vector3 listener)
            => map != null && !map.TryGetWaterSurface(listener.x, listener.z, out _)
                ? Greenery(listener, WorldContactAudio.GroundSurface(map, listener))
                : 0f;

        private float Greenery(Vector3 listener, SoundSurface ground)
        {
            if (ground == SoundSurface.Rock || ground == SoundSurface.Snow) return 0f;
            if (!map.TryGetChunk(SoilGrid.ChunkOfWorld(listener.x, listener.z), out ChunkData chunk) || !chunk.Climate.IsCreated) return 0f;
            return math.smoothstep(SparseHumidity, LushHumidity, chunk.Climate[TerrainCell(listener.x, listener.z)].y);
        }

        public float ReadNightLife(Vector3 listener)
        {
            if (WorldDayPhase.Sun == null || DayConstants.IsDay(WorldDayPhase.Value)) return 0f;
            if (map == null || (map.Events != null && map.Events.IsWinter(SimulationClock.TimeD))) return 0f;
            if (map.TryGetWaterSurface(listener.x, listener.z, out _)) return 0f;
            SoundSurface ground = WorldContactAudio.GroundSurface(map, listener);
            if (ground == SoundSurface.Rock || ground == SoundSurface.Snow || ground == SoundSurface.Unknown) return 0f;
            return math.lerp(BareNightLife, 1f, Greenery(listener, ground));
        }

        public bool TryFindRadio(Vector3 listener, float radius, out Vector3 position)
        {
            position = default;
            if (map == null || registry == null) return false;
            if (radiosRevision != registry.Revision)
            {
                radiosRevision = registry.Revision;
                radios.Clear();
                for (int id = 0; id < registry.IdCapacity; id++)
                    if (registry.Get(id) is { IsRadio: true }) radios.Add(id);
            }
            if (radios.Count == 0) return false;

            float best = radius * radius;
            bool found = false;
            Position2Int.Unpack(SoilGrid.ChunkOfWorld(listener.x - radius, listener.z - radius), out int x0, out int z0);
            Position2Int.Unpack(SoilGrid.ChunkOfWorld(listener.x + radius, listener.z + radius), out int x1, out int z1);
            for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                if (!map.TryGetChunk(Position2Int.Pack(x, z), out ChunkData chunk) || chunk == null || !chunk.Objects.IsCreated) continue;
                for (int i = 0; i < chunk.Objects.Length; i++)
                {
                    ref readonly ObjectInstInfo inst = ref chunk.Objects.ElementAt(i);
                    if (inst.Amount <= 0 || !radios.Contains(inst.PrefabID)) continue;
                    float d = (inst.Position - listener).sqrMagnitude;
                    if (d >= best) continue;
                    best = d;
                    position = inst.Position;
                    found = true;
                }
            }
            return found;
        }

        public bool TryPickCliff(Vector3 listener, float radius, out Vector3 point)
        {
            point = default;
            if (map == null) return false;
            for (int i = 0; i < CliffTries; i++)
            {
                math.sincos(RavineRandom.RangeFloat(0f, 2f * math.PI), out float sin, out float cos);
                float reach = radius * RavineRandom.RangeFloat(0.25f, 0.8f);
                float x = listener.x + cos * reach, z = listener.z + sin * reach;
                if (!map.TrySampleHeightBilinear(x, z, out float height) || !WorldContactAudio.IsRock(map.SampleNormal(x, z).y)) continue;
                point = new Vector3(x, height, z);
                return true;
            }
            return false;
        }

        private float RiverAt(float x, float z)
            => map.TryGetChunk(SoilGrid.ChunkOfWorld(x, z), out ChunkData chunk) && chunk.RiverBlend.IsCreated
                ? chunk.RiverBlend[TerrainCell(x, z)]
                : 0f;

        private static int TerrainCell(float x, float z)
        {
            const int mask = MapGenerator.TerrainSide - 1;
            int cx = (int)math.floor(x * MapGenerator.InvTerrainScale) & mask;
            int cz = (int)math.floor(z * MapGenerator.InvTerrainScale) & mask;
            return (cz << MapGenerator.TerrainRowShift) | cx;
        }
    }
}
