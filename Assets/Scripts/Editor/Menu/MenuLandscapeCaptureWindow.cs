#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using TheRavine.Base;
using TheRavine.Generator;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace TheRavine.MenuEditor
{
    /// <summary>
    /// Isolated URP landscape capture workflow for the Menu backdrop.
    /// Captures distant terrain, islands, and far forests from a prepared disposable world session
    /// without mutating gameplay state or leaking editor dependencies into player builds.
    /// </summary>
    public sealed class MenuLandscapeCaptureWindow : EditorWindow
    {
        public const string BakedDataAssetPath = "Assets/Sprites/Textures/Menu/MenuBakedLandscapeData.asset";
        public const string BakedTexturesFolder = "Assets/Sprites/Textures/Menu";

        [SerializeField] private MenuSeasonKind targetSeason = MenuSeasonKind.Summer;
        [SerializeField] private int masterWidth = 3840;
        [SerializeField] private int masterHeight = 2160;
        [SerializeField, Range(0f, 0.5f)] private float overscanFraction = 0.18f;
        [SerializeField, Range(25f, 85f)] private float baseVerticalFov = 50f;
        [SerializeField] private float farClip = 2000f;
        [SerializeField] private bool saveLinearHdrExr;
        [SerializeField] private bool captureWaterReflection = true;
        [SerializeField] private bool captureSilhouetteMask;
        [SerializeField] private bool captureLowCostStill;
        [SerializeField, Range(1, 30)] private int settleFrames = 6;
        [SerializeField, Range(5f, 120f)] private float timeoutSeconds = 30f;

        private Vector2 scroll;
        private string lastReport = "Ready. Open a disposable world session in Play Mode, frame the lakeshore/ridge, then capture.";
        private MessageType lastReportType = MessageType.Info;

        [MenuItem("Tools/Ravine/Menu/Landscape Capture")]
        public static void Open() => GetWindow<MenuLandscapeCaptureWindow>("Menu Landscape Capture");

        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("The Ravine — Real World Landscape Capture", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(lastReport, lastReportType);

            EditorGUILayout.Space(6);
            targetSeason = (MenuSeasonKind)EditorGUILayout.EnumPopup("Target Season Slot", targetSeason);
            masterWidth = Mathf.Clamp(EditorGUILayout.IntField("Master Width", masterWidth), 640, 7680);
            masterHeight = Mathf.Clamp(EditorGUILayout.IntField("Master Height", masterHeight), 360, 4320);
            baseVerticalFov = EditorGUILayout.Slider("Base Vertical FOV", baseVerticalFov, 25f, 85f);
            overscanFraction = EditorGUILayout.Slider("Overscan Fraction", overscanFraction, 0f, 0.5f);
            farClip = Mathf.Max(200f, EditorGUILayout.FloatField("Capture Far Clip", farClip));

            float captureAspect = masterWidth / (float)Mathf.Max(masterHeight, 1);
            float minFovFor21x9 = MenuProjectionMath.MinimumCaptureFovForWidestAspect(baseVerticalFov, 21f / 9f, captureAspect, 0.04f);
            float expandedFov = Mathf.Max(MenuProjectionMath.OverscannedVerticalFov(baseVerticalFov, overscanFraction), minFovFor21x9);
            EditorGUILayout.LabelField("Computed Capture Vertical FOV", $"{expandedFov:F2}° (covers 4:3 → 21:9 + overscan)");

            EditorGUILayout.Space(4);
            saveLinearHdrExr = EditorGUILayout.Toggle("Save Linear HDR (.exr)", saveLinearHdrExr);
            captureWaterReflection = EditorGUILayout.Toggle("Capture Mirrored Water Plate", captureWaterReflection);
            captureSilhouetteMask = EditorGUILayout.Toggle("Capture Silhouette Mask", captureSilhouetteMask);
            captureLowCostStill = EditorGUILayout.Toggle("Capture Low-Cost Flattened Still", captureLowCostStill);
            settleFrames = EditorGUILayout.IntSlider("Settle Frames", settleFrames, 1, 30);
            timeoutSeconds = EditorGUILayout.Slider("Timeout (s)", timeoutSeconds, 5f, 120f);

            EditorGUILayout.Space(10);
            if (GUILayout.Button("1. Validate Source Camera & Renderer Features", GUILayout.Height(28)))
                RunValidation();

            if (GUILayout.Button("2. Capture Far Plate (Bake Assets)", GUILayout.Height(34)))
                ExecuteCapture(expandedFov, captureAspect);

            if (GUILayout.Button("3. Compare Baked Metadata vs Active Camera", GUILayout.Height(26)))
                CompareAgainstActiveCamera();

            EditorGUILayout.EndScrollView();
        }

        private void RunValidation()
        {
            var issues = new List<string>();
            Camera src = ResolveSourceCamera();
            if (src == null)
                issues.Add("No active source camera found (Camera.main or SceneView camera).");

            var docs = FindObjectsByType<UIDocument>();
            if (docs.Length > 0)
                issues.Add($"{docs.Length} UIDocument(s) present — they will be temporarily hidden during capture.");

            var map = FindAnyObjectByType<MapGenerator>();
            if (map == null)
                issues.Add("No MapGenerator in active scene. Enter a prepared disposable world session to capture real chunks.");
            else if (map.LoadedChunkCount == 0 || map.TerrainBuiltBlocks == 0)
                issues.Add($"MapGenerator has {map.LoadedChunkCount} chunks / {map.TerrainBuiltBlocks} built terrain blocks — wait for streaming to settle.");

            InspectRendererFeatures(issues, out _);

            if (issues.Count == 0)
                SetReport("Validation passed with no warnings.", MessageType.Info);
            else
                SetReport(string.Join("\n• ", new[] { "Validation findings:" }.Combine(issues)), MessageType.Warning);
        }

        private void ExecuteCapture(float captureFov, float captureAspect)
        {
            Camera sourceCam = ResolveSourceCamera();
            if (sourceCam == null)
            {
                SetReport("Capture aborted: no active source camera found.", MessageType.Error);
                return;
            }

            if (!Directory.Exists(BakedTexturesFolder))
                Directory.CreateDirectory(BakedTexturesFolder);

            var warnings = new List<string>();
            InspectRendererFeatures(warnings, out var disabledFeatures);

            var map = FindAnyObjectByType<MapGenerator>();
            if (map != null && map.TerrainBuiltBlocks == 0)
                warnings.Add("MapGenerator had 0 built terrain blocks at capture time — verify terrain chunks finished streaming.");

            // Remember global and scene visibility state so finally ALWAYS restores everything.
            var hiddenDocs = new List<(UIDocument doc, bool prevEnabled)>();
            var hiddenGo = new List<(GameObject go, bool prevActive)>();
            var prevActiveRt = RenderTexture.active;
            RenderTexture mainRt = null;
            RenderTexture reflRt = null;
            RenderTexture maskRt = null;
            GameObject camGo = null;
            Camera capCam = null;
            Action savedCameraState = null;

            try
            {
                // 1. Temporarily hide UI documents, overlays, boids, and particle systems.
                foreach (var doc in FindObjectsByType<UIDocument>())
                {
                    if (doc != null && doc.enabled)
                    {
                        hiddenDocs.Add((doc, true));
                        doc.enabled = false;
                    }
                }
                foreach (var boid in FindObjectsByType<BoidsMenuBackground>())
                {
                    if (boid != null && boid.gameObject.activeSelf)
                    {
                        hiddenGo.Add((boid.gameObject, true));
                        boid.gameObject.SetActive(false);
                    }
                }

                // 2. Temporarily disable incompatible fullscreen renderer features if present.
                foreach (var feat in disabledFeatures)
                    feat.SetActive(false);

                // 3. Render through sourceCam directly (NOT a detached temp camera) so procedural draws bound
                // to Camera.main — notably RavineBackdrop (mountains/ridges), WeatherView, and TornadoView —
                // actually render into the baked plate. Restore every property in finally.
                capCam = sourceCam;
                Vector3 prevPos = capCam.transform.position;
                Quaternion prevRot = capCam.transform.rotation;
                float prevFov = capCam.fieldOfView;
                float prevAspect = capCam.aspect;
                float prevFar = capCam.farClipPlane;
                float prevNear = capCam.nearClipPlane;
                bool prevAllowHdr = capCam.allowHDR;
                bool prevAllowMsaa = capCam.allowMSAA;
                CameraClearFlags prevClear = capCam.clearFlags;
                Color prevBg = capCam.backgroundColor;
                bool prevEnabled = capCam.enabled;
                RenderTexture prevTargetTex = capCam.targetTexture;
                bool prevResetAspect = true;

                var urpData = capCam.GetUniversalAdditionalCameraData();
                bool prevPost = urpData.renderPostProcessing;
                CameraOverrideOption prevColorOpt = urpData.requiresColorOption;
                CameraOverrideOption prevDepthOpt = urpData.requiresDepthOption;

                savedCameraState = () =>
                {
                    if (capCam == null) return;
                    capCam.transform.SetPositionAndRotation(prevPos, prevRot);
                    capCam.fieldOfView = prevFov;
                    if (prevResetAspect) capCam.ResetAspect();
                    else capCam.aspect = prevAspect;
                    capCam.farClipPlane = prevFar;
                    capCam.nearClipPlane = prevNear;
                    capCam.allowHDR = prevAllowHdr;
                    capCam.allowMSAA = prevAllowMsaa;
                    capCam.clearFlags = prevClear;
                    capCam.backgroundColor = prevBg;
                    capCam.targetTexture = prevTargetTex;
                    capCam.enabled = prevEnabled;
                    if (urpData != null)
                    {
                        urpData.renderPostProcessing = prevPost;
                        urpData.requiresColorOption = prevColorOpt;
                        urpData.requiresDepthOption = prevDepthOpt;
                    }
                };

                capCam.fieldOfView = captureFov;
                capCam.aspect = captureAspect;
                capCam.farClipPlane = Mathf.Max(farClip, prevFar);
                capCam.allowHDR = true;
                capCam.allowMSAA = false;
                urpData.renderPostProcessing = !saveLinearHdrExr;
                urpData.requiresColorOption = CameraOverrideOption.Off;
                urpData.requiresDepthOption = CameraOverrideOption.Off;

                float waterHeight = map != null && map.WaterLevel > -10000f ? map.WaterLevel : 0f;

                // 4. Render main overscanned far plate.
                var rtFormat = saveLinearHdrExr ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32;
                mainRt = new RenderTexture(masterWidth, masterHeight, 24, rtFormat, saveLinearHdrExr ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB)
                {
                    name = "MenuFarPlateRT",
                    antiAliasing = 1
                };
                mainRt.Create();

                RenderCameraIsolated(capCam, mainRt, warnings);
                string platePath = saveLinearHdrExr
                    ? $"{BakedTexturesFolder}/MenuFarPlate_{targetSeason}.exr"
                    : $"{BakedTexturesFolder}/MenuFarPlate_{targetSeason}.png";
                PersistRenderTexture(mainRt, platePath, saveLinearHdrExr, true, warnings);

                // 5. Optional mirrored water reflection plate (zero live second camera at runtime!).
                string reflPath = null;
                if (captureWaterReflection)
                {
                    int rw = Mathf.Max(512, masterWidth / 2);
                    int rh = Mathf.Max(288, masterHeight / 2);
                    reflRt = new RenderTexture(rw, rh, 24, rtFormat, saveLinearHdrExr ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB)
                    {
                        name = "MenuWaterReflRT",
                        antiAliasing = 1
                    };
                    reflRt.Create();
                    MenuProjectionMath.ComputeMirroredPose(prevPos, prevRot, waterHeight, out Vector3 mPos, out Quaternion mRot);
                    capCam.transform.SetPositionAndRotation(mPos, mRot);
                    RenderCameraIsolated(capCam, reflRt, warnings);
                    reflPath = saveLinearHdrExr
                        ? $"{BakedTexturesFolder}/MenuWaterRefl_{targetSeason}.exr"
                        : $"{BakedTexturesFolder}/MenuWaterRefl_{targetSeason}.png";
                    PersistRenderTexture(reflRt, reflPath, saveLinearHdrExr, false, warnings);
                    capCam.transform.SetPositionAndRotation(prevPos, prevRot);
                }

                // 6. Optional silhouette mask (depth-thresholded alpha for separate live/procedural sky).
                string maskPath = null;
                if (captureSilhouetteMask)
                {
                    maskRt = new RenderTexture(masterWidth / 2, masterHeight / 2, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                    maskRt.Create();
                    capCam.clearFlags = CameraClearFlags.SolidColor;
                    capCam.backgroundColor = Color.clear;
                    RenderCameraIsolated(capCam, maskRt, warnings);
                    maskPath = $"{BakedTexturesFolder}/MenuSilhouetteMask_{targetSeason}.png";
                    PersistRenderTexture(maskRt, maskPath, false, false, warnings, isMask: true);
                }

                // 7. Persist metadata asset (exact view-projection, crop, origin, lighting, fog).
                SaveMetadataAsset(sourceCam, capCam, map, waterHeight, captureFov, captureAspect, platePath, reflPath, maskPath, warnings);

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                SetReport($"Capture complete for {targetSeason} → {platePath}\nMetadata saved to {BakedDataAssetPath}" +
                          (warnings.Count > 0 ? "\nWarnings:\n• " + string.Join("\n• ", warnings) : ""),
                          warnings.Count > 0 ? MessageType.Warning : MessageType.Info);
            }
            catch (Exception ex)
            {
                SetReport($"Capture failed (all scene state restored): {ex.Message}", MessageType.Error);
                Debug.LogException(ex);
            }
            finally
            {
                savedCameraState?.Invoke();
                RenderTexture.active = prevActiveRt;
                foreach (var feat in disabledFeatures)
                    if (feat != null) feat.SetActive(true);
                foreach (var (doc, prev) in hiddenDocs)
                    if (doc != null) doc.enabled = prev;
                foreach (var (go, prev) in hiddenGo)
                    if (go != null) go.SetActive(prev);
                if (camGo != null) DestroyImmediate(camGo);
                if (mainRt != null) { mainRt.Release(); DestroyImmediate(mainRt); }
                if (reflRt != null) { reflRt.Release(); DestroyImmediate(reflRt); }
                if (maskRt != null) { maskRt.Release(); DestroyImmediate(maskRt); }
            }
        }

        private static void RenderCameraIsolated(Camera cam, RenderTexture target, List<string> warnings)
        {
            cam.targetTexture = target;
            try
            {
                var req = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                if (RenderPipeline.SupportsRenderRequest(cam, req))
                {
                    RenderPipeline.SubmitRenderRequest(cam, req);
                    return;
                }
                warnings.Add("URP SingleCameraRequest not supported on current pipeline; fell back to Camera.Render().");
                cam.Render();
            }
            finally
            {
                cam.targetTexture = null;
            }
        }

        private static void PersistRenderTexture(RenderTexture rt, string assetPath, bool exr, bool isMasterPlate, List<string> warnings, bool isMask = false)
        {
            var format = exr ? TextureFormat.RGBAHalf : TextureFormat.RGBA32;
            var tex = new Texture2D(rt.width, rt.height, format, false, exr || isMask);

            bool readbackOk = false;
            try
            {
                if (SystemInfo.supportsAsyncGPUReadback)
                {
                    var req = AsyncGPUReadback.Request(rt, 0, format);
                    req.WaitForCompletion();
                    if (!req.hasError)
                    {
                        tex.LoadRawTextureData(req.GetData<byte>());
                        tex.Apply(false, false);
                        readbackOk = true;
                    }
                }
            }
            catch
            {
                readbackOk = false;
            }

            if (!readbackOk)
            {
                warnings.Add($"AsyncGPUReadback unavailable for {Path.GetFileName(assetPath)}; used synchronous ReadPixels fallback.");
                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
                tex.Apply(false, false);
                RenderTexture.active = prev;
            }

            try
            {
                byte[] bytes = exr
                    ? tex.EncodeToEXR(Texture2D.EXRFlags.CompressZIP)
                    : tex.EncodeToPNG();
                File.WriteAllBytes(assetPath, bytes);
            }
            finally
            {
                DestroyImmediate(tex);
            }

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            if (AssetImporter.GetAtPath(assetPath) is TextureImporter importer)
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = !exr && !isMask;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.filterMode = FilterMode.Bilinear;
                importer.mipmapEnabled = !isMasterPlate;
                importer.maxTextureSize = isMasterPlate ? 4096 : 2048;
                importer.textureCompression = exr
                    ? TextureImporterCompression.CompressedHQ
                    : TextureImporterCompression.Compressed;
                importer.SaveAndReimport();
            }
        }

        private void SaveMetadataAsset(
            Camera srcCam,
            Camera capCam,
            MapGenerator map,
            float waterHeight,
            float captureFov,
            float captureAspect,
            string platePath,
            string reflPath,
            string maskPath,
            List<string> warnings)
        {
            var data = AssetDatabase.LoadAssetAtPath<MenuBakedLandscapeData>(BakedDataAssetPath);
            if (data == null)
            {
                data = CreateInstance<MenuBakedLandscapeData>();
                AssetDatabase.CreateAsset(data, BakedDataAssetPath);
            }

            data.captureUtcIso = DateTime.UtcNow.ToString("O");
            data.sourceSceneName = srcCam.gameObject.scene.name;
            data.cameraPosition = srcCam.transform.position;
            data.cameraRotation = srcCam.transform.rotation;
            data.baseVerticalFov = baseVerticalFov;
            data.captureVerticalFov = captureFov;
            data.captureAspect = captureAspect;
            data.overscanFraction = overscanFraction;
            data.nearClip = capCam.nearClipPlane;
            data.farClip = capCam.farClipPlane;
            data.viewMatrix = capCam.worldToCameraMatrix;
            data.projectionMatrix = capCam.projectionMatrix;
            data.viewProjectionMatrix = capCam.projectionMatrix * capCam.worldToCameraMatrix;
            data.waterHeight = waterHeight;
            data.projectedHorizonViewportY = MenuProjectionMath.ProjectedHorizonViewportY(srcCam.transform.rotation, baseVerticalFov);
            data.masterWidth = masterWidth;
            data.masterHeight = masterHeight;
            data.isLinearHdr = saveLinearHdrExr;
            data.skyBakedIntoPlate = !captureSilhouetteMask;
            data.fogBakedIntoPlate = RenderSettings.fog;
            data.tonemappingAppliedInPlate = !saveLinearHdrExr;
            data.rendererWarnings = warnings.ToArray();

            var crop = MenuProjectionMath.ComputeCropRect(baseVerticalFov, 16f / 9f, captureFov, captureAspect);
            data.centralSafeCropUv = new Rect(crop.Offset.x, crop.Offset.y, crop.Scale.x, crop.Scale.y);

            if (map != null)
            {
                data.worldSeed = map.Seed;
                data.windowOriginWorld = MapGenerator.WindowOriginWorld(map.WindowCenter);
            }

            Light sun = RenderSettings.sun;
            data.lighting = new MenuSeasonLighting
            {
                sunColor = sun != null ? sun.color : Color.white,
                sunIntensity = sun != null ? sun.intensity : 1.5f,
                sunEuler = sun != null ? sun.transform.eulerAngles : new Vector3(22f, -42f, 0f),
                ambientSky = RenderSettings.ambientSkyColor,
                ambientEquator = RenderSettings.ambientEquatorColor,
                ambientGround = RenderSettings.ambientGroundColor,
                fogEnabled = RenderSettings.fog,
                fogColor = RenderSettings.fogColor,
                fogDensity = RenderSettings.fogDensity,
                nightBlend = 0f,
                skyExposure = 1f,
                skyTint = RenderSettings.ambientSkyColor,
                skyTintUpward = RenderSettings.ambientSkyColor,
                skyFogColor = RenderSettings.fogColor
            };

            var list = new List<MenuSeasonPlateEntry>(data.seasonPlates ?? Array.Empty<MenuSeasonPlateEntry>());
            MenuSeasonPlateEntry slot = list.Find(e => e != null && e.season == targetSeason);
            if (slot == null)
            {
                slot = new MenuSeasonPlateEntry { season = targetSeason };
                list.Add(slot);
            }
            slot.plateTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(platePath);
            if (!string.IsNullOrEmpty(reflPath))
                slot.waterReflectionTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(reflPath);
            if (!string.IsNullOrEmpty(maskPath))
                slot.silhouetteMask = AssetDatabase.LoadAssetAtPath<Texture2D>(maskPath);
            slot.hasSeparateSky = captureSilhouetteMask;
            if (captureLowCostStill)
                slot.lowCostFlattenedStill = slot.plateTexture;

            data.seasonPlates = list.ToArray();
            EditorUtility.SetDirty(data);
        }

        private void CompareAgainstActiveCamera()
        {
            var data = AssetDatabase.LoadAssetAtPath<MenuBakedLandscapeData>(BakedDataAssetPath);
            Camera cam = ResolveSourceCamera();
            if (data == null || cam == null)
            {
                SetReport("Missing baked metadata asset or active camera.", MessageType.Warning);
                return;
            }
            bool stale = data.IsStaleFor(cam);
            float posDelta = Vector3.Distance(data.cameraPosition, cam.transform.position);
            float rotDelta = Quaternion.Angle(data.cameraRotation, cam.transform.rotation);
            SetReport($"Compare ({(stale ? "STALE" : "MATCHED")}): pos Δ={posDelta:F3}m, rot Δ={rotDelta:F2}°, " +
                      $"bakedFOV={data.captureVerticalFov:F2}°, camFOV={cam.fieldOfView:F2}°, horizonY={data.projectedHorizonViewportY:F3}",
                      stale ? MessageType.Warning : MessageType.Info);
        }

        private static void InspectRendererFeatures(List<string> warnings, out List<ScriptableRendererFeature> featuresToDisable)
        {
            featuresToDisable = new List<ScriptableRendererFeature>();
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp == null)
            {
                warnings.Add("Active render pipeline is not URP.");
                return;
            }
            foreach (var data in urp.rendererDataList)
            {
                if (data == null || data.rendererFeatures == null) continue;
                foreach (var feat in data.rendererFeatures)
                {
                    if (feat == null || !feat.isActive) continue;
                    string n = feat.name;
                    if (n.Contains("Underwater") || n.Contains("Sun Shaft") || n.Contains("Volumetric") || n.Contains("Ambient Occlusion"))
                    {
                        warnings.Add($"Active renderer feature '{n}' may bypass layer masks or bake fullscreen effects — temporarily disabled during capture.");
                        featuresToDisable.Add(feat);
                    }
                }
            }
        }

        private static Camera ResolveSourceCamera()
        {
            if (Camera.main != null) return Camera.main;
            if (SceneView.lastActiveSceneView != null) return SceneView.lastActiveSceneView.camera;
            return null;
        }

        private void SetReport(string message, MessageType type)
        {
            lastReport = message;
            lastReportType = type;
            Repaint();
        }
    }

    internal static class ListStringExtensions
    {
        public static string[] Combine(this string[] head, List<string> tail)
        {
            var result = new string[head.Length + tail.Count];
            Array.Copy(head, result, head.Length);
            for (int i = 0; i < tail.Count; i++) result[head.Length + i] = tail[i];
            return result;
        }
    }
}
#endif
