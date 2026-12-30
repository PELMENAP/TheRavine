#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using TheRavine.Base;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace TheRavine.MenuEditor
{
    /// <summary>
    /// Deterministically assembles the hybrid Menu lakeshore scene under a single MenuEnvironmentRoot,
    /// triggers baked near-field lighting with moving foliage/water/flock excluded, and provides
    /// clean revert of generated content.
    /// </summary>
    public static class MenuEnvironmentAssembler
    {
        public const string EnvironmentRootName = "MenuEnvironmentRoot";
        public const string MenuScenePath = "Assets/Scenes/Menu.unity";
        private const string Tag = "[MenuAssembler]";

        [MenuItem("Tools/Ravine/Menu/Assemble Menu Scene")]
        public static void AssembleInActiveScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning($"{Tag} Not available in Play Mode.");
                return;
            }

            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid())
            {
                Debug.LogError($"{Tag} No valid active scene.");
                return;
            }
            if (scene.path != MenuScenePath)
                Debug.LogWarning($"{Tag} Active scene is '{scene.path}', expected '{MenuScenePath}'. Make sure to open {MenuScenePath} and save after assembling.");

            // Remove any previous generated root to avoid duplicate objects on rebuild.
            foreach (var rootGo in scene.GetRootGameObjects())
            {
                if (rootGo.name == EnvironmentRootName)
                    Undo.DestroyObjectImmediate(rootGo);
            }

            var envRoot = new GameObject(EnvironmentRootName);
            Undo.RegisterCreatedObjectUndo(envRoot, "Create MenuEnvironmentRoot");

            var nearRoot = CreateChild(envRoot.transform, "NearField");
            var foliageRoot = CreateChild(envRoot.transform, "FoliageAndReeds");
            var wiresRoot = CreateChild(envRoot.transform, "OverheadLines");

            // Load reusable kit prefabs.
            PlacePrefab("MenuShorelinePatch", nearRoot, Vector3.zero, Quaternion.identity, Vector3.one, out _);
            PlacePrefab("MenuErodedBank", nearRoot, new Vector3(-8.5f, 0.25f, 1.4f), Quaternion.Euler(0f, 18f, 0f), Vector3.one, out _);
            PlacePrefab("MenuErodedBank", nearRoot, new Vector3(8.8f, 0.15f, 2.2f), Quaternion.Euler(0f, -22f, 0f), new Vector3(0.85f, 0.85f, 0.85f), out _);

            // Exposed roots framing left foreground bank.
            PlacePrefab("MenuExposedRoot_A", nearRoot, new Vector3(-6.2f, 0.65f, 2.4f), Quaternion.Euler(0f, 38f, 0f), Vector3.one, out _);
            PlacePrefab("MenuExposedRoot_B", nearRoot, new Vector3(-5.1f, 0.45f, 3.6f), Quaternion.Euler(0f, 64f, 0f), new Vector3(0.85f, 0.85f, 0.85f), out _);

            // Differentiated stones echoing ravine strata.
            PlacePrefab("MenuStoneSlab", nearRoot, new Vector3(-4.6f, 0.08f, 4.4f), Quaternion.Euler(0f, 14f, 0f), Vector3.one, out _);
            PlacePrefab("MenuStoneBoulder", nearRoot, new Vector3(5.8f, 0.12f, 3.8f), Quaternion.Euler(0f, -35f, 0f), new Vector3(0.95f, 0.9f, 0.95f), out _);
            PlacePrefab("MenuStoneCobbles", nearRoot, new Vector3(-2.6f, -0.02f, 4.8f), Quaternion.Euler(0f, 22f, 0f), Vector3.one, out _);
            PlacePrefab("MenuStoneCobbles", nearRoot, new Vector3(2.9f, -0.05f, 5.1f), Quaternion.Euler(0f, -48f, 0f), new Vector3(0.85f, 0.85f, 0.85f), out _);

            // Right midground partially reclaimed trolleybus.
            PlacePrefab("MenuTrolleybus", nearRoot, new Vector3(6.8f, 0.55f, 4.2f), Quaternion.Euler(1.1f, -124f, -3.2f), Vector3.one, out _);

            // Support poles & sagging catenary wires with exact grounded endpoints.
            Vector3 poleAPos = new(9.8f, 0.8f, 5.8f);
            Vector3 poleBPos = new(13.2f, 1.15f, -0.6f);
            PlacePrefab("MenuSupportPole_Tall", nearRoot, poleAPos, Quaternion.Euler(0f, -148f, 2.5f), Vector3.one, out _);
            PlacePrefab("MenuSupportPole_Short", nearRoot, poleBPos, Quaternion.Euler(0f, -155f, -4.5f), Vector3.one, out _);
            CreateCatenaryWires(wiresRoot, poleAPos, poleBPos);

            // Framing pale birch on left (overhanging top-left) and smaller cluster on right behind trolleybus.
            PlaceBirchVisualOnly("Assets/Prefabs/Structs/birch/GIGANT_BIRCH.prefab", foliageRoot, new Vector3(-7.4f, 1.1f, 3.4f), Quaternion.Euler(0f, 24f, -4f), 0.72f);
            PlaceBirchVisualOnly("Assets/Prefabs/Structs/birch/TEEN_BIRCH.prefab", foliageRoot, new Vector3(-9.6f, 1.4f, 5.8f), Quaternion.Euler(0f, 110f, -2f), 0.75f);
            PlaceBirchVisualOnly("Assets/Prefabs/Structs/birch/LITTLE_BIRCH.prefab", foliageRoot, new Vector3(11.4f, 1.0f, 7.6f), Quaternion.Euler(0f, -45f, 2f), 0.78f);
            PlaceBirchVisualOnly("Assets/Prefabs/Structs/birch/BIRCH_SAPLING.prefab", foliageRoot, new Vector3(9.2f, 0.75f, 6.2f), Quaternion.Euler(0f, 32f, 0f), 0.85f);

            // Foreground grasses, reeds, shrubs, moss, fallen leaves — keeping center & lower-right quiet.
            var seasonalRenderers = new List<Renderer>();
            PlaceSeasonal("MenuMossCushion", foliageRoot, new Vector3(-5.0f, 0.25f, 4.1f), 12f, Vector3.one, seasonalRenderers);
            PlaceSeasonal("MenuGrassTussock", foliageRoot, new Vector3(-5.4f, 0.35f, 2.2f), 18f, Vector3.one, seasonalRenderers);
            PlaceSeasonal("MenuGrassTussock", foliageRoot, new Vector3(-6.8f, 0.55f, 3.5f), 74f, new Vector3(1.1f, 1f, 1.1f), seasonalRenderers);
            PlaceSeasonal("MenuGrassTussock", foliageRoot, new Vector3(4.9f, 0.28f, 2.6f), -42f, new Vector3(0.95f, 0.9f, 0.95f), seasonalRenderers);
            PlaceSeasonal("MenuReedCluster", foliageRoot, new Vector3(-3.8f, -0.18f, 6.4f), 25f, Vector3.one, seasonalRenderers);
            PlaceSeasonal("MenuReedCluster", foliageRoot, new Vector3(-5.2f, -0.22f, 7.1f), 85f, new Vector3(1.15f, 1.1f, 1.15f), seasonalRenderers);
            PlaceSeasonal("MenuReedCluster", foliageRoot, new Vector3(4.6f, -0.20f, 6.8f), -30f, new Vector3(0.92f, 0.95f, 0.92f), seasonalRenderers);
            PlaceSeasonal("MenuShoreShrub", foliageRoot, new Vector3(-6.1f, 0.62f, 4.9f), 45f, Vector3.one, seasonalRenderers);
            PlaceSeasonal("MenuShoreShrub", foliageRoot, new Vector3(8.4f, 0.48f, 5.2f), -18f, new Vector3(0.85f, 0.85f, 0.85f), seasonalRenderers);
            PlaceSeasonal("MenuFallenLeaves", foliageRoot, new Vector3(-6.2f, 0.82f, 3.1f), 15f, Vector3.one, seasonalRenderers);
            PlaceSeasonal("MenuFallenLeaves", foliageRoot, new Vector3(5.6f, 0.44f, 3.2f), -65f, new Vector3(0.85f, 1f, 0.85f), seasonalRenderers);

            // Far baked plate & bounded lakeshore water.
            PlacePrefab("MenuBakedPlate", envRoot.transform, Vector3.zero, Quaternion.identity, Vector3.one, out GameObject plateGo);
            PlacePrefab("MenuWaterPatch", envRoot.transform, new Vector3(0f, -0.06f, 5.2f), Quaternion.identity, Vector3.one, out GameObject waterGo);

            // Light probes & single baked reflection probe near trolleybus/waterline.
            CreateLightProbes(envRoot.transform);
            CreateReflectionProbe(envRoot.transform);

            // Sparse Menu-only seasonal ambient particle system.
            ParticleSystem seasonalFx = CreateSeasonalParticles(envRoot.transform);

            // Configure framing camera while keeping existing MenuMainScript & stack untouched.
            Camera mainCam = Camera.main;
            if (mainCam != null)
            {
                Undo.RecordObject(mainCam.transform, "Frame Menu Camera");
                Undo.RecordObject(mainCam, "Configure Menu Camera");
                mainCam.transform.position = new Vector3(-0.6f, 1.85f, -5.8f);
                mainCam.transform.rotation = Quaternion.Euler(2.4f, 4.5f, 0f);
                mainCam.fieldOfView = 50f;
                mainCam.nearClipPlane = 0.25f;
                mainCam.farClipPlane = 260f;
            }

            // Wire MenuEnvironmentController.
            var controller = envRoot.AddComponent<MenuEnvironmentController>();
            var so = new SerializedObject(controller);
            var bakedData = AssetDatabase.LoadAssetAtPath<MenuBakedLandscapeData>(MenuLandscapeCaptureWindow.BakedDataAssetPath);
            so.FindProperty("bakedData").objectReferenceValue = bakedData;
            if (bakedData != null && plateGo != null)
            {
                var entry = bakedData.GetPlateEntry(MenuSeasonKind.Summer);
                var plateMat = plateGo.GetComponent<MeshRenderer>()?.sharedMaterial;
                if (entry != null && entry.plateTexture != null && plateMat != null)
                {
                    plateMat.SetTexture("_MainTex", entry.plateTexture);
                    var crop = MenuProjectionMath.ComputeCropRect(
                        mainCam != null ? mainCam.fieldOfView : bakedData.baseVerticalFov,
                        16f / 9f,
                        bakedData.captureVerticalFov,
                        bakedData.captureAspect);
                    plateMat.SetVector("_CropScaleOffset", new Vector4(crop.Scale.x, crop.Scale.y, crop.Offset.x, crop.Offset.y));
                    EditorUtility.SetDirty(plateMat);
                }
            }
            so.FindProperty("targetCamera").objectReferenceValue = mainCam;
            so.FindProperty("dayCycle").objectReferenceValue = UnityEngine.Object.FindAnyObjectByType<MenuDayCycle>();
            so.FindProperty("birds").objectReferenceValue = UnityEngine.Object.FindAnyObjectByType<BoidsMenuBackground>();
            if (plateGo != null) so.FindProperty("plateRenderer").objectReferenceValue = plateGo.GetComponent<MeshRenderer>();
            if (waterGo != null) so.FindProperty("waterRenderer").objectReferenceValue = waterGo.GetComponent<MeshRenderer>();
            so.FindProperty("seasonalParticles").objectReferenceValue = seasonalFx;

            var presetsProp = so.FindProperty("seasonPresets");
            presetsProp.arraySize = 4;
            presetsProp.GetArrayElementAtIndex(0).objectReferenceValue = AssetDatabase.LoadAssetAtPath<MenuSeasonPreset>($"{MenuEnvironmentKitBuilder.PrefabFolder}/MenuSeason_Spring.asset");
            presetsProp.GetArrayElementAtIndex(1).objectReferenceValue = AssetDatabase.LoadAssetAtPath<MenuSeasonPreset>($"{MenuEnvironmentKitBuilder.PrefabFolder}/MenuSeason_Summer.asset");
            presetsProp.GetArrayElementAtIndex(2).objectReferenceValue = AssetDatabase.LoadAssetAtPath<MenuSeasonPreset>($"{MenuEnvironmentKitBuilder.PrefabFolder}/MenuSeason_Autumn.asset");
            presetsProp.GetArrayElementAtIndex(3).objectReferenceValue = AssetDatabase.LoadAssetAtPath<MenuSeasonPreset>($"{MenuEnvironmentKitBuilder.PrefabFolder}/MenuSeason_Winter.asset");

            var nearProp = so.FindProperty("nearFieldRoots");
            nearProp.arraySize = 3;
            nearProp.GetArrayElementAtIndex(0).objectReferenceValue = nearRoot.gameObject;
            nearProp.GetArrayElementAtIndex(1).objectReferenceValue = foliageRoot.gameObject;
            nearProp.GetArrayElementAtIndex(2).objectReferenceValue = wiresRoot.gameObject;

            var rendProp = so.FindProperty("seasonalRenderers");
            rendProp.arraySize = seasonalRenderers.Count;
            for (int i = 0; i < seasonalRenderers.Count; i++)
                rendProp.GetArrayElementAtIndex(i).objectReferenceValue = seasonalRenderers[i];

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log($"{Tag} Assembled {EnvironmentRootName} in '{scene.name}'. Run Bake Near-Field Lighting after capturing the far plate.");
        }

        [MenuItem("Tools/Ravine/Menu/Bake Near-Field Lighting")]
        public static void BakeNearFieldLighting()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning($"{Tag} Not available in Play Mode.");
                return;
            }
            Lightmapping.BakeAsync();
            Debug.Log($"{Tag} Started async lightmap bake for near-field static geometry.");
        }

        [MenuItem("Tools/Ravine/Menu/Revert Generated Content")]
        public static void RevertGeneratedContent()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning($"{Tag} Not available in Play Mode.");
                return;
            }

            Scene scene = SceneManager.GetActiveScene();
            if (scene.IsValid())
            {
                foreach (var rootGo in scene.GetRootGameObjects())
                {
                    if (rootGo.name == EnvironmentRootName)
                        Undo.DestroyObjectImmediate(rootGo);
                }
                EditorSceneManager.MarkSceneDirty(scene);
            }

            var prov = MenuEnvironmentKitBuilder.LoadProvenance();
            int removed = 0;
            if (prov?.entries != null)
            {
                foreach (var entry in prov.entries)
                {
                    if (entry == null || entry.handAuthored || string.IsNullOrEmpty(entry.assetPath)) continue;
                    if (AssetDatabase.DeleteAsset(entry.assetPath)) removed++;
                }
            }
            if (File.Exists(MenuEnvironmentKitBuilder.ProvenancePath))
                AssetDatabase.DeleteAsset(MenuEnvironmentKitBuilder.ProvenancePath);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"{Tag} Reverted {EnvironmentRootName} and {removed} generated non-hand-authored assets.");
        }

        private static Transform CreateChild(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        private static void PlacePrefab(string prefabName, Transform parent, Vector3 pos, Quaternion rot, Vector3 scale, out GameObject instance)
        {
            string path = $"{MenuEnvironmentKitBuilder.PrefabFolder}/{prefabName}.prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                instance = null;
                Debug.LogWarning($"{Tag} Missing prefab {path}. Run Generate Environment Kit first.");
                return;
            }
            instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            instance.transform.SetLocalPositionAndRotation(pos, rot);
            instance.transform.localScale = scale;
        }

        private static void PlaceSeasonal(string prefabName, Transform parent, Vector3 pos, float yaw, Vector3 scale, List<Renderer> collector)
        {
            PlacePrefab(prefabName, parent, pos, Quaternion.Euler(0f, yaw, 0f), scale, out GameObject go);
            if (go != null)
                collector.AddRange(go.GetComponentsInChildren<Renderer>(true));
        }

        private static void PlaceBirchVisualOnly(string prefabPath, Transform parent, Vector3 pos, Quaternion rot, float scale)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) return;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.SetLocalPositionAndRotation(pos, rot);
            go.transform.localScale = Vector3.one * scale;
            foreach (var col in go.GetComponentsInChildren<Collider>(true))
                UnityEngine.Object.DestroyImmediate(col);
            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
                UnityEngine.Object.DestroyImmediate(mb);
        }

        private static void CreateCatenaryWires(Transform wiresRoot, Vector3 poleA, Vector3 poleB)
        {
            Material wireMat = AssetDatabase.LoadAssetAtPath<Material>($"{MenuEnvironmentKitBuilder.MaterialFolder}/MenuOverheadWire.mat");
            if (wireMat == null) return;

            var span = new Vector3[16];
            Vector3 anchorA = poleA + new Vector3(-1.35f, 6.55f, -0.7f);
            Vector3 anchorB = poleB + new Vector3(0.0f, 5.45f, 0.0f);
            MenuCatenaryMath.SampleLine(anchorA, anchorB, 0.72f, span);
            SaveWireObject("OverheadWire_Span", span, wireMat, wiresRoot);

            var broken = new Vector3[12];
            Vector3 brokenEnd = new(8.6f, 0.68f, 3.6f);
            MenuCatenaryMath.SampleBroken(anchorA + new Vector3(0.35f, 0f, 0.1f), brokenEnd, 0.45f, broken);
            SaveWireObject("OverheadWire_Broken", broken, wireMat, wiresRoot);
        }

        private static void SaveWireObject(string name, Vector3[] pts, Material mat, Transform parent)
        {
            Mesh mesh = MenuEnvironmentMeshBuilder.BuildOverheadWireMesh(pts).ToMesh(name);
            string meshPath = $"{MenuEnvironmentKitBuilder.MeshFolder}/{name}.mesh";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (existing == null)
                AssetDatabase.CreateAsset(mesh, meshPath);
            else
            {
                EditorUtility.CopySerialized(mesh, existing);
                EditorUtility.SetDirty(existing);
                UnityEngine.Object.DestroyImmediate(mesh);
                mesh = existing;
            }

            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.On;
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.ContributeGI);
        }

        private static void CreateLightProbes(Transform parent)
        {
            var go = new GameObject("MenuLightProbes");
            go.transform.SetParent(parent, false);
            var group = go.AddComponent<LightProbeGroup>();
            var pts = new List<Vector3>();
            for (int x = -8; x <= 10; x += 6)
            for (int z = -2; z <= 8; z += 5)
            for (int y = 0; y <= 4; y += 2)
                pts.Add(new Vector3(x, y + 0.5f, z));
            group.probePositions = pts.ToArray();
        }

        private static void CreateReflectionProbe(Transform parent)
        {
            var go = new GameObject("MenuReflectionProbe");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(1.5f, 1.8f, 4.5f);
            var probe = go.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Baked;
            probe.size = new Vector3(45f, 24f, 45f);
            probe.resolution = 256;
        }

        private static ParticleSystem CreateSeasonalParticles(Transform parent)
        {
            var go = new GameObject("SeasonalAmbientParticles");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 6.5f, 4.5f);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.startLifetime = 8.5f;
            main.startSpeed = 0.35f;
            main.startSize = 0.08f;
            main.maxParticles = 48;
            main.gravityModifier = 0.04f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(22f, 3f, 12f);
            return ps;
        }
    }
}
#endif
