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
            DrawDiagnostics();
            using (new EditorGUI.DisabledScope(restore != null || preview != null))
            {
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
                EditorGUILayout.HelpBox("Normal FirstAct output after camera effects, HUD hidden. PNG stores sRGB, EXR stores linear values at the same stage. Reflections stay in the image.", MessageType.Info);
                settleFrames = EditorGUILayout.IntSlider("Settle Frames", settleFrames, 1, 30);
                timeoutSeconds = EditorGUILayout.Slider("Timeout (s)", timeoutSeconds, 5f, 120f);

                EditorGUILayout.Space(10);
                if (GUILayout.Button("1. Validate Source Camera & Renderer Features", GUILayout.Height(28)))
                    RunValidation();

                if (GUILayout.Button("2. Capture Preview", GUILayout.Height(34)))
                    ExecuteCapture(expandedFov, captureAspect);

                if (GUILayout.Button("3. Compare Baked Metadata vs Active Camera", GUILayout.Height(26)))
                    CompareAgainstActiveCamera();

            }
            if (restore != null && GUILayout.Button("Cancel capture")) Cancel();
            if (preview != null && restore == null)
            {
                previewAspect = EditorGUILayout.Popup("Preview aspect", previewAspect, new[] { "4:3", "16:10", "16:9", "21:9" });
                float aspect = MenuProjectionMath.SupportedAspects[previewAspect];
                var crop = MenuProjectionMath.ComputeCropRect(pending.baseVerticalFov, aspect, pending.captureVerticalFov, pending.captureAspect);
                GUI.DrawTextureWithTexCoords(GUILayoutUtility.GetAspectRect(aspect), preview,
                    new Rect(crop.Offset, crop.Scale), false);
                if (GUILayout.Button($"Replace {targetSeason} plate and metadata")) CommitPreview();
                if (GUILayout.Button("Discard preview")) Cancel();
            }
            EditorGUILayout.EndScrollView();
        }

        private Action restoreIsolation;

        private void DrawDiagnostics()
        {
            var ctrl = FindAnyObjectByType<MenuEnvironmentController>();
            if (ctrl == null) return;
            using var so = new SerializedObject(ctrl);
            EditorGUILayout.HelpBox(MenuEnvironmentValidator.Describe(ctrl, so), MessageType.Info);
            if (GUILayout.Button("Validate Menu Scene")) MenuEnvironmentValidator.ValidateActiveScene();
            if (!Application.isPlaying) return;
            if (GUILayout.Button("Restore all layers")) RestoreIsolation();
            if (GUILayout.Button("Full scene without UI")) Isolate(ctrl, so, 3);
            if (GUILayout.Button("Raw plate only")) Isolate(ctrl, so, 0);
            if (GUILayout.Button("Water only")) Isolate(ctrl, so, 1);
            if (GUILayout.Button("Foreground only")) Isolate(ctrl, so, 2);
        }

        private void Isolate(MenuEnvironmentController ctrl, SerializedObject so, int layer)
        {
            RestoreIsolation();
            var plate = so.FindProperty("plateRenderer").objectReferenceValue as Renderer;
            var water = so.FindProperty("waterRenderer").objectReferenceValue as Renderer;
            var birds = so.FindProperty("birds").objectReferenceValue as BoidsMenuBackground;
            if (birds != null && layer != 3)
            {
                birds.HideForInspection = true;
                restoreIsolation += () => { if (birds != null) birds.HideForInspection = false; };
            }
            foreach (var r in ctrl.GetComponentsInChildren<Renderer>(true))
            {
                if (layer == 3) break;
                bool wasOff = r.forceRenderingOff;
                restoreIsolation += () => { if (r != null) r.forceRenderingOff = wasOff; };
                r.forceRenderingOff = (r == plate ? 0 : r == water ? 1 : 2) != layer;
            }
            if (layer == 0 && plate != null)
            {
                var old = new MaterialPropertyBlock();
                plate.GetPropertyBlock(old);
                restoreIsolation += () => { if (plate != null) plate.SetPropertyBlock(old); };
                var raw = new MaterialPropertyBlock();
                plate.GetPropertyBlock(raw);
                raw.SetColor("_PlateTint", Color.white);
                raw.SetFloat("_PlateExposure", 1f);
                raw.SetFloat("_PlateSaturation", 1f);
                raw.SetFloat("_UseSilhouetteMask", 0f);
                raw.SetColor("_HazeWash", Color.clear);
                plate.SetPropertyBlock(raw);
            }
            foreach (var doc in FindObjectsByType<UIDocument>())
            {
                var root = doc.rootVisualElement;
                if (root == null) continue;
                var display = root.style.display;
                restoreIsolation += () => root.style.display = display;
                root.style.display = DisplayStyle.None;
            }
        }

        private void RestoreIsolation()
        {
            restoreIsolation?.Invoke();
            restoreIsolation = null;
        }

        private void RunValidation()
        {
            var issues = new List<string>();
            Camera src = ResolveSourceCamera();
            if (src == null)
                issues.Add("No active source camera found (FirstAct Camera.main).");

            int docCount = FindObjectsByType<UIDocument>().Length;

            var map = FindAnyObjectByType<MapGenerator>();
            if (map == null)
                issues.Add("No MapGenerator in active scene. Enter a prepared disposable world session to capture real chunks.");
            else if (map.LoadedChunkCount == 0 || map.TerrainBuiltBlocks == 0)
                issues.Add($"MapGenerator has {map.LoadedChunkCount} chunks / {map.TerrainBuiltBlocks} built terrain blocks — wait for streaming to settle.");

            if (issues.Count == 0)
            {
                var urp = src.GetUniversalAdditionalCameraData();
                SetReport($"Renderer {urp.scriptableRenderer?.GetType().Name}, post processing {urp.renderPostProcessing}, " +
                    $"{docCount} UI documents hidden during capture. Renderer features remain enabled.", MessageType.Info);
            }
            else
                SetReport(string.Join("\n• ", new[] { "Validation findings:" }.Combine(issues)), MessageType.Warning);
        }

        private Camera source;
        private MapGenerator map;
        private Transform player;
        private RenderTexture target;
        private Texture2D preview;
        private MenuBakedLandscapeData pending;
        private int previewAspect = 2;
        private Action restore;
        private int startFrame, lastFrame, stableFrames, chunks, blocks;
        private double deadline;
        private float expectedFov, expectedAspect;
        private bool postProcessed;
        private string waiting;
        private string metadataAtPreview;

        private static Camera ResolveSourceCamera()
        {
            var cam = Camera.main;
            return Application.isPlaying && cam != null && cam.isActiveAndEnabled &&
                cam.cameraType == CameraType.Game && !cam.orthographic &&
                cam.TryGetComponent(out UniversalAdditionalCameraData urp) && urp.renderType == CameraRenderType.Base
                ? cam : null;
        }

        private void ExecuteCapture(float captureFov, float captureAspect)
        {
            source = ResolveSourceCamera();
            map = FindAnyObjectByType<MapGenerator>();
            var network = Unity.Netcode.NetworkManager.Singleton;
            var local = network != null && network.IsConnectedClient ? network.LocalClient?.PlayerObject : null;
            if (source == null || source.targetTexture != null || map == null || local == null ||
                !source.TryGetComponent(out Unity.Netcode.NetworkObject owner) || !owner.IsOwner ||
                !UnityEngine.SceneManagement.SceneManager.GetSceneByName("FirstAct").isLoaded ||
                !MenuProjectionMath.CoversAspect(baseVerticalFov, 21f / 9f, captureFov, captureAspect))
            {
                SetReport("Need a live FirstAct host with a local player, base Game camera and sufficient overscan.", MessageType.Error);
                return;
            }

            try
            {
                player = local.transform;
                var urp = source.GetUniversalAdditionalCameraData();
                postProcessed = urp.renderPostProcessing;
                float fov = source.fieldOfView, aspect = source.aspect, far = source.farClipPlane;
                bool autoAspect = Mathf.Approximately(aspect, source.pixelWidth / (float)source.pixelHeight);
                bool debug = VisibilityDebugOverlay.IsEnabled;
                var previousCapture = RavineSunShafts.CaptureCamera;
                restore = () =>
                {
                    RavineSunShafts.CaptureCamera = previousCapture;
                    VisibilityDebugOverlay.SetEnabled(debug);
                    if (source == null) return;
                    source.targetTexture = null;
                    source.fieldOfView = fov;
                    source.farClipPlane = far;
                    if (autoAspect) source.ResetAspect();
                    else source.aspect = aspect;
                };
                target = new RenderTexture(masterWidth, masterHeight, 24,
                    saveLinearHdrExr ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32,
                    saveLinearHdrExr ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
                if (!target.Create() || target.width != masterWidth || target.height != masterHeight)
                    throw new InvalidOperationException("Cannot allocate the requested capture resolution.");

                VisibilityDebugOverlay.SetEnabled(false);
                RavineSunShafts.CaptureCamera = source;
                source.targetTexture = target;
                source.fieldOfView = expectedFov = captureFov;
                source.aspect = expectedAspect = captureAspect;
                source.farClipPlane = Mathf.Max(farClip, far);
                HideVisuals(player);
                HideVisuals(source.transform);
                var outline = GameObject.Find("PlacementOutline");
                if (outline != null) HideVisuals(outline.transform);
                foreach (var light in player.GetComponentsInChildren<Light>(true))
                {
                    if (!light.enabled || light.name != "HeldFlameLight") continue;
                    restore += () => { if (light != null) light.enabled = true; };
                    light.enabled = false;
                }
                foreach (var canvas in FindObjectsByType<Canvas>())
                {
                    if (!canvas.enabled) continue;
                    restore += () => { if (canvas != null) canvas.enabled = true; };
                    canvas.enabled = false;
                }
                foreach (var doc in FindObjectsByType<UIDocument>())
                {
                    var root = doc.rootVisualElement;
                    if (root == null) continue;
                    var display = root.style.display;
                    restore += () => root.style.display = display;
                    root.style.display = DisplayStyle.None;
                }

                startFrame = lastFrame = Time.frameCount;
                stableFrames = chunks = blocks = 0;
                deadline = EditorApplication.timeSinceStartup + timeoutSeconds;
                waiting = "waiting for Camera.main to render";
                RenderPipelineManager.endCameraRendering += OnRendered;
                EditorApplication.update += CheckTimeout;
                SetReport("Waiting for normal FirstAct frames and stable terrain…", MessageType.Info);
            }
            catch (Exception ex) { Fail(ex.Message); }
        }

        private void HideVisuals(Transform root)
        {
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.forceRenderingOff) continue;
                var shadows = renderer.shadowCastingMode;
                restore += () =>
                {
                    if (renderer == null) return;
                    renderer.forceRenderingOff = false;
                    renderer.shadowCastingMode = shadows;
                };
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.forceRenderingOff = true;
            }
        }

        private void CheckTimeout()
        {
            if (source == null || source != ResolveSourceCamera() || map == null || player == null)
                Fail("FirstAct camera, player or map lost.");
            else if (EditorApplication.timeSinceStartup >= deadline)
                Fail($"Capture timed out — {waiting}.");
        }

        private void OnRendered(ScriptableRenderContext context, Camera camera)
        {
            if (camera != source || Time.frameCount <= startFrame || Time.frameCount == lastFrame) return;
            lastFrame = Time.frameCount;
            try
            {
                if (map == null || player == null || camera != ResolveSourceCamera() || camera.targetTexture != target ||
                    !Mathf.Approximately(camera.fieldOfView, expectedFov) || !Mathf.Approximately(camera.aspect, expectedAspect))
                    throw new InvalidOperationException("FirstAct source or projection changed during capture.");

                int loaded = map.LoadedChunkCount, built = map.TerrainBuiltBlocks;
                string reason = map.CaptureWaitReason();
                bool ready = reason == null && loaded > 0 && map.TerrainActiveBlocks > 0 && loaded == chunks &&
                    built == blocks && map.WaterLevel > -10000f && camera.transform.position.y > map.WaterLevel;
                chunks = loaded;
                blocks = built;
                stableFrames = ready ? stableFrames + 1 : 0;
                waiting = $"{reason ?? "settling"}, {loaded} chunks, {built} built, {map.TerrainActiveBlocks} active, water {map.WaterLevel}, {stableFrames}/{settleFrames} stable frames";
                if (stableFrames < settleFrames) return;

                var previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = target;
                    preview = new Texture2D(masterWidth, masterHeight,
                        saveLinearHdrExr ? TextureFormat.RGBAHalf : TextureFormat.RGBA32, false, saveLinearHdrExr);
                    preview.ReadPixels(new Rect(0, 0, masterWidth, masterHeight), 0, 0, false);
                    preview.Apply(false, false);
                }
                finally { RenderTexture.active = previous; }
                var existing = AssetDatabase.LoadAssetAtPath<MenuBakedLandscapeData>(BakedDataAssetPath);
                if (existing == null && File.Exists(BakedDataAssetPath)) throw new IOException("Cannot read existing metadata.");
                metadataAtPreview = existing != null ? EditorJsonUtility.ToJson(existing) : null;
                pending = existing != null ? Instantiate(existing) : CreateInstance<MenuBakedLandscapeData>();
                foreach (var entry in pending.seasonPlates ?? Array.Empty<MenuSeasonPlateEntry>())
                    if (entry != null && entry.captureFov <= 0f) entry.RecordView(pending);
                Snapshot(pending, expectedFov, expectedAspect);
                RenderPipelineManager.endCameraRendering -= OnRendered;
                EditorApplication.update -= CheckTimeout;
                EditorApplication.delayCall += FinishPreview;
            }
            catch (Exception ex) { Fail(ex.Message); }
        }

        private void FinishPreview()
        {
            StopCapture();
            SetReport("Check the crop, sky, water and absence of player/UI before replacing the plate.", MessageType.Info);
        }

        private void StopCapture()
        {
            EditorApplication.delayCall -= FinishPreview;
            EditorApplication.update -= CheckTimeout;
            RenderPipelineManager.endCameraRendering -= OnRendered;
            var actions = restore;
            restore = null;
            if (actions != null)
                foreach (Action action in actions.GetInvocationList())
                    try { action(); } catch (Exception ex) { Debug.LogException(ex); }
            if (target != null) { target.Release(); DestroyImmediate(target); }
            target = null;
        }

        private void OnEnable() => EditorApplication.playModeStateChanged += PlayModeChanged;
        private void PlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode) Cancel();
        }

        private void OnDisable()
        {
            EditorApplication.playModeStateChanged -= PlayModeChanged;
            Cancel();
        }

        private void Cancel()
        {
            RestoreIsolation();
            StopCapture();
            if (preview != null) DestroyImmediate(preview);
            if (pending != null) DestroyImmediate(pending);
            preview = null;
            pending = null;
            SetReport("Capture discarded. Assets unchanged.", MessageType.Info);
        }

        private void Fail(string message)
        {
            Cancel();
            SetReport(message, MessageType.Error);
        }

        private void Snapshot(MenuBakedLandscapeData data, float captureFov, float captureAspect)
        {
            data.captureUtcIso = DateTime.UtcNow.ToString("O");
            data.sourceSceneName = "FirstAct";
            data.cameraPosition = source.transform.position;
            data.cameraRotation = source.transform.rotation;
            data.baseVerticalFov = baseVerticalFov;
            data.captureVerticalFov = captureFov;
            data.captureAspect = captureAspect;
            data.overscanFraction = overscanFraction;
            data.nearClip = source.nearClipPlane;
            data.farClip = source.farClipPlane;
            data.viewMatrix = source.worldToCameraMatrix;
            data.projectionMatrix = source.projectionMatrix;
            data.viewProjectionMatrix = source.projectionMatrix * source.worldToCameraMatrix;
            data.waterHeight = map.WaterLevel;
            data.projectedHorizonViewportY = MenuProjectionMath.ProjectedHorizonViewportY(source.transform.rotation, baseVerticalFov);
            data.masterWidth = masterWidth;
            data.masterHeight = masterHeight;
            data.isLinearHdr = saveLinearHdrExr;
            data.skyBakedIntoPlate = true;
            // Includes any active atmospheric renderer passes even when Unity's built-in fog is off.
            data.fogBakedIntoPlate = true;
            var tonemapping = VolumeManager.instance.stack?.GetComponent<Tonemapping>();
            data.tonemappingAppliedInPlate = postProcessed && tonemapping != null && tonemapping.IsActive();
            data.rendererWarnings = Array.Empty<string>();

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

        }

        private void CommitPreview()
        {
            string path = $"{BakedTexturesFolder}/MenuFarPlate_{targetSeason}." + (saveLinearHdrExr ? "exr" : "png");
            var data = AssetDatabase.LoadAssetAtPath<MenuBakedLandscapeData>(BakedDataAssetPath);
            byte[] previous = File.Exists(path) ? File.ReadAllBytes(path) : null;
            var backup = data != null ? Instantiate(data) : null;
            if (backup != null) backup.name = data.name;
            bool wrote = false;
            try
            {
                if ((data == null && File.Exists(BakedDataAssetPath)) ||
                    metadataAtPreview != (data != null ? EditorJsonUtility.ToJson(data) : null))
                    throw new InvalidOperationException("Season data changed after preview. Capture again.");
                var entries = new List<MenuSeasonPlateEntry>(pending.seasonPlates ?? Array.Empty<MenuSeasonPlateEntry>());
                foreach (var entry in entries)
                    if (entry != null && entry.season != targetSeason && AssetDatabase.GetAssetPath(entry.plateTexture) == path)
                        throw new InvalidOperationException("Another season references this file.");
                byte[] bytes = saveLinearHdrExr ? preview.EncodeToEXR(Texture2D.EXRFlags.CompressZIP) : preview.EncodeToPNG();
                if (bytes == null || bytes.Length == 0) throw new IOException("Image encoding failed.");
                Directory.CreateDirectory(BakedTexturesFolder);
                wrote = true;
                File.WriteAllBytes(path, bytes);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                if (AssetImporter.GetAtPath(path) is not TextureImporter importer) throw new IOException("Texture import failed.");
                if (previous == null)
                {
                    importer.sRGBTexture = !saveLinearHdrExr;
                    importer.mipmapEnabled = false;
                    importer.wrapMode = TextureWrapMode.Clamp;
                    importer.maxTextureSize = 8192;
                    importer.textureCompression = TextureImporterCompression.Uncompressed;
                    importer.SaveAndReimport();
                }
                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (texture == null || importer.sRGBTexture == saveLinearHdrExr ||
                    texture.width != masterWidth || texture.height != masterHeight)
                    throw new IOException("Check texture import resolution and sRGB flag.");
                var slot = entries.Find(e => e != null && e.season == targetSeason);
                if (slot == null)
                {
                    slot = new MenuSeasonPlateEntry { season = targetSeason };
                    entries.Add(slot);
                }
                slot.plateTexture = texture;
                slot.hasSeparateSky = false;
                slot.RecordView(pending);
                pending.seasonPlates = entries.ToArray();
                pending.name = "MenuBakedLandscapeData";
                if (data == null)
                {
                    data = Instantiate(pending);
                    AssetDatabase.CreateAsset(data, BakedDataAssetPath);
                }
                else EditorUtility.CopySerialized(pending, data);
                EditorUtility.SetDirty(data);
                AssetDatabase.SaveAssetIfDirty(data);
                if (!AssetDatabase.Contains(data) || EditorUtility.IsDirty(data))
                    throw new IOException("Unable to persist the landscape metadata.");
                Cancel();
                SetReport($"Saved {path}. Run Update Landscape Framing in Menu for the edit-time preview.", MessageType.Info);
            }
            catch (Exception ex)
            {
                if (wrote)
                {
                    if (previous == null)
                    {
                        if (!AssetDatabase.DeleteAsset(path) && File.Exists(path)) File.Delete(path);
                    }
                    else
                    {
                        File.WriteAllBytes(path, previous);
                        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                    }
                    if (backup != null)
                    {
                        EditorUtility.CopySerialized(backup, data);
                        EditorUtility.SetDirty(data);
                        AssetDatabase.SaveAssetIfDirty(data);
                    }
                    else if (data != null) AssetDatabase.DeleteAsset(BakedDataAssetPath);
                }
                SetReport(ex.Message, MessageType.Error);
            }
            finally { if (backup != null) DestroyImmediate(backup); }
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
