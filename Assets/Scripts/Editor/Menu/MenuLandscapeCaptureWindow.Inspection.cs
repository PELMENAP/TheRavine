#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using TheRavine.Base;
using TheRavine.Generator;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace TheRavine.MenuEditor
{
    public sealed partial class MenuLandscapeCaptureWindow
    {
        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("The Ravine — Real World Landscape Capture", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(lastReport, lastReportType);

            EditorGUILayout.Space(6);
            DrawDiagnostics();
            var committed = AssetDatabase.LoadAssetAtPath<MenuBakedLandscapeData>(BakedDataAssetPath);
            var slot = committed?.GetPlateEntry(targetSeason);
            if (slot != null)
                EditorGUILayout.HelpBox(DescribePlate(committed, targetSeason, slot), MessageType.Info);
            if (restore != null) EditorGUILayout.HelpBox(waiting, MessageType.None);
            else if (preview != null && !string.IsNullOrEmpty(frameReport)) EditorGUILayout.HelpBox(frameReport, MessageType.None);
            else if (!string.IsNullOrEmpty(slot?.diagnostics)) EditorGUILayout.HelpBox(slot.diagnostics, MessageType.None);
            using (new EditorGUI.DisabledScope(restore != null || preview != null))
            {
                targetSeason = (MenuSeasonKind)EditorGUILayout.EnumPopup("Target Season Slot", targetSeason);
                detail = (Detail)EditorGUILayout.EnumPopup("Capture detail", detail);
                if (detail == Detail.Original)
                {
                    outerRing = EditorGUILayout.IntSlider("Outer ring (0 = loaded)", outerRing, 0, ObjectInfo.MaxVisibleRings);
                    instanceLimit = Mathf.Clamp(EditorGUILayout.IntField("Max instances", instanceLimit), 1, 1000000);
                    triangleLimitMillions = EditorGUILayout.IntSlider("Max triangles (millions)", triangleLimitMillions, 1, 300);
                }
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
            if (restore == null && (preview != null || slot != null))
            {
                previewAspect = EditorGUILayout.Popup("Preview aspect", previewAspect, new[] { "4:3", "16:10", "16:9", "21:9" });
                float aspect = MenuProjectionMath.SupportedAspects[previewAspect];
                if (preview != null)
                {
                    comparison = GUILayout.Toolbar(comparison, new[] { "Gameplay RT", "Capture Preview", "Committed", "Live screen" });
                    EditorGUILayout.LabelField($"{targetSeason} · {detail} · {preview.width}×{preview.height} · {(saveLinearHdrExr ? "EXR" : "PNG")} · {pending.captureUtcIso}");
                }
                bool showAsset = preview == null || comparison == 2;
                var image = showAsset ? slot?.plateTexture : comparison == 0 ? reference : comparison == 3 ? live : preview;
                if (image != null)
                {
                    float fov = preview != null ? pending.baseVerticalFov :
                        slot.framingFov > 0 ? slot.framingFov : committed.baseVerticalFov;
                    var crop = showAsset ? committed.Crop(slot, fov, aspect) : pending.Crop(null, fov, aspect);
                    if (comparison == 3 && !showAsset)
                        crop = MenuProjectionMath.ComputeCropRect(fov, aspect, liveFov, liveAspect);
                    var rect = GUILayoutUtility.GetAspectRect(aspect);
                    if (crop.StaysWithinUnitBounds())
                        GUI.DrawTextureWithTexCoords(rect, image, new Rect(crop.Offset, crop.Scale), false);
                    else GUI.Label(rect, "This view does not cover this crop. Choose a narrower aspect.");

                }
                else EditorGUILayout.LabelField(comparison == 3 ? "Live Game View unavailable." : "No committed image.");
                if (preview != null)
                {
                    using (new EditorGUI.DisabledScope(comparison != 1 || replaced))
                        if (GUILayout.Button($"Replace {targetSeason} plate and metadata")) CommitPreview();
                    if (GUILayout.Button(replaced ? "Close comparison" : "Discard preview")) Cancel();
                }
            }
            EditorGUILayout.EndScrollView();
        }

        internal static string DescribePlate(MenuBakedLandscapeData data, MenuSeasonKind requested, MenuSeasonPlateEntry slot)
        {
            string path = AssetDatabase.GetAssetPath(slot.plateTexture);
            bool legacy = string.IsNullOrEmpty(slot.quality);
            string time = string.IsNullOrEmpty(slot.capturedUtc) ? data.captureUtcIso : slot.capturedUtc;
            string msg = $"{requested} → {slot.season}{(requested != slot.season ? " (fallback)" : "")} · {time}\n" +
                $"{path} · {slot.plateTexture.width}×{slot.plateTexture.height} · {slot.plateTexture.graphicsFormat}\n" +
                (legacy ? "Legacy / unverified capture (no quality stamp)" : slot.quality);
            if (legacy && DateTimeOffset.TryParse(time, out var stamp) &&
                stamp < new DateTimeOffset(2026, 12, 30, 20, 42, 7, TimeSpan.Zero))
                msg += " · predates 3abc91cd";
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if ((!legacy && (path != slot.sourcePath || slot.imageHash != slot.plateTexture.imageContentsHash.ToString())) ||
                (legacy && ext != (data.isLinearHdr ? ".exr" : ".png")))
                msg += "\nCheck stale reference or changed texture.";
            string sibling = Path.ChangeExtension(path, ext == ".png" ? ".exr" : ".png");
            if (File.Exists(sibling)) msg += $"\nUnused sibling: {sibling}";
            return msg;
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
                bool previous = birds.HideForInspection;
                birds.HideForInspection = true;
                restoreIsolation += () => { if (birds != null) birds.HideForInspection = previous; };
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
                bool wasRaw = ctrl.InspectRaw;
                ctrl.InspectRaw = true;
                restoreIsolation += () => { if (ctrl != null) ctrl.InspectRaw = wasRaw; };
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
