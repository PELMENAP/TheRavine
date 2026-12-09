using UnityEngine;
using TheRavine.Generator;

public class RippleTrigger : MonoBehaviour
{
    [SerializeField] private float heightAboveSurface = 0.85f;
    [SerializeField] private float depthBelowSurface = 1.8f;
    [SerializeField] private float minSpeedThreshold = 0.25f;
    [SerializeField] private float referenceSpeed = 6f;
    [SerializeField] private float baseRadius = 0.8f;
    [SerializeField] private float maxRadius = 1.6f;
    [SerializeField] private float maxStrength = 1f;
    [SerializeField] private float stampCooldown = 0.05f;

    private Vector3 _lastPos;
    private float _lastStampTime;

    private void OnEnable()
    {
        _lastPos = transform.position;
        _lastStampTime = -stampCooldown;
    }

    private void FixedUpdate()
    {
        Vector3 pos = transform.position;
        Vector3 delta = pos - _lastPos;
        _lastPos = pos;

        float dt = Time.fixedDeltaTime;
        float speedSqr = delta.sqrMagnitude / (dt * dt);
        if (speedSqr < minSpeedThreshold * minSpeedThreshold) return;

        if (Time.time - _lastStampTime < stampCooldown) return;
        var system = RippleStampSystem.Instance;
        if (system == null || !ServiceLocator.Services.TryGet(out MapGenerator map)) return;
        float relativeY = pos.y - map.WaterSurfaceY(pos.z);
        if (relativeY >= heightAboveSurface || relativeY <= -depthBelowSurface
            || !map.TryGetWaterSurface(pos.x, pos.z, out float surface)) return;
        _lastStampTime = Time.time;

        float speed = Mathf.Sqrt(speedSqr);
        float t = Mathf.Clamp01(speed / Mathf.Max(referenceSpeed, 0.01f));
        float radius = Mathf.Lerp(baseRadius, maxRadius, t);
        float strength = Mathf.Lerp(0.15f, maxStrength, t);

        system.Stamp(new Vector3(pos.x, surface, pos.z), radius, strength);
    }
}
