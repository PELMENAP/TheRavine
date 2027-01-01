using System;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.EntityControl;
using TheRavine.Generator;

namespace TheRavine.Base
{
    // What a creature can sense at its own place: a script gets no reading from afar.
    // Weather state lives on the authority only, so its readings are 0 on a remote client.
    public static class RiveWorldSensors
    {
        public static void Register(RiveRuntime runtime)
        {
            runtime.RegisterSensor("x", () => TryBody(out Vector3 p) ? Whole(p.x) : 0);
            runtime.RegisterSensor("y", () => TryBody(out Vector3 p) ? Whole(p.y) : 0);
            runtime.RegisterSensor("z", () => TryBody(out Vector3 p) ? Whole(p.z) : 0);
            runtime.RegisterSensor("rain", () => Weather((w, p) => w.RainAt(p)));
            runtime.RegisterSensor("cloud", () => Weather((w, p) => w.CloudCoverAt(p)));
            runtime.RegisterSensor("charge", () => Weather((w, p) => w.ChargeAt(p)));
            runtime.RegisterSensor("wet", () => Weather((w, p) => w.WetnessAt(p)));
            runtime.RegisterSensor("fire", FireDistance);
            runtime.RegisterSensor("day", () => Percent(WorldDayPhase.Value));
            runtime.RegisterSensor("season", () => TryEvents(out GlobalMapEvents events) ? Percent(events.SeasonValue(SimulationClock.TimeD)) : 0);
            runtime.RegisterSensor("winter", () => TryEvents(out GlobalMapEvents events) && events.IsWinter(SimulationClock.TimeD) ? 1 : 0);
            runtime.RegisterSensor("time", () => Whole((float)SimulationClock.TimeD));
        }

        public static int Whole(float value) => (int)math.clamp(math.round(value), -1e9f, 1e9f);

        public static int Percent(float value) => Whole(value * 100f);

        public static bool TryPlayer(out PlayerEntity player)
        {
            AEntity local = null;
            if (WorldAuthority.TryGetLocalClientId(out ulong id)) ServiceLocator.Players.TryGetPlayerById(id, out local);
            else if (ServiceLocator.Players.GetAllPlayers().Count > 0) local = ServiceLocator.Players.GetAllPlayers()[0];
            player = local as PlayerEntity;
            return player != null && !player.IsDisposed;
        }

        private static bool TryBody(out Vector3 position)
        {
            position = default;
            if (!TryPlayer(out PlayerEntity player)) return false;
            position = player.GetEntityComponent<TransformComponent>().GetEntityPosition();
            return true;
        }

        private static bool TryEvents(out GlobalMapEvents events)
        {
            events = ServiceLocator.Services.TryGet(out MapGenerator map) ? map.Events : null;
            return events != null;
        }

        private static int Weather(Func<WeatherEvent, float2, float> read) => Percent(WeatherHere(read));

        public static float WeatherHere(Func<WeatherEvent, float2, float> read) =>
            TryBody(out Vector3 p) && TryEvents(out GlobalMapEvents events) && events.Weather != null
                ? read(events.Weather, new float2(p.x, p.z))
                : 0f;

        // Metres to the nearest fire inside the range agents have, -1 when there is none.
        public static int FireDistance() =>
            TryBody(out Vector3 p) && TryEvents(out GlobalMapEvents events) && events.Fire != null &&
            events.Fire.TryFindNearestBurning(new float2(p.x, p.z), SimulationRules.Frame.FireSenseRadius, out _, out float distance)
                ? Whole(distance)
                : -1;
    }
}
