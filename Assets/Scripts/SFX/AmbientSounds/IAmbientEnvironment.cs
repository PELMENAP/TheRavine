using UnityEngine;

namespace TheRavine.SFX.AmbientSounds
{
    public interface IAmbientEnvironment
    {
        bool TryReadWind(Vector3 listener, out float speed);

        bool TryReadFire(Vector3 listener, float radius, out Vector3 center, out float distance);
    }
}
