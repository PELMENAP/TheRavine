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

        internal static string Describe(MenuEnvironmentController ctrl, SerializedObject so)
        {
            var data = so.FindProperty("bakedData").objectReferenceValue as MenuBakedLandscapeData;
            var cam = so.FindProperty("targetCamera").objectReferenceValue as Camera;
            var plate = so.FindProperty("plateRenderer").objectReferenceValue as Renderer;
            if (data == null || cam == null || plate == null || plate.sharedMaterial == null)
                return "Missing baked data, camera, plate renderer or material.";
            var season = Application.isPlaying ? ctrl.ActiveSeason : (MenuSeasonKind)so.FindProperty("fallbackSeason").intValue;
            var entry = data.GetPlateEntry(season);
            if (entry == null) return $"No valid plate for {season} or fallback.";
            var block = new MaterialPropertyBlock();
            plate.GetPropertyBlock(block);
            var tex = block.GetTexture("_MainTex") ?? plate.sharedMaterial.GetTexture("_MainTex");
            string path = AssetDatabase.GetAssetPath(tex);
            string expected = $"{MenuLandscapeCaptureWindow.BakedTexturesFolder}/MenuFarPlate_{entry.season}";
            bool standard = path == expected + ".png" || path == expected + ".exr";
            float delta = MenuProjectionMath.ProjectedHorizonViewportY(cam.transform.rotation, cam.fieldOfView)
                - data.ScreenHorizon(entry, cam.fieldOfView, cam.aspect);
            return MenuLandscapeCaptureWindow.DescribePlate(data, season, entry) + $"\nΔ horizon {delta:P2} " +
                (tex != entry.plateTexture ? "BOUND TEXTURE DIFFERS\n" : "\n") +
                $"Bound: {path} {(standard ? "" : "(nonstandard path)")}\nSlot: {AssetDatabase.GetAssetPath(entry.plateTexture)}";
        }

        private static void CheckPasses(MenuEnvironmentController ctrl, Camera cam, List<string> errors)
        {
            var checkedMaterials = new HashSet<Material>();
            foreach (var renderer in ctrl.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (cam != null && (cam.cullingMask & (1 << renderer.gameObject.layer)) == 0)
                    errors.Add($"Camera excludes {renderer.name}.");
                foreach (var mat in renderer.sharedMaterials)
                {
                    if (mat == null || mat.shader == null || !mat.shader.isSupported)
                    {
                        errors.Add($"Missing or unsupported material on {renderer.name}.");
                        continue;
                    }
                    if (!checkedMaterials.Add(mat)) continue;
                    bool plate = mat.shader.name == "The Ravine/Menu/BakedPlate";
                    if (!plate && mat.shader.name != "The Ravine/Menu/FoliageSeason") continue;
                    if (mat.renderQueue > 2500 || mat.FindPass("DepthOnly") < 0 || mat.FindPass("DepthNormalsOnly") < 0 ||
                        mat.FindPass(plate ? "BakedPlate" : "ForwardLit") < 0 || (!plate && mat.FindPass("ShadowCaster") < 0))
                        errors.Add($"{mat.name} has an incompatible queue or missing URP pass.");
                }
            }
        }

        [MenuItem("Tools/TheRavine/UI/Menu/Validate Menu Scene")]
        public static void ValidateActiveScene()
        {
            var errors = new List<string>();
            var warnings = new List<string>();

            var controllers = Object.FindObjectsByType<MenuEnvironmentController>(FindObjectsInactive.Include);
            if (controllers.Length == 0) errors.Add("Missing MenuEnvironmentController (run Tools/TheRavine/UI/Menu/Assemble Menu Scene).");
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
                var camera = so.FindProperty("targetCamera").objectReferenceValue as Camera;
                var season = Application.isPlaying ? ctrl.ActiveSeason : (MenuSeasonKind)so.FindProperty("fallbackSeason").intValue;
                if (baked != null) ValidateBakedData(baked, baked.GetPlateEntry(season), camera, errors, warnings);
                CheckPasses(ctrl, camera, errors);
                if (camera != null) CheckTrolleybus(ctrl, camera, warnings);
                Debug.Log($"{Tag} {Describe(ctrl, so)}");
                var plate = so.FindProperty("plateRenderer").objectReferenceValue as Renderer;
                if (plate != null && (!plate.enabled || !plate.gameObject.activeInHierarchy ||
                    (camera != null && !GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(camera), plate.bounds))))
                    warnings.Add("Plate disabled, inactive or outside camera bounds.");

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

        private static void CheckTrolleybus(MenuEnvironmentController ctrl, Camera camera, List<string> warnings)
        {
            var body = ctrl.transform.Find("NearField/MenuTrolleybus/Body");
            if (body == null) { warnings.Add("Missing trolleybus body."); return; }
            var min = Vector2.one * float.PositiveInfinity;
            var max = Vector2.one * float.NegativeInfinity;
            foreach (var renderer in body.GetComponentsInChildren<MeshRenderer>(true))
            {
                Bounds bounds = renderer.localBounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 sign = new((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1);
                    Vector3 point = renderer.transform.TransformPoint(bounds.center + Vector3.Scale(sign, bounds.extents));
                    Vector3 vp = camera.WorldToViewportPoint(point);
                    if (vp.z <= 0f) continue;
                    min = Vector2.Min(min, vp);
                    max = Vector2.Max(max, vp);
                }
            }
            if (min.x > max.x) { warnings.Add("No trolleybus bounds in front of camera."); return; }
            var rect = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            Debug.Log($"{Tag} Bus projected width {rect.width:P1} at aspect {camera.aspect:F3}.");
            if (rect.Overlaps(MenuSafeArea.TitleAndActionsViewport(camera.aspect)))
                warnings.Add("Trolleybus bounds overlap title/actions guide.");
        }

        private static void ValidateBakedData(MenuBakedLandscapeData baked, MenuSeasonPlateEntry entry, Camera cam, List<string> errors, List<string> warnings)
        {
            if (entry == null)
                warnings.Add("MenuBakedLandscapeData contains no baked season plate textures yet.");

            if (cam == null) return;

            float groundUnderCam = MenuEnvironmentMeshBuilder.SampleShorelineHeight(cam.transform.position.x, cam.transform.position.z);
            if (cam.transform.position.y < groundUnderCam + 0.35f)
                errors.Add($"Menu camera (y={cam.transform.position.y:F2}) is below or too close to shoreline ground (y={groundUnderCam:F2}) — terrain will be backface-culled.");

            // Validate projection coverage & horizon alignment (Menu camera lives in local scene space,
            // whereas baked.cameraPosition records the source world-space capture origin).
            float camHorizon = MenuProjectionMath.ProjectedHorizonViewportY(cam.transform.rotation, cam.fieldOfView);
            float target = baked.ScreenHorizon(entry, cam.fieldOfView, cam.aspect);
            float horizonDelta = Mathf.Abs(camHorizon - target);
            if (horizonDelta > 0.01f)
                warnings.Add($"Horizon mismatch: Menu camera horizonY={camHorizon:F3} vs baked horizonY={target:F3} (Δ={horizonDelta:F3}). Adjust Menu camera pitch or re-capture.");

            // Check safe crop coverage across 4:3, 16:10, 16:9, and 21:9.
            foreach (float aspect in new[] { 4f / 3f, 16f / 10f, 16f / 9f, 21f / 9f })
            {
                if (!baked.Crop(entry, cam.fieldOfView, aspect).StaysWithinUnitBounds(0.002f))
                    warnings.Add($"Baked plate FOV ({baked.captureVerticalFov:F1}°) does not fully cover aspect {aspect:F2}:1 without cropping outside bounds.");
            }
        }
    }
}
#endif
