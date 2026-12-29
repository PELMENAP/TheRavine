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

        private static readonly int nightBlendId = Shader.PropertyToID("_NightBlend");
        private static readonly int MoonDirectionId = Shader.PropertyToID("_MoonDirection");
        private static readonly int SunDirectionId = Shader.PropertyToID("_SunDirection");
        private const float RotationSpeedX = 360f;

        private readonly ObservableValue<bool> isDay = new(false);
        private readonly ObservableValue<float> normalizedTime = new(0f);

        private Light sun;
        private float currentTime;
        private Material runtimeSkybox;
        private float nextEnvironmentUpdate;

        private void Awake()
        {
            sun = GetComponent<Light>();
            currentTime = initialTime;

            if (skyboxMaterial == null && RenderSettings.skybox != null)
                skyboxMaterial = RenderSettings.skybox;

            if (skyboxMaterial != null)
            {
                runtimeSkybox = new Material(skyboxMaterial);
                RenderSettings.skybox = runtimeSkybox;
            }

            ApplyVisuals(currentTime);
        }

        private void Update()
        {
            if (dayDurationSeconds <= 0f) return;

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

            if (GraphicsDeviceAvailability.HasDevice) Shader.SetGlobalVector(SunDirectionId, Vector4.zero);
            if (runtimeSkybox != null)
                Destroy(runtimeSkybox);
        }
    }
}