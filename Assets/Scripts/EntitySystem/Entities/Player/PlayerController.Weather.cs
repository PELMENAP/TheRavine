using System;
using Unity.Mathematics;
using Unity.Netcode;
using UnityEngine;

using TheRavine.Base;
using TheRavine.Generator;

namespace TheRavine.EntityControl
{
    // Whatever can hurt a body must be seen by its owner: the server sends a remote owner the tornadoes and the clock of the wind.
    public partial class PlayerController
    {
        [SerializeField, Min(0.5f)] private float weatherClockSeconds = 5f;
        private int weatherStepSent;
        private bool tornadoesSent;
        private double nextWeatherClock;

        private void PublishWeather()
        {
            if (IsOwner) return;
            WeatherEvent weather = map?.Events?.Weather;
            if (weather == null || weather.IsDisposed || weather.StepIndex == weatherStepSent) return;
            weatherStepSent = weather.StepIndex;

            double now = SimulationClock.TimeD;
            bool any = weather.TornadoCount > 0;
            if (!any && !tornadoesSent && now < nextWeatherClock) return;
            nextWeatherClock = now + weatherClockSeconds;
            tornadoesSent = any;
            TornadoClientRpc(TornadoPacket.Of(weather, now), OwnerTarget());
        }

        [ClientRpc]
        private void TornadoClientRpc(TornadoPacket packet, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner || IsServer) return;
            WeatherEvent weather = map?.Events?.Weather;
            Span<Tornado> tornadoes = stackalloc Tornado[AirMath.MaxTornadoes];
            if (weather != null && packet.TryDecode(tornadoes, out int count)) weather.Mirror(packet.Time, tornadoes[..count]);
        }
    }

    public struct TornadoPacket : INetworkSerializable
    {
        private const float MaxCoordinate = 1e7f;
        private const float MaxSpeed = 1e4f;

        public double Time;
        public byte Count;
        // xy: place at Time, zw: velocity.
        public float4x4 Tracks;
        public float4 Strength, Seed;

        public static TornadoPacket Of(WeatherEvent weather, double now)
        {
            var packet = new TornadoPacket { Time = now, Count = (byte)math.min(weather.TornadoCount, AirMath.MaxTornadoes) };
            float since = (float)math.max(now - weather.StepTime, 0d);
            for (int i = 0; i < packet.Count; i++)
            {
                Tornado tornado = weather.TornadoAt(i);
                packet.Tracks[i] = new float4(weather.TornadoPosition(i, since), tornado.Velocity);
                packet.Strength[i] = tornado.Strength;
                packet.Seed[i] = tornado.Seed;
            }
            return packet;
        }

        public bool TryDecode(Span<Tornado> tornadoes, out int count)
        {
            count = 0;
            if (!math.isfinite(Time) || Time < 0d || Count > tornadoes.Length || Count > AirMath.MaxTornadoes) return false;
            for (int i = 0; i < Count; i++)
            {
                float4 track = Tracks[i];
                if (!(math.cmax(math.abs(track.xy)) <= MaxCoordinate) || !(math.cmax(math.abs(track.zw)) <= MaxSpeed)
                    || !(Strength[i] >= 0f && Strength[i] <= 1f) || !(Seed[i] >= 0f && Seed[i] <= 1f)) return false;
                tornadoes[i] = new Tornado { Position = track.xy, Before = track.xy, Velocity = track.zw, Strength = Strength[i], Seed = Seed[i] };
            }
            count = Count;
            return true;
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Time);
            serializer.SerializeValue(ref Count);
            int count = math.min((int)Count, AirMath.MaxTornadoes);
            for (int i = 0; i < count; i++)
            {
                float4 track = Tracks[i];
                float strength = Strength[i], seed = Seed[i];
                serializer.SerializeValue(ref track.x);
                serializer.SerializeValue(ref track.y);
                serializer.SerializeValue(ref track.z);
                serializer.SerializeValue(ref track.w);
                serializer.SerializeValue(ref strength);
                serializer.SerializeValue(ref seed);
                Tracks[i] = track;
                Strength[i] = strength;
                Seed[i] = seed;
            }
        }
    }
}
