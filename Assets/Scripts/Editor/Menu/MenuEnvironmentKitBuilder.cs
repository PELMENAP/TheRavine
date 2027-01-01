#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using TheRavine.Base;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheRavine.MenuEditor
{
    /// <summary>
    /// Deterministic editor generator for reusable Menu lakeshore models, materials,
    /// seasonal presets, and the inspected Trolleybus prefab. Never overwrites entries
    /// marked handAuthored in menu_kit_provenance.json.
    /// </summary>
    public static class MenuEnvironmentKitBuilder
    {
        public const string MeshFolder = "Assets/Meshes/Menu";
        public const string MaterialFolder = "Assets/Material/Menu";
        public const string PrefabFolder = "Assets/Prefabs/Menu";
        public const string TextureFolder = "Assets/Sprites/Textures/Menu";
        public const string ProvenancePath = "Assets/Prefabs/Menu/menu_kit_provenance.json";
        public const string TrolleybusFbxPath = "Assets/Meshes/Trolleybus.fbx";
        public const string GeneratorVersion = "1.0.0";

        private const string BirchBarkTex = "Assets/Sprites/Textures/Birch1 1.png";
        private const string BirchLeavesTex = "Assets/Sprites/Textures/Birch1 2.png";
        private const string CliffTex = "Assets/Sprites/Textures/Ground/Cliff.jpg";
        private const string GroundTex = "Assets/Sprites/Textures/Ground/TempFor.jpg";
        private const string Tag = "[MenuKit]";

        [MenuItem("Tools/TheRavine/UI/Menu/Generate Environment Kit")]
        public static void GenerateKit()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning($"{Tag} Not available in Play Mode.");
                return;
            }

            EnsureFolders();
            var provenance = LoadProvenance();
            var locked = CollectHandAuthored(provenance);
            var entries = new List<MenuAssetProvenance.Entry>();

            // 1. Seasonal presets (4 coordinated assets).
            foreach (MenuSeasonKind s in Enum.GetValues(typeof(MenuSeasonKind)))
            {
                string path = $"{PrefabFolder}/MenuSeason_{s}.asset";
                if (locked.Contains(path)) continue;
                var preset = AssetDatabase.LoadAssetAtPath<MenuSeasonPreset>(path);
                if (preset == null)
                {
                    preset = ScriptableObject.CreateInstance<MenuSeasonPreset>();
                    preset.ApplyDefaults(s);
                    AssetDatabase.CreateAsset(preset, path);
                }
                entries.Add(NewEntry(path, $"season_preset_{s}", (int)s, "code_defaults"));
            }

            // 2. Bounded shared materials (GPU instancing enabled where compatible; zero duplicate high-res textures).
            Material plateMat = EnsureMaterial($"{MaterialFolder}/MenuBakedPlate.mat", "The Ravine/Menu/BakedPlate", locked, m =>
            {
                m.SetFloat("_UseSilhouetteMask", 0f);
                m.SetFloat("_PlateExposure", 1f);
                m.SetFloat("_PlateSaturation", 1f);
            });
            Material waterMat = EnsureMaterial($"{MaterialFolder}/MenuWater.mat", "The Ravine/Menu/Water", locked, m =>
            {
                var data = AssetDatabase.LoadAssetAtPath<MenuBakedLandscapeData>(MenuLandscapeCaptureWindow.BakedDataAssetPath);
                var plate = data?.GetPlateEntry(MenuSeasonKind.Summer);
                m.SetFloat("_HasReflectionTex", plate != null ? 1f : 0f);
                if (plate != null) m.SetTexture("_ReflectionTex", plate.plateTexture);
                m.SetFloat("_RippleScale", 0.26f);
                m.SetFloat("_ReflectionStrength", 0.78f);
            });
            Material groundMat = EnsureMaterial($"{MaterialFolder}/MenuShoreGround.mat", "The Ravine/Menu/FoliageSeason", locked, m =>
            {
                AssignTexture(m, "_BaseMap", GroundTex);
                m.SetFloat("_AlphaClip", 0f);
                m.SetFloat("_WindStrength", 0f);
                m.SetFloat("_Cull", (float)CullMode.Back);
                m.enableInstancing = true;
            });
            Material stoneMat = EnsureMaterial($"{MaterialFolder}/MenuStone.mat", "The Ravine/Menu/FoliageSeason", locked, m =>
            {
                AssignTexture(m, "_BaseMap", CliffTex);
                m.SetFloat("_AlphaClip", 0f);
                m.SetFloat("_WindStrength", 0f);
                m.SetFloat("_Cull", (float)CullMode.Back);
                m.enableInstancing = true;
            });
            Material barkMat = EnsureMaterial($"{MaterialFolder}/MenuBark.mat", "The Ravine/Menu/FoliageSeason", locked, m =>
            {
                AssignTexture(m, "_BaseMap", BirchBarkTex);
                m.SetFloat("_AlphaClip", 0f);
                m.SetFloat("_WindStrength", 0.08f);
                m.SetFloat("_Cull", (float)CullMode.Back);
                m.enableInstancing = true;
            });
            Material foliageMat = EnsureMaterial($"{MaterialFolder}/MenuFoliage.mat", "The Ravine/Menu/FoliageSeason", locked, m =>
            {
                AssignTexture(m, "_BaseMap", BirchLeavesTex);
                m.SetFloat("_AlphaClip", 1f);
                m.SetFloat("_Cutoff", 0.42f);
                m.SetFloat("_Cull", (float)CullMode.Off);
                m.SetFloat("_Translucency", 0.35f);
                m.renderQueue = (int)RenderQueue.AlphaTest;
                m.enableInstancing = true;
            });
            Material grassMat = EnsureMaterial($"{MaterialFolder}/MenuGrassAndReeds.mat", "The Ravine/Menu/FoliageSeason", locked, m =>
            {
                m.SetColor("_BaseColor", new Color(0.76f, 0.80f, 0.64f, 1f));
                m.SetFloat("_AlphaClip", 0f);
                m.SetFloat("_WindStrength", 0.42f);
                m.SetFloat("_Cull", (float)CullMode.Off);
                m.SetFloat("_Translucency", 0.28f);
                m.enableInstancing = true;
            });
            Material poleMat = EnsureMaterial($"{MaterialFolder}/MenuSupportPole.mat", "Universal Render Pipeline/Lit", locked, m =>
            {
                m.SetColor("_BaseColor", new Color(0.46f, 0.46f, 0.44f, 1f));
                m.SetFloat("_Smoothness", 0.14f);
                m.enableInstancing = true;
            });
            Material wireMat = EnsureMaterial($"{MaterialFolder}/MenuOverheadWire.mat", "Universal Render Pipeline/Lit", locked, m =>
            {
                m.SetColor("_BaseColor", new Color(0.11f, 0.11f, 0.12f, 1f));
                m.SetFloat("_Metallic", 0.65f);
                m.SetFloat("_Smoothness", 0.35f);
                m.enableInstancing = true;
            });
            EnsureMaterial($"{MaterialFolder}/MenuBirds.mat", "The Ravine/Menu/BirdsRender", locked, null);
            EnsureMaterial($"{MaterialFolder}/MenuBirdsFallback.mat", "The Ravine/Menu/BirdsFallback", locked, null);

            // 3. Static & seasonal modular meshes with LODs and UV2 lightmap sets on solid static props.
            Mesh plateQuad = SaveSingleMesh($"{MeshFolder}/MenuBakedPlateQuad.mesh", MenuEnvironmentMeshBuilder.BuildBakedPlateQuad(), false, locked, entries, "plate_quad", 0);
            Mesh waterPatch = SaveSingleMesh($"{MeshFolder}/MenuWaterPatch.mesh", MenuEnvironmentMeshBuilder.BuildWaterPatch().ToMesh("MenuWaterPatch", false), false, locked, entries, "water_patch", 1);

            SaveLodPrefab("MenuShorelinePatch", groundMat, true, true, lod => MenuEnvironmentMeshBuilder.BuildShorelinePatch(11, lod).ToMesh("MenuShorelinePatch"), 11, locked, entries, "shoreline_patch");
            SaveLodPrefab("MenuErodedBank", stoneMat, true, true, lod => MenuEnvironmentMeshBuilder.BuildErodedBank(23, lod).ToMesh("MenuErodedBank"), 23, locked, entries, "eroded_bank");
            SaveLodPrefab("MenuExposedRoot_A", barkMat, true, true, lod => MenuEnvironmentMeshBuilder.BuildExposedRoot(31, lod).ToMesh("MenuExposedRoot_A"), 31, locked, entries, "exposed_root");
            SaveLodPrefab("MenuExposedRoot_B", barkMat, true, true, lod => MenuEnvironmentMeshBuilder.BuildExposedRoot(37, lod).ToMesh("MenuExposedRoot_B"), 37, locked, entries, "exposed_root");
            SaveLodPrefab("MenuStoneSlab", stoneMat, true, true, lod => MenuEnvironmentMeshBuilder.BuildStratifiedStone(0, 41, lod).ToMesh("MenuStoneSlab"), 41, locked, entries, "stone_slab");
            SaveLodPrefab("MenuStoneBoulder", stoneMat, true, true, lod => MenuEnvironmentMeshBuilder.BuildStratifiedStone(1, 47, lod).ToMesh("MenuStoneBoulder"), 47, locked, entries, "stone_boulder");
            SaveLodPrefab("MenuStoneCobbles", stoneMat, true, true, lod => MenuEnvironmentMeshBuilder.BuildStratifiedStone(2, 53, lod).ToMesh("MenuStoneCobbles"), 53, locked, entries, "stone_cobbles");
            SaveLodPrefab("MenuMossCushion", grassMat, true, false, lod => MenuEnvironmentMeshBuilder.BuildMossCushion(61, lod).ToMesh("MenuMossCushion"), 61, locked, entries, "moss");
            SaveLodPrefab("MenuGrassTussock", grassMat, false, false, lod => MenuEnvironmentMeshBuilder.BuildGrassTussock(71, lod).ToMesh("MenuGrassTussock"), 71, locked, entries, "grass");
            SaveLodPrefab("MenuReedCluster", grassMat, false, false, lod => MenuEnvironmentMeshBuilder.BuildReedCluster(79, lod).ToMesh("MenuReedCluster"), 79, locked, entries, "reeds");
            SaveLodPrefab("MenuShoreShrub", foliageMat, false, false, lod => MenuEnvironmentMeshBuilder.BuildShoreShrub(83, lod).ToMesh("MenuShoreShrub"), 83, locked, entries, "shrub");
            SaveLodPrefab("MenuFallenLeaves", grassMat, false, false, lod => MenuEnvironmentMeshBuilder.BuildFallenLeavesPatch(97, lod).ToMesh("MenuFallenLeaves"), 97, locked, entries, "fallen_leaves");

            // 4. Support poles and wheel settlement mound.
            Mesh poleTall = SaveSingleMesh($"{MeshFolder}/MenuSupportPole_Tall.mesh", MenuEnvironmentMeshBuilder.BuildSupportPole(7.2f, true).ToMesh("MenuSupportPole_Tall"), true, locked, entries, "support_pole", 101);
            SaveSimplePrefab("MenuSupportPole_Tall", poleTall, poleMat, true, locked, entries);
            Mesh poleBroken = SaveSingleMesh($"{MeshFolder}/MenuSupportPole_Short.mesh", MenuEnvironmentMeshBuilder.BuildSupportPole(5.6f, false).ToMesh("MenuSupportPole_Short"), true, locked, entries, "support_pole_short", 103);
            SaveSimplePrefab("MenuSupportPole_Short", poleBroken, poleMat, true, locked, entries);
            Mesh soilMound = SaveSingleMesh($"{MeshFolder}/MenuWheelSoilMound.mesh", MenuEnvironmentMeshBuilder.BuildWheelSoilMound().ToMesh("MenuWheelSoilMound"), true, locked, entries, "wheel_soil_mound", 107);
            SaveSimplePrefab("MenuWheelSoilMound", soilMound, groundMat, true, locked, entries);

            // 5. Inspect & wrap existing Trolleybus.fbx without altering source file.
            BuildTrolleybusPrefab(groundMat, soilMound, locked, entries);

            // 6. Save plate & water prefabs.
            SaveSimplePrefab("MenuBakedPlate", plateQuad, plateMat, false, locked, entries);
            SaveSimplePrefab("MenuWaterPatch", waterPatch, waterMat, false, locked, entries);

            // Preserve any previously locked entries in provenance.
            if (provenance != null && provenance.entries != null)
            {
                foreach (var old in provenance.entries)
                    if (old != null && old.handAuthored)
                        entries.Add(old);
            }

            var updated = new MenuAssetProvenance
            {
                kitVersion = GeneratorVersion,
                generatedUtcIso = DateTime.UtcNow.ToString("O"),
                entries = entries.ToArray()
            };
            File.WriteAllText(ProvenancePath, JsonUtility.ToJson(updated, true));
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"{Tag} Generated modular Menu kit ({entries.Count} tracked assets). Provenance saved to {ProvenancePath}.");
        }

        [MenuItem("Tools/TheRavine/UI/Menu/Inspect Trolleybus FBX")]
        public static void InspectTrolleybusFbx()
        {
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(TrolleybusFbxPath);
            if (fbx == null)
            {
                Debug.LogWarning($"{Tag} {TrolleybusFbxPath} not found.");
                return;
            }

            var filters = fbx.GetComponentsInChildren<MeshFilter>(true);
            var renderers = fbx.GetComponentsInChildren<MeshRenderer>(true);
            var bounds = new Bounds(fbx.transform.position, Vector3.zero);
            bool hasBounds = false;
            int totalVerts = 0, totalTris = 0;

            foreach (var r in renderers)
            {
                if (!hasBounds) { bounds = r.bounds; hasBounds = true; }
                else bounds.Encapsulate(r.bounds);
            }

            var report = new System.Text.StringBuilder();
            report.AppendLine($"{Tag} Audit of {TrolleybusFbxPath}:");
            report.AppendLine($"  MeshFilters: {filters.Length}, Renderers: {renderers.Length}, Bounds size: {bounds.size}, minY: {bounds.min.y:F3}");
            foreach (var f in filters)
            {
                var m = f.sharedMesh;
                if (m == null) continue;
                int tris = 0;
                for (int i = 0; i < m.subMeshCount; i++) tris += m.GetTriangles(i).Length / 3;
                totalVerts += m.vertexCount;
                totalTris += tris;
                report.AppendLine($"  - {f.name}: verts={m.vertexCount}, tris={tris}, submeshes={m.subMeshCount}, hasUV0={m.uv.Length > 0}, hasUV2={m.uv2.Length > 0}");
            }
            report.AppendLine($"  Total: verts={totalVerts}, tris={totalTris}");
            Debug.Log(report.ToString());
        }

        private static void BuildTrolleybusPrefab(Material groundMat, Mesh soilMound, HashSet<string> locked, List<MenuAssetProvenance.Entry> entries)
        {
            string prefabPath = $"{PrefabFolder}/MenuTrolleybus.prefab";
            if (locked.Contains(prefabPath)) return;

            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(TrolleybusFbxPath);
            if (fbx == null)
            {
                Debug.LogWarning($"{Tag} {TrolleybusFbxPath} not found — skipping MenuTrolleybus.prefab.");
                return;
            }

            var root = new GameObject("MenuTrolleybus");
            try
            {
                var body = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
                body.name = "Body";
                body.transform.SetParent(root.transform, false);

                // Strip any accidental colliders or scripts so Menu stays pure visual.
                foreach (var col in body.GetComponentsInChildren<Collider>(true))
                    UnityEngine.Object.DestroyImmediate(col);

                // Ground bottom-center of bounds and apply subtle plausible settled tilt.
                var renderers = body.GetComponentsInChildren<MeshRenderer>(true);
                if (renderers.Length > 0)
                {
                    Bounds b = renderers[0].bounds;
                    for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
                    float yShift = -b.min.y - 0.14f; // settle wheels slightly into the soil
                    body.transform.localPosition = new Vector3(-b.center.x, yShift, -b.center.z);
                    body.transform.localRotation = Quaternion.Euler(1.2f, 0f, -3.4f);

                    foreach (var r in renderers)
                    {
                        r.shadowCastingMode = ShadowCastingMode.On;
                        r.receiveShadows = true;
                        GameObjectUtility.SetStaticEditorFlags(r.gameObject,
                            StaticEditorFlags.ContributeGI | StaticEditorFlags.ReflectionProbeStatic);
                    }

                    // Add wheel-well soil settlement mounds at plausible corner wheel positions.
                    float hx = Mathf.Max(0.8f, b.extents.x * 0.78f);
                    float hz = Mathf.Max(1.8f, b.extents.z * 0.62f);
                    Vector3[] wheelOffsets =
                    {
                        new(-hx, -0.02f,  hz),
                        new( hx, -0.02f,  hz),
                        new(-hx, -0.02f, -hz),
                        new( hx, -0.02f, -hz)
                    };
                    for (int i = 0; i < wheelOffsets.Length; i++)
                    {
                        var mound = new GameObject($"WheelSoilMound_{i}");
                        mound.transform.SetParent(root.transform, false);
                        mound.transform.localPosition = wheelOffsets[i];
                        mound.AddComponent<MeshFilter>().sharedMesh = soilMound;
                        var mr = mound.AddComponent<MeshRenderer>();
                        mr.sharedMaterial = groundMat;
                        mr.shadowCastingMode = ShadowCastingMode.Off;
                    }
                }

                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                entries.Add(NewEntry(prefabPath, "trolleybus_assembly", 0, TrolleybusFbxPath));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static void SaveLodPrefab(
            string name,
            Material material,
            bool isStaticGi,
            bool generateUv2,
            Func<int, Mesh> buildLod,
            int seed,
            HashSet<string> locked,
            List<MenuAssetProvenance.Entry> entries,
            string role)
        {
            string prefabPath = $"{PrefabFolder}/{name}.prefab";
            if (locked.Contains(prefabPath)) return;

            var meshes = new Mesh[MenuEnvironmentMeshBuilder.LodCount];
            for (int l = 0; l < meshes.Length; l++)
            {
                string meshPath = $"{MeshFolder}/{name}_LOD{l}.mesh";
                meshes[l] = SaveSingleMesh(meshPath, buildLod(l), generateUv2 && l == 0, locked, entries, $"{role}_lod{l}", seed);
            }

            var root = new GameObject(name);
            try
            {
                var lodGroup = root.AddComponent<LODGroup>();
                var lods = new LOD[meshes.Length];
                float[] heights = { 0.42f, 0.16f, 0.03f };
                for (int l = 0; l < meshes.Length; l++)
                {
                    var child = new GameObject($"{name}_LOD{l}");
                    child.transform.SetParent(root.transform, false);
                    child.AddComponent<MeshFilter>().sharedMesh = meshes[l];
                    var mr = child.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = material;
                    mr.shadowCastingMode = isStaticGi ? ShadowCastingMode.On : ShadowCastingMode.Off;
                    mr.receiveShadows = true;
                    if (isStaticGi)
                    {
                        GameObjectUtility.SetStaticEditorFlags(child,
                            StaticEditorFlags.ContributeGI | StaticEditorFlags.ReflectionProbeStatic);
                    }
                    lods[l] = new LOD(heights[l], new Renderer[] { mr });
                }
                lodGroup.SetLODs(lods);
                lodGroup.RecalculateBounds();
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                entries.Add(NewEntry(prefabPath, role, seed, "procedural"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static void SaveSimplePrefab(string name, Mesh mesh, Material material, bool isStaticGi, HashSet<string> locked, List<MenuAssetProvenance.Entry> entries)
        {
            string prefabPath = $"{PrefabFolder}/{name}.prefab";
            if (locked.Contains(prefabPath)) return;

            var root = new GameObject(name);
            try
            {
                root.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = root.AddComponent<MeshRenderer>();
                mr.sharedMaterial = material;
                mr.shadowCastingMode = isStaticGi ? ShadowCastingMode.On : ShadowCastingMode.Off;
                mr.receiveShadows = isStaticGi;
                if (isStaticGi)
                {
                    GameObjectUtility.SetStaticEditorFlags(root,
                        StaticEditorFlags.ContributeGI | StaticEditorFlags.ReflectionProbeStatic);
                }
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                entries.Add(NewEntry(prefabPath, name, 0, "procedural"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static Mesh SaveSingleMesh(
            string path,
            Mesh mesh,
            bool generateUv2,
            HashSet<string> locked,
            List<MenuAssetProvenance.Entry> entries,
            string role,
            int seed)
        {
            if (locked.Contains(path))
            {
                UnityEngine.Object.DestroyImmediate(mesh);
                return AssetDatabase.LoadAssetAtPath<Mesh>(path);
            }

            if (generateUv2 && mesh.vertexCount > 0)
            {
                Unwrapping.GenerateSecondaryUVSet(mesh);
            }

            mesh.name = Path.GetFileNameWithoutExtension(path);
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(mesh, path);
                entries.Add(NewEntry(path, role, seed, "procedural"));
                return mesh;
            }

            EditorUtility.CopySerialized(mesh, existing);
            EditorUtility.SetDirty(existing);
            UnityEngine.Object.DestroyImmediate(mesh);
            entries.Add(NewEntry(path, role, seed, "procedural"));
            return existing;
        }

        private static Material EnsureMaterial(string path, string shaderName, HashSet<string> locked, Action<Material> init)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null || locked.Contains(path))
                return existing;

            Shader shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogWarning($"{Tag} Shader '{shaderName}' not found for {path}.");
                return null;
            }

            var mat = new Material(shader);
            init?.Invoke(mat);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        private static void AssignTexture(Material mat, string property, string path)
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (tex != null && mat.HasProperty(property))
                mat.SetTexture(property, tex);
        }

        private static void EnsureFolders()
        {
            EnsureFolder("Assets/Meshes", "Menu");
            EnsureFolder("Assets/Material", "Menu");
            EnsureFolder("Assets/Prefabs", "Menu");
            EnsureFolder("Assets/Sprites/Textures", "Menu");
        }

        private static void EnsureFolder(string parent, string name)
        {
            if (!AssetDatabase.IsValidFolder($"{parent}/{name}"))
                AssetDatabase.CreateFolder(parent, name);
        }

        public static MenuAssetProvenance LoadProvenance()
        {
            if (!File.Exists(ProvenancePath)) return null;
            try { return JsonUtility.FromJson<MenuAssetProvenance>(File.ReadAllText(ProvenancePath)); }
            catch { return null; }
        }

        private static HashSet<string> CollectHandAuthored(MenuAssetProvenance prov)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (prov?.entries == null) return set;
            foreach (var e in prov.entries)
                if (e != null && e.handAuthored && !string.IsNullOrEmpty(e.assetPath))
                    set.Add(e.assetPath);
            return set;
        }

        private static MenuAssetProvenance.Entry NewEntry(string path, string role, int seed, string source) => new()
        {
            assetPath = path,
            role = role,
            seed = seed,
            handAuthored = false,
            generatorVersion = GeneratorVersion,
            sourceInput = source
        };
    }
}
#endif
