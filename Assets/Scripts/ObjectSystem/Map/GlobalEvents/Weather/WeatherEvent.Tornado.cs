using System;
using Unity.Mathematics;

using TheRavine.Base;
using TheRavine.Extensions;

namespace TheRavine.Generator
{
    public struct Tornado
    {
        public float2 Position;
        // Where it stood a step ago.
        public float2 Before;
        public float2 Velocity;
        public float Strength;
        // Seconds it lives without a swirl to feed it: only a requested one has them.
        public float Hold;
        public float Seed;
    }

    // A tornado stands where the air of the shared field gathers and spins at once, and lasts as long as it does.
    public sealed partial class WeatherEvent
    {
        private const float RequestedSeconds = 40f;
        private const float FollowSeconds = 4f;

        private readonly Tornado[] _tornadoes = new Tornado[AirMath.MaxTornadoes];
        private int _tornadoCount;
        private float2 _tornadoRequest;
        private bool _tornadoRequested;

        public int TornadoCount => _tornadoCount;
        public Tornado TornadoAt(int i) => _tornadoes[i];
        public float2 TornadoPosition(int i, float since) => WeatherMath.Extrapolate(_tornadoes[i].Position, _tornadoes[i].Velocity, since);

        public void RequestTornado(float2 position)
        {
            _tornadoRequest = position;
            _tornadoRequested = true;
        }

        // The same for every creature, the player included. The damage of the whole last step.
        public float TornadoDamageAt(float3 p)
        {
            if (_disposed || _tornadoCount == 0 || p.y >= _rules.cloudPlaneY) return 0f;

            float damageMul = math.lerp(_rules.tornadoDamageLowMul, _rules.tornadoDamageHighMul,
                math.saturate(WeatherMath.EntropyFactor(WorldEntropy.Current, _rules.tornadoEntropyThreshold)));
            float sum = 0f;
            for (int i = 0; i < _tornadoCount; i++)
            {
                ref readonly Tornado tornado = ref _tornadoes[i];
                sum += tornado.Strength * AirMath.VortexDamage(p.xz, tornado.Before, tornado.Position,
                    2f * _rules.tornadoCore, _rules.tornadoDamagePerSecond * damageMul, LastStep);
            }
            return sum;
        }

        public bool TryFindNearestTornado(float2 p, float radius, out float2 source, out float distance)
        {
            source = default;
            distance = radius;
            bool found = false;
            for (int i = 0; i < _tornadoCount; i++)
            {
                float d = math.distance(p, _tornadoes[i].Position);
                if (d >= distance) continue;
                distance = d;
                source = _tornadoes[i].Position;
                found = true;
            }
            return found;
        }

        // A replica holds no weather of its own: it shows the tornadoes the server last told of and lets them travel on.
        public void Mirror(double serverTime, ReadOnlySpan<Tornado> tornadoes)
        {
            if (_disposed || WorldAuthority.IsAuthority) return;

            StepTime = SimulationClock.TimeD;
            _clockLead = serverTime - StepTime;
            _tornadoCount = math.min(tornadoes.Length, _tornadoes.Length);
            for (int i = 0; i < _tornadoCount; i++) _tornadoes[i] = tornadoes[i];
        }

        private void FillTornadoes(ref WindSampler sampler, float since)
        {
            sampler.VortexCount = _tornadoCount;
            for (int i = 0; i < _tornadoCount; i++)
                sampler.Vortices[i] = new float4(TornadoPosition(i, since), _rules.tornadoCore, _rules.tornadoWind * _tornadoes[i].Strength);
        }

        private void MoveTornadoes(float step)
        {
            var tracks = _air.Tracks;
            for (int i = 0; i < _tornadoCount; i++)
            {
                ref Tornado tornado = ref _tornadoes[i];
                tornado.Before = tornado.Position;
                tornado.Position += tornado.Velocity * step;
                tracks[i] = new float4(tornado.Position, 0f, 0f);
            }
        }

        private void GrowTornadoes(float step)
        {
            float tornadoFactor = WeatherMath.EntropyFactor(WorldEntropy.Current, _rules.tornadoEntropyThreshold);
            var tracks = _air.Tracks;
            float4 birth = tracks[AirMath.MaxTornadoes];
            for (int i = _tornadoCount - 1; i >= 0; i--)
            {
                ref Tornado tornado = ref _tornadoes[i];
                float4 track = tracks[i];
                bool fed = track.z > 0f && track.w >= _rules.tornadoSpin * 0.5f;
                tornado.Hold -= step;
                tornado.Strength = fed || tornado.Hold > 0f
                    ? math.min(tornado.Strength + step / _rules.tornadoGrowSeconds, 1f)
                    : tornado.Strength - step / _rules.tornadoFadeSeconds;
                tornado.Velocity = _motion.Velocity + (fed ? (track.xy - tornado.Position) / FollowSeconds : float2.zero);
                if (tornado.Strength <= 0f)
                {
                    _tornadoes[i] = _tornadoes[--_tornadoCount];
                    continue;
                }
                if (tornadoFactor > 0f && _rules.tornadoObjectBreakChance > 0f)
                    ScatterObjects(tornado.Position, tornado.Strength * tornadoFactor);
            }

            if (_tornadoRequested)
            {
                _tornadoRequested = false;
                AddTornado(_tornadoRequest, RequestedSeconds);
            }
            else if (tornadoFactor > 0f && birth.z > 0f && _tornadoCount < _rules.maxTornadoes
                     && RavineRandom.RangeFloat() < 1f - math.exp(-_rules.tornadoPerSecond * tornadoFactor * step))
            {
                AddTornado(birth.xy, 0f);
            }
        }

        private void ScatterObjects(float2 center, float intensity)
        {
            float chance = _rules.tornadoObjectBreakChance * math.saturate(intensity);
            if (!(chance > 0f) || RavineRandom.RangeFloat() >= chance) return;

            math.sincos(RavineRandom.RangeFloat() * (2f * math.PI), out float s, out float c);
            float2 q = center + new float2(c, s) * (_rules.tornadoCore * math.sqrt(RavineRandom.RangeFloat()));
            int cx = (int)math.floor(q.x * MapGenerator.InvTerrainScale);
            int cz = (int)math.floor(q.y * MapGenerator.InvTerrainScale);
            long packed = Position2Int.Pack(cx << MapGenerator.TerrainShift, cz << MapGenerator.TerrainShift);
            if (_map.Commands.HasPendingRemove(packed) || !_map.TryGetObject(packed, out ObjectInstInfo victim)) return;

            _map.Commands.Push(new WorldCommand
            {
                Kind = WorldCommand.Remove,
                Pos = packed,
                PrefabId = victim.PrefabID,
                ExpectedPrefabId = victim.PrefabID,
                PublishResult = 1
            });
            ObjectDestroyed?.Invoke(packed, victim.BaseLevel);
        }

        private void AddTornado(float2 position, float hold)
        {
            if (_tornadoCount >= _tornadoes.Length) return;
            _tornadoes[_tornadoCount++] = new Tornado
            {
                Position = position,
                Before = position,
                Velocity = _motion.Velocity,
                Strength = 0.05f,
                Hold = hold,
                Seed = RavineRandom.RangeFloat()
            };
        }
    }
}
