using Unity.Mathematics;
using UnityEngine;

using TheRavine.EntityControl;
using TheRavine.EntityControl.Virology;

namespace TheRavine.Base
{
    // What the player's own body feels. Vitals and stamina are replicated; the rest lives on the authority
    // and reads as empty on a remote client.
    public static class RiveBodySensors
    {
        private static readonly BodyReading Reading = new();
        private static int _readFrame = -1;

        public static void Register(RiveRuntime runtime)
        {
            runtime.RegisterSensor("health", () => TryVitals(out float health, out _) ? RiveWorldSensors.Percent(health) : 0);
            runtime.RegisterSensor("energy", () => TryVitals(out _, out float energy) ? RiveWorldSensors.Percent(energy) : 0);
            runtime.RegisterSensor("stamina", () => RiveWorldSensors.TryPlayer(out PlayerEntity p) ? RiveWorldSensors.Percent(p.StaminaRatio) : 0);
            runtime.RegisterSensor("stress", () => TryRead(out BodyReading r) ? RiveWorldSensors.Percent(r.Stress) : 0);
            runtime.RegisterSensor("age", () => TryRead(out BodyReading r) ? RiveWorldSensors.Percent(r.AgeFraction) : 0);
            runtime.RegisterSensor("hungry", () => (Cues() & AmbientCues.Hungry) != 0 ? 1 : 0);
            runtime.RegisterSensor("cold", () => (Cues() & AmbientCues.Cold) != 0 ? 1 : 0);
            runtime.RegisterSensor("sick", () => IsSick() ? 1 : 0);
            runtime.RegisterSensor("rest", () => RiveWorldSensors.TryPlayer(out PlayerEntity p) && p.Resting ? 1 : 0);
            runtime.RegisterSensor("colony", () => TryRead(out BodyReading r) ? r.ColonyId : ColonyPhenotype.NoColony);
            runtime.RegisterSensor("nest", () => TryRead(out BodyReading r) ? RiveWorldSensors.Percent(r.NestDepth) : 0);
            runtime.RegisterSensor("food", () => TryFood(out _, out float distance) ? RiveWorldSensors.Whole(distance) : -1);
            runtime.RegisterSensor("foodx", () => TryFood(out float2 at, out _) ? RiveWorldSensors.Whole(at.x) : 0);
            runtime.RegisterSensor("foodz", () => TryFood(out float2 at, out _) ? RiveWorldSensors.Whole(at.y) : 0);
        }

        public static AmbientCues Cues() => TryRead(out BodyReading reading) ? AmbientCue.Select(reading, 0f) : AmbientCues.None;

        public static bool IsSick()
        {
            if (!RiveWorldSensors.TryPlayer(out PlayerEntity player)) return false;
            var virology = player.GetEntityComponent<VirologyComponent>();
            return virology != null && virology.TryGetViralInputs(out float load, out _, out _) &&
                ColonyMarks.IsSick(virology.Modifiers.Fever, load, in SimulationRules.Frame);
        }

        public static bool TryVitals(out float health, out float energy)
        {
            health = 0f;
            energy = 0f;
            if (!RiveWorldSensors.TryPlayer(out PlayerEntity player)) return false;
            CreatureCore.ReadVitals(player.GetEntityComponent<StatsComponent>(), null, out health, out energy, out _);
            return true;
        }

        private static bool TryFood(out float2 at, out float distance)
        {
            at = float2.zero;
            distance = -1f;
            return RiveWorldSensors.TryPlayer(out PlayerEntity player) && player.TrySenseFood(out at, out distance);
        }

        // One reading of the body serves every sensor of the frame.
        private static bool TryRead(out BodyReading reading)
        {
            reading = Reading;
            if (_readFrame != Time.frameCount)
            {
                _readFrame = Time.frameCount;
                if (RiveWorldSensors.TryPlayer(out PlayerEntity player)) player.TryRead(Reading);
                else Reading.Status = BodyReadStatus.NotReady;
            }
            return Reading.Status == BodyReadStatus.Ok;
        }
    }
}
