using Unity.Mathematics;
using UnityEngine;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using TheRavine.SFX.Audio;

namespace TheRavine.EntityControl
{
    public static class WorldContactAudio
    {
        private const float TrampledCompaction = 0.4f;
        private const float MudWetness = 0.5f;
        // Half of the rock cover of the terrain shader.
        private const float RockNormalY = 0.55f;
        // Same share as SNOW_WALL_SHARE in SnowLine.hlsl.
        private const float SnowWallShare = 0.1f;
        // Feet deeper than this no longer splash.
        private const float WadeDepth = 0.9f;
        private const float BreathSeconds = 5f;

        public static void Submit(WorldSoundDirector director, MapGenerator map, SoundCue cue, Vector3 position,
            bool built, float intensity, float speed)
        {
            if (!Heard(director, position)) return;
            var request = SoundRequest.Create(cue, position, intensity);
            if (cue == SoundCue.Footstep || cue == SoundCue.Land)
            {
                bool submerged = false;
                SoundSurface surface = SoundSurface.Unknown;
                if (map != null && position.y < map.WaterSurfaceY(position.z)
                    && map.TryGetWaterSurface(position.x, position.z, out float water))
                {
                    submerged = true;
                    surface = cue == SoundCue.Land || water - position.y < WadeDepth ? SoundSurface.Water : SoundSurface.Sand;
                }
                if (!submerged) surface = built ? SoundSurface.Built : GroundSurface(map, position);
                byte level = 0;
                if (built && map != null && map.Settings != null && map.Settings.levelHeight > 0f &&
                    map.TrySampleHeightBilinear(position.x, position.z, out float terrain))
                {
                    level = (byte)math.clamp((int)math.round((position.y - terrain) / map.Settings.levelHeight), 1, byte.MaxValue);
                }
                request = request.WithSurface(surface, level).WithSpeed(speed);
                request.Flags |= SoundRequest.FlagHalfVolume;
            }
            else if (cue == SoundCue.BodyImpact)
            {
                request.Flags |= SoundRequest.FlagHalfVolume;
            }
            director.Submit(in request);
        }

        // An act of any body, creature or player: eating, breathing, breaking, building.
        public static void SubmitAct(SoundCue cue, Vector3 position, float intensity = 1f, SoundSurface surface = SoundSurface.Unknown, bool halfVolume = false)
        {
            WorldSoundDirector director = WorldSoundDirector.Instance;
            if (!Heard(director, position)) return;
            var request = SoundRequest.Create(cue, position, intensity).WithSurface(surface, 0);
            if (halfVolume || cue != SoundCue.LightningHit) request.Flags |= SoundRequest.FlagHalfVolume;
            director.Submit(in request);
        }

        public struct Breathing
        {
            private float immersion, effort, countdown, previousEnergy, strain;
            private bool primed;
            public float Gain { get; private set; }

            public bool Step(float dt, bool alive, bool underwater, float stamina, float energy,
                bool cold, bool injured, bool resting, float immersionLimit, float recovery, out bool gasp)
            {
                gasp = false;
                if (!alive) { this = default; return false; }
                if (!primed) { previousEnergy = energy; primed = true; }
                float expense = math.max(0, previousEnergy - energy);
                previousEnergy = energy;
                effort = math.saturate(math.max(1 - stamina, effort - dt / recovery + expense * 4));
                if (underwater)
                {
                    immersion += dt;
                    return false;
                }
                gasp = immersion > 0 && immersion >= immersionLimit;
                immersion = 0;
                float target = injured ? 1f : math.max(effort, cold ? 0.6f : 0f);
                strain = Mathf.MoveTowards(strain, target, target > strain ? dt * 2 : dt / recovery);
                float stress = strain;
                Gain = (gasp ? 1f : math.lerp(0.5f, 0.9f, stress)) * 0.5f;
                float interval = math.lerp(BreathSeconds, 1.5f, stress);
                countdown = math.min(countdown, interval) - dt;
                if (!gasp && (countdown > 0 || (!resting && stress <= 0))) return false;
                countdown = interval;
                return true;
            }
        }

        // True once per breath of a resting body; elapsed is the state of its breathing.
        public static bool BreathDue(ref float elapsed, float dt)
        {
            elapsed -= dt;
            if (elapsed > 0f) return false;
            elapsed = BreathSeconds;
            return true;
        }

        // Stone and wood sound apart; anything else has no material of its own.
        public static SoundSurface MaterialOf(ObjectInfo info)
        {
            if (info == null) return SoundSurface.Unknown;
            if (info.StoneSize > 0f) return SoundSurface.Rock;
            return info.WoodKind != WoodKind.None || (info.ObjectCanBurn && !info.IsFood) ? SoundSurface.Wood : SoundSurface.Unknown;
        }

        // What hurts a body here, asked from the same laws that hurt it: a client learns only that health fell.
        public static SoundCue HarmCue(MapGenerator map, Vector3 position)
        {
            GlobalMapEvents events = map != null ? map.Events : null;
            if (events == null) return SoundCue.BodyImpact;
            float2 p = new(position.x, position.z);
            WeatherEvent weather = events.Weather != null && !events.Weather.IsDisposed ? events.Weather : null;
            if (weather != null && weather.LightningDamageAt(p) > 0f) return SoundCue.LightningHit;
            if (events.Fire != null && events.Fire.HeatDamageAt(p) > 0f) return SoundCue.Burn;
            if (weather != null && weather.TornadoDamageAt(position) > 0f) return SoundCue.WindHit;
            return events.Wind != null && events.Wind.DamageAt(position) > 0f ? SoundCue.WindHit : SoundCue.BodyImpact;
        }

        public static bool IsRock(float normalY) => normalY < RockNormalY;

        // SnowCover of SnowLine.hlsl without its noise.
        public static float SnowCover(ChunkGenerationSettings settings, float height, float wallBlend, float normalY, float season)
        {
            float2 span = math.lerp((float2)settings.snowValley, (float2)settings.snowWall, math.saturate(wallBlend / SnowWallShare));
            float cover = math.smoothstep(0f, 1f, (height - span.x - season * settings.snowSeasonShift) / math.max(span.y - span.x, 1f));
            return cover * math.smoothstep(settings.snowSlope.x, settings.snowSlope.y, math.saturate(normalY) + 0.15f * (cover - 0.5f));
        }

        public static SoundSurface GroundSurface(MapGenerator map, Vector3 position)
        {
            if (map == null || !map.TryGetChunk(SoilGrid.ChunkOfWorld(position.x, position.z), out ChunkData chunk))
                return SoundSurface.Unknown;

            GlobalMapEvents events = map.Events;
            float normalY = map.SampleNormal(position.x, position.z).y;
            if (map.Settings != null && SnowCover(map.Settings, position.y, map.Ravine.Blend(position.z), normalY,
                    events != null ? events.SeasonValue(SimulationClock.TimeD) : 0f) >= 0.5f)
                return SoundSurface.Snow;
            if (IsRock(normalY)) return SoundSurface.Rock;
            if (events?.Weather != null && !events.Weather.IsDisposed && events.Weather.WetnessAt(new float2(position.x, position.z)) >= MudWetness)
                return SoundSurface.Mud;
            if (chunk.Compaction.IsCreated && chunk.CompactionAt(SoilGrid.OfWorld(position.x, position.z)) >= TrampledCompaction)
                return SoundSurface.Trampled;
            return SoundSurface.Soil;
        }

        private static bool Heard(WorldSoundDirector director, Vector3 position)
            => director != null && director.HasListener
                && (position - director.ListenerPosition).sqrMagnitude <= director.MaxHearingRadius * director.MaxHearingRadius;
    }
}
