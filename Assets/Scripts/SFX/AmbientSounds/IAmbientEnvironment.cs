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
    }
}
