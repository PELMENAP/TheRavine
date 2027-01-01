using UnityEngine;
using TheRavine.Generator;

public class RippleTrigger : MonoBehaviour
{
    [SerializeField] private float heightAboveSurface = 0.85f;
    [SerializeField, Min(0.01f)] private float rippleFadeDepth = 8f;
    [SerializeField] private float minSpeedThreshold = 0.25f;
    [SerializeField] private float referenceSpeed = 6f;
    [SerializeField] private float baseRadius = 0.8f;
    [SerializeField] private float maxRadius = 1.6f;
    [SerializeField] private float maxStrength = 1f;
    [SerializeField] private float stampCooldown = 0.05f;
    [Header("Splash Audio")]
    [SerializeField] private float splashMaxHeight = 0.15f;
    [SerializeField, Min(0.05f)] private float splashFadeDepth = 0.65f;
    [SerializeField, Min(0.1f)] private float audioCooldown = 0.45f;
    [SerializeField, Range(0f, 1f)] private float splashGain = 0.4f;
    [SerializeField, Range(0f, 1f)] private float minSplashStrength = 0.08f;

    private Vector3 _lastPos;
    private float _lastStampTime;
    private float _lastAudioTime;

    public static float DepthGain(float depth, float fadeDepth)
        => Mathf.SmoothStep(1f, 0f, depth / Mathf.Max(0.01f, fadeDepth));

    // Prevents full-volume splash pops when brushing the dry waterline; ramps gently into shallow water.
    public static float ShoreGain(float relativeY, float maxHeight, float fadeDepth)
    {
        if (relativeY > maxHeight) return 0f;
        float depth = -relativeY;
        float entry = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(maxHeight, -0.15f, relativeY));
        return entry * DepthGain(Mathf.Max(0f, depth), fadeDepth);
    }

    private void OnEnable()
    {
        _lastPos = transform.position;
        _lastStampTime = -stampCooldown;
        _lastAudioTime = -audioCooldown;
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
        if (relativeY >= heightAboveSurface || relativeY <= -rippleFadeDepth
            || !map.TryGetWaterSurface(pos.x, pos.z, out float surface)) return;
        _lastStampTime = Time.time;

        float speed = Mathf.Sqrt(speedSqr);
        float t = Mathf.Clamp01(speed / Mathf.Max(referenceSpeed, 0.01f));
        float radius = Mathf.Lerp(baseRadius, maxRadius, t);
        float strength = Mathf.Lerp(0.15f, maxStrength, t) * DepthGain(-relativeY, rippleFadeDepth);
        float audioStrength = Mathf.Lerp(0.15f, maxStrength, t) * ShoreGain(relativeY, splashMaxHeight, splashFadeDepth) * splashGain;

        bool emitAudio = Time.time - _lastAudioTime >= audioCooldown && audioStrength >= minSplashStrength;
        if (emitAudio)
        {
            _lastAudioTime = Time.time;
            system.Stamp(new Vector3(pos.x, surface, pos.z), radius, strength, emitAudio: false);
            system.Stamp(new Vector3(pos.x, surface, pos.z), radius, audioStrength, emitAudio: true);
            return;
        }
        system.Stamp(new Vector3(pos.x, surface, pos.z), radius, strength, emitAudio: false);
    }
}
