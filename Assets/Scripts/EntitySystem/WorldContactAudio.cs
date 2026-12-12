using Unity.Mathematics;
using UnityEngine;
using TheRavine.Generator;
using TheRavine.SFX.Audio;

namespace TheRavine.EntityControl
{
    internal static class WorldContactAudio
    {
        private const float TrampledCompaction = 0.4f;

        public static void Submit(WorldSoundDirector director, MapGenerator map, SoundCue cue, Vector3 position,
            bool built, float intensity, float speed)
        {
            if (director == null || !director.HasListener) return;
            var request = SoundRequest.Create(cue, position, intensity);
            if (cue == SoundCue.Footstep || cue == SoundCue.Land)
            {
                bool submerged = cue == SoundCue.Footstep && map != null && position.y < map.WaterSurfaceY(position.z)
                    && map.TryGetWaterSurface(position.x, position.z, out _);
                SoundSurface surface = submerged ? SoundSurface.Sand : built ? SoundSurface.Built : GroundSurface(map, position);
                byte level = 0;
                if (built && map != null && map.Settings != null && map.Settings.levelHeight > 0f &&
                    map.TrySampleHeightBilinear(position.x, position.z, out float terrain))
                {
                    level = (byte)math.clamp((int)math.round((position.y - terrain) / map.Settings.levelHeight), 1, byte.MaxValue);
                }
                request = request.WithSurface(surface, level).WithSpeed(speed);
            }
            director.Submit(in request);
        }

        private static SoundSurface GroundSurface(MapGenerator map, Vector3 position)
        {
            if (map == null || !map.TryGetChunk(SoilGrid.ChunkOfWorld(position.x, position.z), out ChunkData chunk))
                return SoundSurface.Unknown;
            if (chunk.Compaction.IsCreated && chunk.CompactionAt(SoilGrid.OfWorld(position.x, position.z)) >= TrampledCompaction)
                return SoundSurface.Trampled;
            return SoundSurface.Soil;
        }
    }
}
