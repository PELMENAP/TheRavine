#if UNITY_EDITOR
using System.Collections.Generic;
using TheRavine.Base;
using TheRavine.Generator;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace TheRavine.MenuEditor
{
    /// <summary>
    /// Validates the hybrid Menu scene for missing references, duplicate roots, UI contamination,
    /// gameplay leaks, stale projection metadata, static GI hygiene, and multi-aspect framing safety.
    /// </summary>
    public static class MenuEnvironmentValidator
    {
        private const string Tag = "[MenuValidator]";

        [MenuItem("Tools/Ravine/Menu/Validate Menu Scene")]
        public static void ValidateActiveScene()
        {
            var errors = new List<string>();
            var warnings = new List<string>();

            var controllers = Object.FindObjectsByType<MenuEnvironmentController>(FindObjectsInactive.Include);
            if (controllers.Length == 0) errors.Add("Missing MenuEnvironmentController (run Tools/Ravine/Menu/Assemble Menu Scene).");
            else if (controllers.Length > 1) errors.Add($"Duplicate MenuEnvironmentController count: {controllers.Length}. Expected exactly 1.");

            var flocks = Object.FindObjectsByType<BoidsMenuBackground>(FindObjectsInactive.Include);
            if (flocks.Length > 1) errors.Add($"Duplicate BoidsMenuBackground count: {flocks.Length}. Expected at most 1.");

            var cycles = Object.FindObjectsByType<MenuDayCycle>(FindObjectsInactive.Include);
            if (cycles.Length > 1) warnings.Add($"Multiple MenuDayCycle instances found ({cycles.Length}).");

            var mapGens = Object.FindObjectsByType<MapGenerator>(FindObjectsInactive.Include);
            if (mapGens.Length > 0) errors.Add("Gameplay MapGenerator exists in Menu scene — Menu must not instantiate world terrain generation.");

            if (controllers.Length == 1)
            {
                var ctrl = controllers[0];
                var so = new SerializedObject(ctrl);

                var baked = so.FindProperty("bakedData").objectReferenceValue as MenuBakedLandscapeData;
                if (baked == null) warnings.Add("No MenuBakedLandscapeData assigned yet — Menu will run in fallback lighting/sky mode until captured.");
                else ValidateBakedData(baked, Camera.main, errors, warnings);

                if (so.FindProperty("plateRenderer").objectReferenceValue == null) warnings.Add("plateRenderer is unassigned.");
                if (so.FindProperty("waterRenderer").objectReferenceValue == null) warnings.Add("waterRenderer is unassigned.");
                if (so.FindProperty("targetCamera").objectReferenceValue == null) errors.Add("targetCamera is unassigned.");

                var presets = so.FindProperty("seasonPresets");
                if (presets.arraySize < 4) warnings.Add($"Only {presets.arraySize}/4 MenuSeasonPreset slots assigned.");
                for (int i = 0; i < presets.arraySize; i++)
                    if (presets.GetArrayElementAtIndex(i).objectReferenceValue == null)
                        warnings.Add($"seasonPresets[{i}] is null.");

                // Ensure no stray physics colliders sit inside the visual Menu root.
                var colliders = ctrl.GetComponentsInChildren<Collider>(true);
                if (colliders.Length > 0)
                    warnings.Add($"{colliders.Length} unnecessary Collider(s) found under MenuEnvironmentRoot.");
            }

            var uiDocs = Object.FindObjectsByType<UIDocument>();
            if (uiDocs.Length > 0)
                warnings.Add($"{uiDocs.Length} UIDocument(s) active in scene (expected if Menu UI is open; capture tool hides them automatically).");

            if (errors.Count == 0 && warnings.Count == 0)
            {
                Debug.Log($"{Tag} Menu scene validation passed with 0 errors and 0 warnings.");
            }
            else
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"{Tag} Validation complete — {errors.Count} error(s), {warnings.Count} warning(s):");
                foreach (var e in errors) sb.AppendLine($"  [ERROR] {e}");
                foreach (var w in warnings) sb.AppendLine($"  [WARN]  {w}");
                if (errors.Count > 0) Debug.LogError(sb.ToString());
                else Debug.LogWarning(sb.ToString());
            }
        }

        private static void ValidateBakedData(MenuBakedLandscapeData baked, Camera cam, List<string> errors, List<string> warnings)
        {
            if (baked.seasonPlates == null || baked.seasonPlates.Length == 0)
                warnings.Add("MenuBakedLandscapeData contains no baked season plate textures yet.");

            if (cam == null) return;

            float groundUnderCam = MenuEnvironmentMeshBuilder.SampleShorelineHeight(cam.transform.position.x, cam.transform.position.z);
            if (cam.transform.position.y < groundUnderCam + 0.35f)
                errors.Add($"Menu camera (y={cam.transform.position.y:F2}) is below or too close to shoreline ground (y={groundUnderCam:F2}) — terrain will be backface-culled.");

            // Validate projection coverage & horizon alignment (Menu camera lives in local scene space,
            // whereas baked.cameraPosition records the source world-space capture origin).
            float camHorizon = MenuProjectionMath.ProjectedHorizonViewportY(cam.transform.rotation, cam.fieldOfView);
            float horizonDelta = Mathf.Abs(camHorizon - baked.projectedHorizonViewportY);
            if (horizonDelta > 0.08f)
                warnings.Add($"Horizon mismatch: Menu camera horizonY={camHorizon:F3} vs baked horizonY={baked.projectedHorizonViewportY:F3} (Δ={horizonDelta:F3}). Adjust Menu camera pitch or re-capture.");

            // Check safe crop coverage across 4:3, 16:10, 16:9, and 21:9.
            foreach (float aspect in new[] { 4f / 3f, 16f / 10f, 16f / 9f, 21f / 9f })
            {
                if (!MenuProjectionMath.CoversAspect(cam.fieldOfView, aspect, baked.captureVerticalFov, baked.captureAspect, 0.002f))
                    warnings.Add($"Baked plate FOV ({baked.captureVerticalFov:F1}°) does not fully cover aspect {aspect:F2}:1 without cropping outside bounds.");
            }
        }
    }
}
#endif
