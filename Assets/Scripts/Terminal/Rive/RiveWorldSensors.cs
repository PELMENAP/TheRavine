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

        private static int Whole(float value) => (int)math.clamp(math.round(value), -1e9f, 1e9f);

        private static int Percent(float value) => Whole(value * 100f);

        private static bool TryBody(out Vector3 position)
        {
            position = default;
            AEntity player = null;
            if (WorldAuthority.TryGetLocalClientId(out ulong id)) ServiceLocator.Players.TryGetPlayerById(id, out player);
            else if (ServiceLocator.Players.GetAllPlayers().Count > 0) player = ServiceLocator.Players.GetAllPlayers()[0];
            if (player == null) return false;
            position = player.GetEntityComponent<TransformComponent>().GetEntityPosition();
            return true;
        }

        private static bool TryEvents(out GlobalMapEvents events)
        {
            events = ServiceLocator.Services.TryGet(out MapGenerator map) ? map.Events : null;
            return events != null;
        }

        private static int Weather(Func<WeatherEvent, float2, float> read) =>
            TryBody(out Vector3 p) && TryEvents(out GlobalMapEvents events) && events.Weather != null
                ? Percent(read(events.Weather, new float2(p.x, p.z)))
                : 0;

        // Metres to the nearest fire inside the range agents have, -1 when there is none.
        private static int FireDistance() =>
            TryBody(out Vector3 p) && TryEvents(out GlobalMapEvents events) && events.Fire != null &&
            events.Fire.TryFindNearestBurning(new float2(p.x, p.z), SimulationRules.Frame.FireSenseRadius, out _, out float distance)
                ? Whole(distance)
                : -1;
    }
}
