using UnityEngine;

namespace TheRavine.Base
{
    [RequireComponent(typeof(Light))]
    public class MenuDayCycle : MonoBehaviour
    {
        public IReadOnlyValue<bool> IsDay => isDay;
        public IReadOnlyValue<float> NormalizedTime => normalizedTime;

        [Header("Cycle Settings")]
        [Tooltip("Длительность полного цикла (суток) в реальных секундах")]
        [SerializeField] private float dayDurationSeconds = 120f;
        [Range(0f, 1f)]
        [SerializeField] private float initialTime = 0.6f;
        [SerializeField] private bool useUnscaledTime = true;

        [Header("Lighting & Skybox")]
        [SerializeField] private Gradient sunGradient;
        [SerializeField] private AnimationCurve intensityCurve;
        [SerializeField] private AnimationCurve nightBlendCurve;
        [SerializeField] private Transform secondSun;
        [SerializeField] private Material skyboxMaterial;
        [SerializeField, Min(0.1f)] private float environmentUpdateInterval = 1.5f;

        [Header("Art-Directed Baked Mode (Menu-Only)")]
        [Tooltip("When enabled, locks lighting to the baked Menu landscape preset and stops continuous DynamicGI updates.")]
        [SerializeField] private bool fixedArtDirectedMode;
        [SerializeField] private bool restoreGlobalLightingOnDestroy = true;

        private static readonly int nightBlendId = Shader.PropertyToID("_NightBlend");
        private static readonly int MoonDirectionId = Shader.PropertyToID("_MoonDirection");
        private static readonly int SunDirectionId = Shader.PropertyToID("_SunDirection");
        private static readonly int SunLightColorId = Shader.PropertyToID("_SunLightColor");
        private static readonly int SkyExposureId = Shader.PropertyToID("_Exposure");
        private static readonly int SkyTintId = Shader.PropertyToID("_SkyTint");
        private static readonly int SkyTintUpwardId = Shader.PropertyToID("_SkyTintUpward");
        private static readonly int SkyFogColorId = Shader.PropertyToID("_FogColor");
        private const float RotationSpeedX = 360f;

        private readonly ObservableValue<bool> isDay = new(false);
        private readonly ObservableValue<float> normalizedTime = new(0f);

        private Light sun;
        private float currentTime;
        private Material runtimeSkybox;
        private float nextEnvironmentUpdate;

        private Material prevSkybox;
        private bool prevFog;
        private Color prevFogColor;
        private float prevFogDensity;
        private Color prevAmbientSky;
        private Color prevAmbientEquator;
        private Color prevAmbientGround;
        private UnityEngine.Rendering.AmbientMode prevAmbientMode;
        private Vector4 prevSunDirection, prevSunColor;
        private bool capturedGlobals;

        public bool IsFixedArtDirected => fixedArtDirectedMode;

        private void Awake()
        {
            sun = GetComponent<Light>();
            currentTime = initialTime;

            CaptureGlobalLighting();

            if (skyboxMaterial == null && RenderSettings.skybox != null)
                skyboxMaterial = RenderSettings.skybox;

            if (skyboxMaterial != null)
            {
                runtimeSkybox = new Material(skyboxMaterial);
                RenderSettings.skybox = runtimeSkybox;
            }

            if (!fixedArtDirectedMode)
                ApplyVisuals(currentTime);
        }

        private void CaptureGlobalLighting()
        {
            if (capturedGlobals) return;
            capturedGlobals = true;
            prevSunDirection = Shader.GetGlobalVector(SunDirectionId);
            prevSunColor = Shader.GetGlobalVector(SunLightColorId);
            prevSkybox = RenderSettings.skybox;
            prevFog = RenderSettings.fog;
            prevFogColor = RenderSettings.fogColor;
            prevFogDensity = RenderSettings.fogDensity;
            prevAmbientMode = RenderSettings.ambientMode;
            prevAmbientSky = RenderSettings.ambientSkyColor;
            prevAmbientEquator = RenderSettings.ambientEquatorColor;
            prevAmbientGround = RenderSettings.ambientGroundColor;
        }

        /// <summary>
        /// Locks the Menu sun, fog, ambient, and skybox to a coherent art-directed snapshot matching the baked plate.
        /// Never touches SimulationClock or gameplay state.
        /// </summary>
        public void ApplyFixedLighting(in MenuSeasonLighting lighting)
        {
            if (sun == null) sun = GetComponent<Light>();
            CaptureGlobalLighting();
            fixedArtDirectedMode = true;

            transform.localRotation = Quaternion.Euler(lighting.sunEuler);
            if (secondSun != null)
                secondSun.localRotation = Quaternion.Euler(lighting.sunEuler.x - 180f, lighting.sunEuler.y, 0f);

            if (sun != null)
            {
                sun.color = lighting.sunColor;
                sun.intensity = lighting.sunIntensity;
            }

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = lighting.ambientSky;
            RenderSettings.ambientEquatorColor = lighting.ambientEquator;
            RenderSettings.ambientGroundColor = lighting.ambientGround;
            RenderSettings.fog = lighting.fogEnabled;
            RenderSettings.fogColor = lighting.fogColor;
            RenderSettings.fogDensity = lighting.fogDensity;

            Vector3 sunDir = sun != null ? -sun.transform.forward : -transform.forward;
            Vector3 moonDir = secondSun != null ? -secondSun.forward : -sunDir;
            if (runtimeSkybox != null)
            {
                if (runtimeSkybox.HasProperty(nightBlendId)) runtimeSkybox.SetFloat(nightBlendId, lighting.nightBlend);
                if (runtimeSkybox.HasProperty(MoonDirectionId)) runtimeSkybox.SetVector(MoonDirectionId, new Vector4(moonDir.x, moonDir.y, moonDir.z, 0f));
                if (runtimeSkybox.HasProperty(SkyExposureId)) runtimeSkybox.SetFloat(SkyExposureId, lighting.skyExposure);
                if (runtimeSkybox.HasProperty(SkyTintId)) runtimeSkybox.SetColor(SkyTintId, lighting.skyTint);
                if (runtimeSkybox.HasProperty(SkyTintUpwardId)) runtimeSkybox.SetColor(SkyTintUpwardId, lighting.skyTintUpward);
                if (runtimeSkybox.HasProperty(SkyFogColorId)) runtimeSkybox.SetColor(SkyFogColorId, lighting.skyFogColor);
            }
            Shader.SetGlobalVector(SunDirectionId, new Vector4(sunDir.x, sunDir.y, sunDir.z, 1f));
            if (sun != null)
            {
                Color sunLinear = sun.color.linear;
                Shader.SetGlobalVector(SunLightColorId, new Vector4(sunLinear.r, sunLinear.g, sunLinear.b, 1f));
            }
            isDay.Value = lighting.nightBlend < 0.5f;
        }

        public void SetDynamicCycleEnabled(bool enabled)
        {
            fixedArtDirectedMode = !enabled;
            if (enabled) ApplyVisuals(currentTime);
        }

        private void Update()
        {
            if (fixedArtDirectedMode || dayDurationSeconds <= 0f) return;

            float dt = useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;
            currentTime = Mathf.Repeat(currentTime + (dt / dayDurationSeconds), 1f);

            normalizedTime.Value = currentTime;

            bool nowDay = DayConstants.IsDay(currentTime);
            if (isDay.Value != nowDay)
                isDay.Value = nowDay;

            ApplyVisuals(currentTime);
        }

        private void ApplyVisuals(float t)
        {
            float xAngle = t * RotationSpeedX;
            transform.localRotation = Quaternion.Euler(xAngle, 0f, 0f);

            if (secondSun != null)
                secondSun.localRotation = Quaternion.Euler(xAngle - 180f, 0f, 0f);

            if (sun != null)
            {
                sun.color = sunGradient.Evaluate(t);
                sun.intensity = intensityCurve.Evaluate(t);
            }

            Vector3 sunDir = sun != null ? -sun.transform.forward : -transform.forward;
            Vector3 moonDir = secondSun != null ? -secondSun.forward : -sunDir;
            if (runtimeSkybox != null)
            {
                runtimeSkybox.SetFloat(nightBlendId, nightBlendCurve.Evaluate(t));
                runtimeSkybox.SetVector(MoonDirectionId, new Vector4(moonDir.x, moonDir.y, moonDir.z, 0f));
            }
            Shader.SetGlobalVector(SunDirectionId, new Vector4(sunDir.x, sunDir.y, sunDir.z, 1f));
            if (sun != null)
            {
                Color sunLinear = sun.color.linear;
                Shader.SetGlobalVector(SunLightColorId, new Vector4(sunLinear.r, sunLinear.g, sunLinear.b, 1f));
            }

            if (Time.unscaledTime >= nextEnvironmentUpdate)
            {
                nextEnvironmentUpdate = Time.unscaledTime + environmentUpdateInterval;
                DynamicGI.UpdateEnvironment();
            }
        }

        private void OnDestroy()
        {
            isDay?.Dispose();
            normalizedTime?.Dispose();

            if (capturedGlobals && GraphicsDeviceAvailability.HasDevice)
            {
                Shader.SetGlobalVector(SunDirectionId, prevSunDirection);
                Shader.SetGlobalVector(SunLightColorId, prevSunColor);
            }
            if (restoreGlobalLightingOnDestroy && capturedGlobals)
            {
                RenderSettings.fog = prevFog;
                RenderSettings.fogColor = prevFogColor;
                RenderSettings.fogDensity = prevFogDensity;
                RenderSettings.ambientMode = prevAmbientMode;
                RenderSettings.ambientSkyColor = prevAmbientSky;
                RenderSettings.ambientEquatorColor = prevAmbientEquator;
                RenderSettings.ambientGroundColor = prevAmbientGround;
                if (RenderSettings.skybox == runtimeSkybox)
                    RenderSettings.skybox = prevSkybox;
            }
            if (runtimeSkybox != null)
                Destroy(runtimeSkybox);
        }
    }
}