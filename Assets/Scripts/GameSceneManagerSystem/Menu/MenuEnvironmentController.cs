using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace TheRavine.Base
{
    /// <summary>
    /// Coordinates the baked distant landscape plate, near-field seasonal visuals, restrained water,
    /// bird flock, sparse seasonal ambient particles, and overscan-clamped subtle camera breathing.
    /// Has zero dependencies on MapGenerator, FirstAct, networking, or gameplay save loading.
    /// </summary>
    public sealed class MenuEnvironmentController : MonoBehaviour
    {
        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int SilhouetteMaskId = Shader.PropertyToID("_SilhouetteMask");
        private static readonly int UseSilhouetteId = Shader.PropertyToID("_UseSilhouetteMask");
        private static readonly int CropScaleOffsetId = Shader.PropertyToID("_CropScaleOffset");
        private static readonly int PlateTintId = Shader.PropertyToID("_PlateTint");
        private static readonly int PlateExposureId = Shader.PropertyToID("_PlateExposure");
        private static readonly int PlateSaturationId = Shader.PropertyToID("_PlateSaturation");
        private static readonly int HorizonYId = Shader.PropertyToID("_HorizonY");
        private static readonly int SkyTopId = Shader.PropertyToID("_SkyColorTop");
        private static readonly int SkyHorizonId = Shader.PropertyToID("_SkyColorHorizon");

        private static readonly int ReflectionTexId = Shader.PropertyToID("_ReflectionTex");
        private static readonly int HasReflectionId = Shader.PropertyToID("_HasReflectionTex");
        private static readonly int ShallowColorId = Shader.PropertyToID("_ShallowColor");
        private static readonly int DeepColorId = Shader.PropertyToID("_DeepColor");
        private static readonly int RippleScaleId = Shader.PropertyToID("_RippleScale");
        private static readonly int ReflectionStrengthId = Shader.PropertyToID("_ReflectionStrength");
        private static readonly int IceAmountId = Shader.PropertyToID("_IceAmount");
        private static readonly int FogMatchColorId = Shader.PropertyToID("_FogMatchColor");
        private static readonly int WindDirId = Shader.PropertyToID("_WindDir");
        private static readonly int MenuTimeId = Shader.PropertyToID("_MenuTime");

        private static readonly int SeasonPrimaryId = Shader.PropertyToID("_SeasonPrimary");
        private static readonly int SeasonSecondaryId = Shader.PropertyToID("_SeasonSecondary");
        private static readonly int LeafDensityId = Shader.PropertyToID("_LeafDensity");
        private static readonly int FrostAmountId = Shader.PropertyToID("_FrostAmount");
        private static readonly int WetnessAmountId = Shader.PropertyToID("_WetnessAmount");
        private static readonly int WindStrengthId = Shader.PropertyToID("_WindStrength");
        private static MenuEnvironmentController activeInstance;

        [Header("Baked Data & Presets")]
        [SerializeField] private MenuBakedLandscapeData bakedData;
        [SerializeField] private MenuSeasonPreset[] seasonPresets = Array.Empty<MenuSeasonPreset>();
        [SerializeField] private MenuSeasonKind fallbackSeason = MenuSeasonKind.Summer;
        [SerializeField] private bool useUiSeasonProvider = true;

        [Header("Scene References")]
        [SerializeField] private Camera targetCamera;
        private Camera viewCamera;
        [SerializeField] private MenuDayCycle dayCycle;
        [SerializeField] private BoidsMenuBackground birds;
        [SerializeField] private MeshRenderer plateRenderer;
        [SerializeField] private MeshRenderer waterRenderer;
        [SerializeField] private Renderer[] seasonalRenderers = Array.Empty<Renderer>();
        [SerializeField] private GameObject[] nearFieldRoots = Array.Empty<GameObject>();
        [SerializeField] private ParticleSystem seasonalParticles;

        [SerializeField] private bool seasonalGrading;
        [SerializeField] private bool alignHorizon = true;
        [SerializeField] private float pitchCorrection;
        private MenuSeasonPlateEntry currentPlate;
        private UniversalAdditionalCameraData cameraData;
        private bool savedPost;
        private Quaternion originalRotation;

        [Header("Motion & Quality")]
        [SerializeField] private bool enableCameraSway = true;
        [SerializeField] private Vector2 swayAmplitudeDeg = new(0.85f, 0.35f);
        [SerializeField, Min(0.01f)] private float swaySpeed = 0.14f;
        [SerializeField] private bool forceLowCost;
        [SerializeField] private bool reducedMotion;

        private MaterialPropertyBlock plateProps;
        private MaterialPropertyBlock waterProps;
        private MaterialPropertyBlock foliageProps;

        private GlobalSettingsController settingsController;
        private MenuSeasonKind activeSeason;
        private MenuSeasonPreset activePreset;
        private MenuQualityTier activeTier;
        private bool activeReducedMotion;
        private bool hasSavedCameraPose;
        private Vector3 baseCameraPos;
        private Quaternion baseCameraRot;
        private float baseCameraFov, originalFov;
        private bool framingApplied;
        private float lastAspect = -1f;
        private float menuTime;
        private bool usingFlattenedStill;

        public static bool IsBakedView(Camera camera) =>
            activeInstance != null && activeInstance.viewCamera == camera && activeInstance.currentPlate != null;

        public MenuSeasonKind ActiveSeason => activeSeason;
        public MenuQualityTier ActiveQualityTier => activeTier;
        public MenuBakedLandscapeData BakedData => bakedData;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatic() => activeInstance = null;

        private void Awake()
        {
            if (activeInstance != null && activeInstance != this)
            {
                Debug.LogWarning("[MenuEnvironmentController] Duplicate MenuEnvironmentRoot detected; destroying extra instance.");
                Destroy(gameObject);
                return;
            }
            activeInstance = this;

            plateProps = new MaterialPropertyBlock();
            waterProps = new MaterialPropertyBlock();
            foliageProps = new MaterialPropertyBlock();

            UpdateViewCamera();
        }

        private void Start()
        {
            if (ServiceLocator.Services.TryGet(out settingsController))
                settingsController.Settings.Changed += OnSettingsChanged;

            RefreshAll();
        }

        private void UpdateViewCamera()
        {
            Camera camera = targetCamera != null ? targetCamera : Camera.main;
            if (camera != null && camera.gameObject.scene != gameObject.scene) camera = null;
            if (ReferenceEquals(camera, viewCamera)) return;
            ReleaseCamera();
            viewCamera = camera;
            hasSavedCameraPose = camera != null;
            lastAspect = -1f;
            if (!hasSavedCameraPose) return;
            baseCameraPos = camera.transform.position;
            originalRotation = baseCameraRot = camera.transform.rotation;
            if (camera.TryGetComponent(out cameraData)) savedPost = cameraData.renderPostProcessing;
            lastAspect = -1f;
            originalFov = baseCameraFov = camera.fieldOfView;
        }

        private void OnSettingsChanged(GlobalSettings _) => RefreshAll();

        public void SetSeasonOverride(MenuSeasonKind season)
        {
            fallbackSeason = season;
            useUiSeasonProvider = false;
            RefreshAll();
        }

        public void RefreshAll()
        {
            GraphicsPreset gfx = GraphicsOptions.Initial;
            bool allowParticles = true;
            if (settingsController != null && settingsController.Settings.CurrentValue != null)
            {
                gfx = (GraphicsPreset)settingsController.Settings.CurrentValue.qualityLevel;
                allowParticles = settingsController.Settings.CurrentValue.enableParticles;
            }

            activeTier = MenuSeasonResolver.ResolveQualityTier(gfx, forceLowCost);
            activeReducedMotion = reducedMotion || activeTier == MenuQualityTier.LowCost;
            activeSeason = MenuSeasonResolver.Resolve(fallbackSeason, useUiSeasonProvider, false, fallbackSeason);
            activePreset = FindPreset(activeSeason);

            currentPlate = bakedData != null ? bakedData.GetPlateEntry(activeSeason) : null;
            ApplyLighting();
            ApplyPlateAndWater(activeTier == MenuQualityTier.LowCost);
            ApplySeasonalFoliage();
            ApplyParticles(allowParticles && !activeReducedMotion);

            if (birds != null)
                birds.ApplySeasonPresentation(activePreset, activeTier == MenuQualityTier.LowCost, activeReducedMotion);

            lastAspect = -1f;
            UpdateCropForCurrentAspect();
        }

        private MenuSeasonPreset FindPreset(MenuSeasonKind season)
        {
            if (seasonPresets != null)
            {
                for (int i = 0; i < seasonPresets.Length; i++)
                    if (seasonPresets[i] != null && seasonPresets[i].season == season)
                        return seasonPresets[i];
            }
            return null;
        }

        private void ApplyLighting()
        {
            if (dayCycle == null) return;

            if (!seasonalGrading && currentPlate != null)
            {
                var lighting = currentPlate.captureFov > 0f ? currentPlate.lighting : bakedData.lighting;
                dayCycle.ApplyFixedLighting(in lighting);
            }
            else if (activePreset != null)
                dayCycle.ApplyFixedLighting(in activePreset.lighting);
            else if (bakedData != null && bakedData.HasValidPlate(activeSeason))
                dayCycle.ApplyFixedLighting(in bakedData.lighting);
        }

        private void ApplyPlateAndWater(bool preferFlattenedStill)
        {
            var entry = currentPlate;
            Texture2D plateTex = entry?.ResolveTexture(preferFlattenedStill);
            usingFlattenedStill = entry != null && entry.UsesFlattenedStill(preferFlattenedStill);

            // Hide near-field 3D props only when using a flattened still that already includes them.
            if (nearFieldRoots != null)
            {
                for (int i = 0; i < nearFieldRoots.Length; i++)
                    if (nearFieldRoots[i] != null)
                        nearFieldRoots[i].SetActive(!usingFlattenedStill);
            }

            if (plateRenderer != null)
            {
                bool hasPlate = plateTex != null;
                plateRenderer.gameObject.SetActive(hasPlate);
                if (hasPlate)
                {
                    plateProps.Clear();
                    plateProps.SetTexture(MainTexId, plateTex);

                    bool useMask = entry.silhouetteMask != null && entry.hasSeparateSky && !usingFlattenedStill;
                    plateProps.SetFloat(UseSilhouetteId, useMask ? 1f : 0f);
                    if (useMask) plateProps.SetTexture(SilhouetteMaskId, entry.silhouetteMask);

                    if (seasonalGrading && activePreset != null)
                    {
                        plateProps.SetColor(PlateTintId, activePreset.plateTint);
                        plateProps.SetFloat(PlateExposureId, activePreset.plateExposure);
                        plateProps.SetFloat(PlateSaturationId, activePreset.plateSaturation);
                        plateProps.SetColor(SkyTopId, activePreset.lighting.skyTintUpward);
                        plateProps.SetColor(SkyHorizonId, activePreset.lighting.skyFogColor);
                    }
                    else
                    {
                        plateProps.SetColor(PlateTintId, Color.white);
                        plateProps.SetFloat(PlateExposureId, 1f);
                        plateProps.SetFloat(PlateSaturationId, 1f);
                    }

                    plateProps.SetFloat(HorizonYId, bakedData != null ? bakedData.projectedHorizonViewportY : 0.5f);
                    plateRenderer.SetPropertyBlock(plateProps);
                }
            }

            if (waterRenderer != null)
            {
                waterRenderer.gameObject.SetActive(!usingFlattenedStill);
                if (!usingFlattenedStill)
                {
                    waterProps.Clear();
                    bool hasRefl = plateTex != null;
                    waterProps.SetFloat(HasReflectionId, hasRefl ? 1f : 0f);
                    if (hasRefl)
                    {
                        waterProps.SetTexture(ReflectionTexId, plateTex);
                        waterProps.SetTexture("_WaterMask", entry.waterMask != null ? entry.waterMask : Texture2D.blackTexture);
                        waterProps.SetColor(PlateTintId, plateProps.GetColor(PlateTintId));
                        waterProps.SetFloat(PlateExposureId, plateProps.GetFloat(PlateExposureId));
                        waterProps.SetFloat(PlateSaturationId, plateProps.GetFloat(PlateSaturationId));
                    }

                    if (activePreset != null)
                    {
                        waterProps.SetColor(ShallowColorId, activePreset.waterShallow);
                        waterProps.SetColor(DeepColorId, activePreset.waterDeep);
                        waterProps.SetFloat(RippleScaleId, activePreset.waterRippleScale);
                        waterProps.SetFloat(ReflectionStrengthId, activePreset.waterReflectionStrength);
                        waterProps.SetFloat(IceAmountId, activePreset.waterIceAmount);
                        waterProps.SetColor(FogMatchColorId, activePreset.lighting.fogColor);
                        waterProps.SetVector(WindDirId, new Vector4(activePreset.windDirection.x, activePreset.windDirection.y, 0f, 0f));
                    }
                    waterRenderer.SetPropertyBlock(waterProps);
                }
            }
        }

        private void ApplySeasonalFoliage()
        {
            if (seasonalRenderers == null || seasonalRenderers.Length == 0) return;

            foliageProps.Clear();
            if (activePreset != null)
            {
                foliageProps.SetColor(SeasonPrimaryId, activePreset.foliagePrimary);
                foliageProps.SetColor(SeasonSecondaryId, activePreset.foliageSecondary);
                foliageProps.SetFloat(LeafDensityId, activePreset.leafDensity);
                foliageProps.SetFloat(FrostAmountId, activePreset.frostAmount);
                foliageProps.SetFloat(WetnessAmountId, activePreset.wetnessAmount);
                foliageProps.SetFloat(WindStrengthId, activeReducedMotion ? 0f : activePreset.windStrength);
                foliageProps.SetVector(WindDirId, new Vector4(activePreset.windDirection.x, activePreset.windDirection.y, 0f, 0f));
            }
            for (int i = 0; i < seasonalRenderers.Length; i++)
                if (seasonalRenderers[i] != null)
                    seasonalRenderers[i].SetPropertyBlock(foliageProps);
        }

        private void ApplyParticles(bool enabledState)
        {
            if (seasonalParticles == null) return;

            bool shouldPlay = enabledState && activePreset != null && activePreset.particleDensity > 0.01f;
            if (!shouldPlay)
            {
                seasonalParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                seasonalParticles.gameObject.SetActive(false);
                return;
            }

            seasonalParticles.gameObject.SetActive(true);
            var main = seasonalParticles.main;
            main.startColor = activePreset.particleColor;
            main.gravityModifier = activePreset.particleFallSpeed * 0.08f;

            var emission = seasonalParticles.emission;
            emission.rateOverTime = Mathf.Lerp(1f, 18f, activePreset.particleDensity);

            if (!seasonalParticles.isPlaying)
                seasonalParticles.Play(true);
        }

        private void Update()
        {
            UpdateViewCamera();

            if (!activeReducedMotion)
                menuTime += Mathf.Min(Time.unscaledDeltaTime, 0.05f);

            UpdateCropForCurrentAspect();
            UpdateNatureTimeProperties();
            UpdateCameraSway();
        }

        private void UpdateCropForCurrentAspect()
        {
            if (viewCamera == null || bakedData == null) return;
            float aspect = viewCamera.aspect;
            bool useFraming = alignHorizon && currentPlate != null && !string.IsNullOrEmpty(currentPlate.quality)
                && currentPlate.framingFov > 0f;
            if (useFraming || framingApplied)
            {
                float fov = useFraming ? currentPlate.framingFov : originalFov;
                if (!Mathf.Approximately(viewCamera.fieldOfView, fov)) viewCamera.fieldOfView = fov;
                framingApplied = useFraming;
            }
            if (Mathf.Approximately(aspect, lastAspect) && Mathf.Approximately(baseCameraFov, viewCamera.fieldOfView)) return;
            baseCameraFov = viewCamera.fieldOfView;
            if (cameraData != null) cameraData.renderPostProcessing = currentPlate == null && savedPost;
            baseCameraRot = originalRotation;
            if (alignHorizon && currentPlate != null)
            {
                float pitch = bakedData.AlignedPitch(currentPlate, baseCameraFov, aspect);
                baseCameraRot = Quaternion.Euler(pitch + pitchCorrection, originalRotation.eulerAngles.y, 0f);
            }
            lastAspect = aspect;

            MenuCropRect crop = bakedData.Crop(currentPlate, baseCameraFov, aspect);
            Vector4 packed = new(crop.Scale.x, crop.Scale.y, crop.Offset.x, crop.Offset.y);
            if (plateRenderer != null && plateRenderer.gameObject.activeSelf)
            {
                plateProps.SetFloat(HorizonYId, bakedData.ScreenHorizon(currentPlate, baseCameraFov, aspect));
                plateProps.SetVector(CropScaleOffsetId, packed);
#if UNITY_EDITOR
                if (inspectRaw)
                {
                    rawProps ??= new MaterialPropertyBlock();
                    plateRenderer.GetPropertyBlock(rawProps);
                    rawProps.SetVector(CropScaleOffsetId, packed);
                    plateRenderer.SetPropertyBlock(rawProps);
                }
                else
#endif
                plateRenderer.SetPropertyBlock(plateProps);
            }
            if (waterRenderer != null && waterRenderer.gameObject.activeSelf)
            {
                waterProps.SetVector(CropScaleOffsetId, packed);
                waterRenderer.SetPropertyBlock(waterProps);
            }
        }

        private void UpdateNatureTimeProperties()
        {
            if (activeReducedMotion) return;

            if (waterRenderer != null && waterRenderer.gameObject.activeSelf)
            {
                waterProps.SetFloat(MenuTimeId, menuTime);
                waterRenderer.SetPropertyBlock(waterProps);
            }
            if (seasonalRenderers != null && seasonalRenderers.Length > 0)
            {
                foliageProps.SetFloat(MenuTimeId, menuTime);
                for (int i = 0; i < seasonalRenderers.Length; i++)
                    if (seasonalRenderers[i] != null)
                        seasonalRenderers[i].SetPropertyBlock(foliageProps);
            }
        }

#if UNITY_EDITOR
        private MaterialPropertyBlock rawProps;
        private bool inspectRaw;
        public bool InspectRaw
        {
            get => inspectRaw;
            set { inspectRaw = value; lastAspect = -1f; }
        }
#endif
        private void UpdateCameraSway()
        {
            if (!hasSavedCameraPose || viewCamera == null) return;
#if UNITY_EDITOR
            if (inspectRaw) { RestoreCameraPose(); return; }
#endif
            if (!enableCameraSway || activeReducedMotion || usingFlattenedStill || bakedData == null)
            {
                RestoreCameraPose();
                return;
            }

            Vector2 requested = new(
                Mathf.Sin(menuTime * swaySpeed) * swayAmplitudeDeg.x,
                Mathf.Sin(menuTime * swaySpeed * 0.67f + 0.8f) * swayAmplitudeDeg.y);

            Vector2 clamped = MenuProjectionMath.ClampSway(
                requested,
                baseCameraFov,
                viewCamera.aspect,
                currentPlate != null && currentPlate.captureFov > 0f ? currentPlate.captureFov : bakedData.captureVerticalFov,
                currentPlate != null && currentPlate.captureFov > 0f ? currentPlate.aspect : bakedData.captureAspect,
                0.015f);

            Quaternion swayRot = baseCameraRot * Quaternion.Euler(clamped.y, clamped.x, 0f);
            viewCamera.transform.SetPositionAndRotation(baseCameraPos, swayRot);
        }

        private void RestoreCameraPose()
        {
            if (hasSavedCameraPose && viewCamera != null)
                viewCamera.transform.SetPositionAndRotation(baseCameraPos, baseCameraRot);
        }

        private void ReleaseCamera()
        {
            if (framingApplied && viewCamera != null) viewCamera.fieldOfView = originalFov;
            framingApplied = false;
            baseCameraRot = originalRotation;
            RestoreCameraPose();
            if (cameraData != null) cameraData.renderPostProcessing = savedPost;
            cameraData = null;
        }

        private void OnDestroy()
        {
            if (activeInstance == this) activeInstance = null;

            if (settingsController != null)
            {
                settingsController.Settings.Changed -= OnSettingsChanged;
                settingsController = null;
            }

            ReleaseCamera();
        }
    }
}
