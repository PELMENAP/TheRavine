using UnityEngine;

namespace TheRavine.SFX.AmbientSounds
{
    public interface IAmbientEnvironment
    {
        bool TryReadWind(Vector3 listener, out float speed, out float exposure);

        float WaterDepth(Vector3 listener);

        bool TryReadFire(Vector3 listener, float radius, out Vector3 center, out float distance);

        bool TryReadTornado(Vector3 listener, float radius, out Vector3 center, out float distance, out float strength);

        bool TryReadWildWind(Vector3 listener, float radius, out Vector3 center, out float distance);

        // The nearest open water; flow is 0 in standing water and 1 in the bed of a river.
        bool TryReadWater(Vector3 listener, float radius, out Vector3 center, out float distance, out float flow);

        // Burning ground around, counted in cells that weigh less with distance.
        bool TryReadBlaze(Vector3 listener, float radius, out Vector3 center, out float cells);

        float ReadRain(Vector3 listener);

        // Leaves and grass around that the wind can move, 0..1.
        float ReadGreenery(Vector3 listener);

        // Insects of the night, 0..1.
        float ReadNightLife(Vector3 listener);

        // The nearest radio that stands within the radius.
        bool TryFindRadio(Vector3 listener, float radius, out Vector3 position);

        // A point on a steep slope around, a new one with every call.
        bool TryPickCliff(Vector3 listener, float radius, out Vector3 point);
    }
}
