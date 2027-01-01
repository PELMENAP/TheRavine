#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using TheRavine.Base;
using TheRavine.Generator;
using TheRavine.Generator.EndlessGenerators;
using TheRavine.EntityControl;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace TheRavine.MenuEditor
{
    /// <summary>
    /// Isolated URP landscape capture workflow for the Menu backdrop.
    /// Captures distant terrain, islands, and far forests from a prepared disposable world session
    /// without mutating gameplay state or leaking editor dependencies into player builds.
    /// </summary>
    public sealed partial class MenuLandscapeCaptureWindow : EditorWindow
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

        private enum Detail { Gameplay, Original }
        [SerializeField] private Detail detail = Detail.Original;
        [SerializeField] private int outerRing;
        [SerializeField] private int instanceLimit = 200000;
        [SerializeField] private int triangleLimitMillions = 80;
        private Texture2D live, reference;
        private Coroutine liveReadback;
        private float liveFov, liveAspect;
        private bool replaced;
        private Matrix4x4 initialView;
        private int comparison;
        private string frameReport;
        private Vector2 scroll;
        private string lastReport = "Ready. Open a disposable world session in Play Mode, frame the lakeshore/ridge, then capture.";
        private MessageType lastReportType = MessageType.Info;

        [MenuItem("Tools/TheRavine/UI/Menu/Landscape Capture")]
        public static void Open() => GetWindow<MenuLandscapeCaptureWindow>("Menu Landscape Capture");

        private Camera source;
        private MapGenerator map;
        private PlayerController player;
        private readonly List<Transform> roots = new();
        private readonly List<Renderer> components = new();
        private readonly CaptureVisibility visibility = new();
        private Light heldLight;
        private bool heldWasEnabled;
        private int resolvedRing;
        private RenderTexture target;
        private Texture2D preview;
        private MenuBakedLandscapeData pending;
        private int previewAspect = 2;
        private Action restore;
        private int startFrame, lastFrame, stableFrames, chunks, blocks;
        private OriginalCaptureSession attempts;
        private float liveFar;
        private string retryReason;
        private int sourceSeed;
        private long sourceCenter;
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
                !local.TryGetComponent(out player) || !player.IsOwner || player.LocalViewCamera != source ||
                !local.TryGetComponent(out PlayerModelView model) || !model.IsOwner ||
                !source.TryGetComponent(out Unity.Netcode.NetworkObject owner) || !owner.IsOwner ||
                !UnityEngine.SceneManagement.SceneManager.GetSceneByName("FirstAct").isLoaded ||
                !MenuProjectionMath.CoversAspect(baseVerticalFov, 21f / 9f, captureFov, captureAspect))
            {
                SetReport("Need a live FirstAct host with a local player, base Game camera and sufficient overscan.", MessageType.Error);
                return;
            }

            try
            {
                initialView = source.worldToCameraMatrix;
                sourceSeed = map.Seed;
                sourceCenter = map.WindowCenter;
                retryReason = null;
                frameReport = "";
                if (SkyCover.CaptureCamera != null) throw new InvalidOperationException("Another capture is active.");
                resolvedRing = outerRing == 0 ? Mathf.Min(map.LodRingCount, ObjectInfo.MaxVisibleRings) : outerRing;
                if (detail == Detail.Original && (resolvedRing < 1 || resolvedRing > map.LodRingCount))
                    throw new InvalidOperationException($"Requested ring {resolvedRing}, loaded limit {map.LodRingCount}.");
                bool held = model.HoldCapturePose;
                var urp = source.GetUniversalAdditionalCameraData();
                postProcessed = urp.renderPostProcessing;
                float fov = source.fieldOfView, aspect = source.aspect, far = source.farClipPlane;
                bool autoAspect = Mathf.Approximately(aspect, source.pixelWidth / (float)source.pixelHeight);
                bool debug = VisibilityDebugOverlay.IsEnabled;
                var previousSky = SkyCover.CaptureCamera;
                var previousCapture = RavineSunShafts.CaptureCamera;
                restore = () =>
                {
                    SkyCover.CaptureCamera = previousSky;
                    RavineSunShafts.CaptureCamera = previousCapture;
                    VisibilityDebugOverlay.SetEnabled(debug);
                    if (source == null) return;
                    source.targetTexture = null;
                    source.fieldOfView = fov;
                    source.farClipPlane = far;
                    if (autoAspect) source.ResetAspect();
                    else source.aspect = aspect;
                };
                restore += () =>
                {
                    if (model != null) model.HoldCapturePose = held;
                    if (urp != null) urp.resetHistory = true;
                };
                model.HoldCapturePose = true;
                urp.resetHistory = true;
                target = new RenderTexture(masterWidth, masterHeight, 24,
                    saveLinearHdrExr ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32,
                    saveLinearHdrExr ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
                // Preserve the very narrow reverse-Z depth interval used by BackdropPositionCS.
                if (SystemInfo.usesReversedZBuffer && SystemInfo.IsFormatSupported(
                    GraphicsFormat.D32_SFloat_S8_UInt, GraphicsFormatUsage.Render))
                    target.depthStencilFormat = GraphicsFormat.D32_SFloat_S8_UInt;
                if (!target.Create() || target.width != masterWidth || target.height != masterHeight)
                    throw new InvalidOperationException("Cannot allocate the requested capture resolution.");

                VisibilityDebugOverlay.SetEnabled(false);
                RavineSunShafts.CaptureCamera = source;
                expectedFov = captureFov;
                expectedAspect = captureAspect;
                liveFar = far;
                liveFov = fov;
                liveAspect = aspect;
                RefreshVisuals();
                RenderPipelineManager.beginContextRendering += BeforeContext;
                RenderPipelineManager.beginCameraRendering += BeforeCamera;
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
                attempts = new OriginalCaptureSession(EditorApplication.timeSinceStartup + timeoutSeconds);
                restore += attempts.Dispose;
                waiting = "waiting for Camera.main to render";
                RenderPipelineManager.endCameraRendering += OnRendered;
                EditorApplication.update += CheckTimeout;
                SetReport("Waiting for normal FirstAct frames and stable terrain…", MessageType.Info);
            }
            catch (Exception ex) { Fail(ex.Message); }
        }

        private void BeforeContext(ScriptableRenderContext context, List<Camera> cameras) => BeforeCamera(context, source);

        private void BeforeCamera(ScriptableRenderContext context, Camera camera)
        {
            try { RefreshVisuals(); }
            catch (Exception ex) { Fail(ex.Message); }
        }

        private void RefreshVisuals()
        {
            if (player == null || !player.IsSpawned || !player.IsOwner || source == null || player.LocalViewCamera != source)
                throw new InvalidOperationException("Local visual owner changed during capture.");

            player.CollectCaptureRoots(roots);
            roots.Add(source.transform);
            visibility.BeginRefresh();
            foreach (var root in roots)
            {
                if (root == null) continue;
                root.GetComponentsInChildren(true, components);
                foreach (var renderer in components)
                {
                    if (root == source.transform && renderer is ParticleSystemRenderer) continue;
                    if (visibility.Hide(renderer)) stableFrames = 0;
                }
            }
            visibility.EndRefresh();
            if (heldLight != player.LocalHeldLight)
            {
                if (heldLight != null) heldLight.enabled = heldWasEnabled;
                heldLight = player.LocalHeldLight;
                heldWasEnabled = heldLight != null && heldLight.enabled;
            }
            if (heldLight != null) heldLight.enabled = false;
        }

        private void RestoreVisuals()
        {
            visibility.Dispose();
            components.Clear();
            roots.Clear();
            if (heldLight != null) heldLight.enabled = heldWasEnabled;
            heldLight = null;
        }

        private void CheckTimeout()
        {
            if (source == null || source != ResolveSourceCamera() || map == null || !map.CaptureWorldAlive || player == null)
                Fail("FirstAct camera, player or map lost.");
            else if (attempts.Expired(EditorApplication.timeSinceStartup))
                Fail($"Capture timed out on attempt {attempts.Attempt} — {waiting}. {map.BackdropTrace}");
        }

        // End rendering before releasing submitted buffers or changing the camera target.
        private void RetryCapture()
        {
            if (restore == null || retryReason == null) return;
            try
            {
                string reason = retryReason;
                retryReason = null;
                if (!attempts.Retry(reason, EditorApplication.timeSinceStartup))
                    throw new InvalidOperationException($"Capture stopped after {attempts.Attempt} attempts. {reason}");
                if (reference != null) DestroyImmediate(reference);
                if (live != null) DestroyImmediate(live);
                live = reference = null;
                frameReport = "";
                source.targetTexture = null;
                source.fieldOfView = liveFov;
                source.aspect = liveAspect;
                source.farClipPlane = liveFar;
                source.GetUniversalAdditionalCameraData().resetHistory = true;
                stableFrames = chunks = blocks = 0;
                waiting = $"Reacquiring live and Gameplay frames · attempt {attempts.Attempt}";
                SetReport($"{waiting}\nFirst invalidation · {attempts.FirstInvalidation}", MessageType.Warning);
            }
            catch (Exception ex) { Fail(ex.Message); }
        }

        // A screen read is diagnostic only. Never use it to create an asset.
        private System.Collections.IEnumerator ReadLiveScreen()
        {
            yield return new WaitForEndOfFrame();
            liveReadback = null;
            if (restore == null || source == null || map == null) yield break;
            try
            {
                bool singleView = source.targetDisplay == 0 && source.rect == new Rect(0f, 0f, 1f, 1f);
                foreach (var other in Camera.allCameras)
                    if (other != source && other.cameraType == CameraType.Game && other.targetTexture == null &&
                        other.targetDisplay == 0) singleView = false;
                if (singleView && lastFrame == Time.frameCount && source == ResolveSourceCamera())
                    live = ScreenCapture.CaptureScreenshotAsTexture();
                frameReport = $"Seed {map.Seed} · Live · " + map.BackdropTrace;
                if (live == null) frameReport += " (screen comparison unavailable)";
                SkyCover.CaptureCamera = source;
                source.targetTexture = target;
                source.fieldOfView = expectedFov;
                source.aspect = expectedAspect;
                source.farClipPlane = Mathf.Max(farClip, source.farClipPlane);
                source.GetUniversalAdditionalCameraData().resetHistory = true;
                stableFrames = 0;
            }
            catch (Exception ex) { Fail(ex.Message); }
        }

        private void OnRendered(ScriptableRenderContext context, Camera camera)
        {
            if (retryReason != null || camera != source || Time.frameCount <= startFrame || Time.frameCount == lastFrame) return;
            lastFrame = Time.frameCount;
            try
            {
                bool screen = camera.targetTexture == null && string.IsNullOrEmpty(frameReport);
                if (map == null || player == null || camera != ResolveSourceCamera() || initialView != camera.worldToCameraMatrix ||
                    (!screen && camera.targetTexture != target) || !Mathf.Approximately(camera.fieldOfView, screen ? liveFov : expectedFov) ||
                    !Mathf.Approximately(camera.aspect, screen ? liveAspect : expectedAspect))
                    throw new InvalidOperationException("FirstAct source or projection changed during capture.");

                if (!map.CaptureWorldAlive || map.Seed != sourceSeed || map.WindowCenter != sourceCenter)
                    throw new InvalidOperationException("FirstAct world or window changed during capture.");
                if (attempts.Expired(EditorApplication.timeSinceStartup))
                    throw new TimeoutException($"Capture timed out — {waiting}.");
                int loaded = map.LoadedChunkCount, built = map.TerrainBuiltBlocks;
                if (map.OriginalCaptureError != null) throw new InvalidOperationException(map.OriginalCaptureError);
                if (attempts.Active)
                {
                    retryReason = map.ValidateOriginalFrame();
                    if (retryReason != null)
                    {
                        waiting = retryReason;
                        EditorApplication.delayCall += RetryCapture;
                        return;
                    }
                }
                string reason = map.CaptureWaitReason(camera);
                if (Shader.GetGlobalFloat("_LightningFlash") > 0.001f) reason = "lightning flash";
                // The scoped snapshot watches the active lattice. Unrelated lookahead/eviction
                // outside it must not reset the settle counter.
                bool stableWorld = built == blocks && (detail == Detail.Original || loaded == chunks);
                bool ready = reason == null && loaded > 0 && map.TerrainActiveBlocks > 0 && stableWorld &&
                    map.WaterLevel > -10000f && camera.transform.position.y > map.WaterLevel;
                chunks = loaded;
                blocks = built;
                if (ready && !screen && detail == Detail.Original && !attempts.Active)
                {
                    map.BeginOriginalCapture(source, resolvedRing, instanceLimit, triangleLimitMillions * 1000000L, attempts.Attempt);
                    attempts.Attach(() => { if (map != null) map.EndOriginalCapture(); });
                    stableFrames = 0;
                    source.GetUniversalAdditionalCameraData().resetHistory = true;
                    waiting = "waiting for a coherent world snapshot and refreshed Gameplay lists";
                    return;
                }
                stableFrames = ready ? stableFrames + 1 : 0;
                waiting = $"{reason ?? "settling"}, {loaded} chunks, {built} built, {map.TerrainActiveBlocks} active, water {map.WaterLevel}, {stableFrames}/{Mathf.Max(settleFrames, 8)} stable frames";
                if (stableFrames < Mathf.Max(settleFrames, 8))
                {
                    Repaint();
                    return;
                }

                if (screen)
                {
                    waiting = "waiting for Game View end of frame — keep the Game tab visible";
                    if (liveReadback == null) liveReadback = player.StartCoroutine(ReadLiveScreen());
                    return;
                }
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
                if (attempts.Expired(EditorApplication.timeSinceStartup))
                    throw new TimeoutException("Capture timed out during readback.");
                if (reference == null)
                {
                    reference = preview;
                    preview = null;
                    frameReport += "\nGameplay · " + map.BackdropTrace;
                    stableFrames = 0;
                    if (detail == Detail.Original)
                    {
                        map.AcceptOriginalReference();
                        source.GetUniversalAdditionalCameraData().resetHistory = true;
                    }
                    return;
                }
                if (attempts.FirstInvalidation != null)
                    frameReport += $"\nFirst invalidation · {attempts.FirstInvalidation}";
                comparison = 1;
                frameReport += $"\nPreview · {map.BackdropTrace} · {visibility.Count} hidden renderers · {waiting}";
                if (detail == Detail.Original) frameReport += "\n" + map.OriginalCaptureReport;
                var existing = AssetDatabase.LoadAssetAtPath<MenuBakedLandscapeData>(BakedDataAssetPath);
                if (existing == null && File.Exists(BakedDataAssetPath)) throw new IOException("Cannot read existing metadata.");
                metadataAtPreview = existing != null ? EditorJsonUtility.ToJson(existing) : null;
                pending = existing != null ? Instantiate(existing) : CreateInstance<MenuBakedLandscapeData>();
                foreach (var entry in pending.seasonPlates ?? Array.Empty<MenuSeasonPlateEntry>())
                    if (entry != null)
                    {
                        if (entry.captureFov <= 0f) entry.RecordView(pending);
                        if (string.IsNullOrEmpty(entry.capturedUtc)) entry.capturedUtc = pending.captureUtcIso;
                        if (entry.framingFov <= 0f) entry.framingFov = pending.baseVerticalFov;
                    }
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
            if (player != null && liveReadback != null) player.StopCoroutine(liveReadback);
            liveReadback = null;
            RenderPipelineManager.beginContextRendering -= BeforeContext;
            RenderPipelineManager.beginCameraRendering -= BeforeCamera;
            EditorApplication.delayCall -= FinishPreview;
            EditorApplication.delayCall -= RetryCapture;
            retryReason = null;
            EditorApplication.update -= CheckTimeout;
            RenderPipelineManager.endCameraRendering -= OnRendered;
            if (restore != null) restore += RestoreVisuals;
            var actions = restore;
            restore = null;
            if (actions != null)
                foreach (Action action in actions.GetInvocationList())
                    try { action(); } catch (Exception ex) { Debug.LogException(ex); }
            if (target != null) { target.Release(); DestroyImmediate(target); }
            target = null;
            attempts = null;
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
            if (live != null) DestroyImmediate(live);
            live = null;
            if (reference != null) DestroyImmediate(reference);
            reference = null;
            if (preview != null) DestroyImmediate(preview);
            if (pending != null) DestroyImmediate(pending);
            preview = null;
            pending = null;
            SetReport(replaced ? "Comparison closed." : "Capture discarded. Assets unchanged.", MessageType.Info);
            replaced = false;
        }

        private void Fail(string message)
        {
            if (attempts?.FirstInvalidation != null && !message.Contains(attempts.FirstInvalidation))
                message += $"\nFirst invalidation · {attempts.FirstInvalidation}";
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
                var center = map.WindowCenter;
                data.windowChunkX = TheRavine.Extensions.Position2Int.GetX(center);
                data.windowChunkZ = TheRavine.Extensions.Position2Int.GetY(center);
                data.windowOriginWorld = MapGenerator.WindowOriginWorld(center);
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
                bool References(Texture texture) => texture != null &&
                    string.Equals(AssetDatabase.GetAssetPath(texture), path, StringComparison.OrdinalIgnoreCase);
                foreach (var entry in entries)
                    if (entry != null && entry.season != targetSeason &&
                        (References(entry.plateTexture) || References(entry.lowCostFlattenedStill) ||
                         References(entry.silhouetteMask) || References(entry.waterReflectionTexture) ||
                         References(entry.waterMask)))
                        throw new InvalidOperationException("Another season references this file.");
                byte[] bytes = saveLinearHdrExr ? preview.EncodeToEXR(Texture2D.EXRFlags.CompressZIP) : preview.EncodeToPNG();
                if (bytes == null || bytes.Length == 0) throw new IOException("Image encoding failed.");
                Directory.CreateDirectory(BakedTexturesFolder);
                string staging = path + "." + Guid.NewGuid().ToString("N") + "~";
                try
                {
                    File.WriteAllBytes(staging, bytes);
                    if (previous != null) File.Replace(staging, path, null);
                    else File.Move(staging, path);
                    wrote = true;
                }
                finally { if (File.Exists(staging)) File.Delete(staging); }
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
                slot.sourcePath = path;
                slot.imageHash = texture.imageContentsHash.ToString();
                slot.quality = detail == Detail.Original ? $"Original · rings 1–{resolvedRing}" : "Gameplay";
                slot.diagnostics = frameReport;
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
                var saved = AssetDatabase.LoadAssetAtPath<MenuBakedLandscapeData>(BakedDataAssetPath)?.GetPlateEntry(targetSeason);
                if (saved == null || saved.season != targetSeason || saved.ResolveTexture(true) != texture ||
                    saved.ResolveTexture(false) != texture || saved.imageHash != texture.imageContentsHash.ToString())
                    throw new IOException("Committed season did not resolve to the imported preview.");
                replaced = true;
                comparison = 2;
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

    }
}
#endif
