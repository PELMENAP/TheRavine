using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheRavine.Base
{
    [RequireComponent(typeof(Light))]
    public class DayCycle : NetworkBehaviour, ISetAble
    {
        public IReadOnlyValue<bool> IsDay => isDay;
        public IReadOnlyValue<float> NormalizedTime => normalizedTime;

        [SerializeField] private float speed = 1f;
        [SerializeField] private Gradient sunGradient;
        [SerializeField] private AnimationCurve intensityCurve;
        [SerializeField] private AnimationCurve nightBlendCurve;
        [SerializeField] private Transform secondSun;
        [SerializeField] private Material skyboxMaterial;
        [SerializeField, Range(0f, 1f)] private float cloudDim = 0.6f;
        [Tooltip("Ambient light of the sky in the shadows, in gamma space: 0.6 is about a third of the sky. Zero leaves them black.")]
        [SerializeField, Range(0f, 1.5f)] private float skyAmbient = 0.6f;
        private static readonly int WorldNightBlendId = Shader.PropertyToID("_WorldNightBlend");
        private static readonly int nightBlendId = Shader.PropertyToID("_NightBlend");
        private static readonly int MoonDirectionId = Shader.PropertyToID("_MoonDirection");
        private static readonly int SunDirectionId = Shader.PropertyToID("_SunDirection");
        private static readonly int SunLightColorId = Shader.PropertyToID("_SunLightColor");
        private static readonly int LightningFlashId = Shader.PropertyToID("_LightningFlash");
        private const float FlashCutoff = 0.01f;
        [SerializeField] private int awakeDelay = 1000;
        [SerializeField, Min(0.1f)] private float environmentUpdateInterval = 1.5f;
        private float nextEnvironmentUpdate;
        private readonly float rotationSpeedX = 360f;

        private readonly NetworkVariable<float> serverTime = new(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly ObservableValue<bool> isDay = new(false);
        private readonly ObservableValue<float> normalizedTime = new(0f);

        private Light sun, oppositeLight;
        private float oppositeIntensity;
        private CancellationTokenSource cts;
        private float localTime;
        private bool wasDay;
        private bool disposed;
        public UniTask SetUpAsync(CancellationToken token)
        {
            ServiceLocator.Register(this);
            sun = GetComponent<Light>();
            WorldDayPhase.Sun = sun;
            if (secondSun != null && secondSun.TryGetComponent(out Light other) && other.type == LightType.Directional)
            {
                oppositeLight = other;
                oppositeIntensity = other.intensity;
            }
            PublishRate();
            cts = CancellationTokenSource.CreateLinkedTokenSource(token);

            if (IsServer)
                ServerLoop(cts.Token).Forget();

            ClientLoop(cts.Token).Forget();
            return UniTask.CompletedTask;
        }

        public bool SetPhase(float phase)
        {
            if (disposed || !IsSpawned || !IsServer || !float.IsFinite(phase)) return false;
            serverTime.Value = Mathf.Repeat(phase, 1f);
            return true;
        }

        public void BreakUp()
        {
            OnDisable();
        }

        private void OnDisable()
        {
            if (disposed) return;
            disposed = true;
            WorldDayPhase.Clear();
            if (GraphicsDeviceAvailability.HasDevice)
            {
                Shader.SetGlobalFloat(WorldNightBlendId, 0f);
                Shader.SetGlobalVector(SunDirectionId, Vector4.zero);
                Shader.SetGlobalVector(SunLightColorId, Vector4.zero);
            }

            serverTime?.Dispose();
            isDay?.Dispose();
            normalizedTime?.Dispose();
            cts?.Cancel();
            cts?.Dispose();
            cts = null;
        }

        private async UniTaskVoid ServerLoop(CancellationToken token)
        {
            try
            {
                await UniTask.Delay(awakeDelay, cancellationToken: token);
                double seen = SimulationClock.TimeD;
                bool simulated = false;
                while (!token.IsCancellationRequested)
                {
                    // Menu and standalone scenes may not run EntityManager, the only caller of SimulationClock.Advance.
                    double now = SimulationClock.TimeD;
                    if (now > 0d || SimulationClock.DeltaTime > 0f) simulated = true;
                    else if (now == 0d) simulated = false;
                    float dt = simulated ? Mathf.Max((float)(now - seen), 0f) : Time.deltaTime;
                    seen = now;

                    float t = DayConstants.NextPhase(serverTime.Value, dt, speed);
                    serverTime.Value = t;

                    bool nowDay = DayConstants.IsDay(t);
                    if (wasDay != nowDay)
                        wasDay = nowDay;

                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                }
            }
            catch (OperationCanceledException) { }
        }

        private async UniTaskVoid ClientLoop(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    float dt = Time.deltaTime;
                    float diff = serverTime.Value - localTime;

                    if (diff > 0.5f) diff -= 1f;
                    if (diff < -0.5f) diff += 1f;

                    localTime = Mathf.Repeat(localTime + diff * Mathf.Min(dt * 5f, 1f), 1f);
                    normalizedTime.Value = localTime;
                    WorldDayPhase.Value = localTime;
                    PublishRate();

                    bool nowDay = DayConstants.IsDay(localTime);
                    isDay.Value = nowDay;

                    if (GraphicsDeviceAvailability.HasDevice) ApplyVisuals(localTime);

                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                }
            }
            catch (OperationCanceledException) { }
        }

#if UNITY_EDITOR
        // Offline experiments have no server time, sun rendering or client interpolation.
        public void AdvanceExperiment(float dt)
        {
            PublishRate();
            localTime = DayConstants.NextPhase(localTime, dt, speed);
            normalizedTime.Value = WorldDayPhase.Value = localTime;
            isDay.Value = DayConstants.IsDay(localTime);
        }
#endif

        private void PublishRate() => WorldDayPhase.Rate = Mathf.Max(speed, 0f) / DayConstants.TimeScale;

        private void ApplyVisuals(float t)
        {
#if UNITY_EDITOR
            if (SkyCover.CaptureCamera != null) return;
#endif
            float xAngle = t * rotationSpeedX;
            transform.localRotation = Quaternion.Euler(xAngle, 0, 0);
            if (secondSun != null) secondSun.localRotation = Quaternion.Euler(xAngle - 180f, 0, 0);
            if (oppositeLight != null)
                oppositeLight.intensity = oppositeIntensity * DayConstants.HorizonGain(-oppositeLight.transform.forward.y);

            sun.color = sunGradient.Evaluate(t);
            sun.intensity = Mathf.Max(0f, intensityCurve.Evaluate(t) * (1f - SkyCover.Value * cloudDim))
                * DayConstants.HorizonGain(-sun.transform.forward.y);

            float nightBlend = nightBlendCurve.Evaluate(t);
            Vector3 sunDir = -sun.transform.forward;
            Vector3 moonDir = secondSun != null ? -secondSun.forward : -sunDir;
            skyboxMaterial.SetFloat(nightBlendId, nightBlend);
            skyboxMaterial.SetVector(MoonDirectionId, new Vector4(moonDir.x, moonDir.y, moonDir.z, 0f));
            Shader.SetGlobalVector(SunDirectionId, new Vector4(sunDir.x, sunDir.y, sunDir.z, 1f));
            Color sunLinear = sun.color.linear;
            Shader.SetGlobalVector(SunLightColorId, new Vector4(sunLinear.r, sunLinear.g, sunLinear.b, 1f));
            Shader.SetGlobalFloat(WorldNightBlendId, nightBlend);

            // A flash caught by the update would light every shadow until the next one.
            if (Time.unscaledTime >= nextEnvironmentUpdate && Shader.GetGlobalFloat(LightningFlashId) < FlashCutoff)
            {
                nextEnvironmentUpdate = Time.unscaledTime + environmentUpdateInterval;
                if (RenderSettings.ambientMode == AmbientMode.Skybox) RenderSettings.ambientIntensity = skyAmbient;
                SkyGlobals.Publish(skyboxMaterial);
                DynamicGI.UpdateEnvironment();
            }
        }
    }

    public static class DayConstants
    {
        public const float TimeScale = 600f;
        // The sun of DayCycle rises at phase 0, stands highest at 0.25 and sets at 0.5.
        public const float DayStart = 0f;
        public const float DayEnd = 0.5f;

        public static float HorizonGain(float elevation) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.05f, elevation));

        public static bool IsDay(float phase) => phase >= DayStart && phase <= DayEnd;

        public static float NextPhase(float phase, float dt, float speed)
            => Mathf.Repeat(phase + dt / TimeScale * speed, 1f);
    }
}