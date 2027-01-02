#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using TheRavine.Editor;
using TheRavine.Generator;

public static class AnomalyPresetsMenu
{
    public const string MenuPath = "Tools/TheRavine/Setup/World Objects/Create Anomaly Presets";
    public const string PresetFolder = "Assets/Scripts/ObjectSystem/Map/WorldGeneration/StructGenerator/Anomalies";
    public const string MeshFolder = "Assets/Meshes/Structures/Anomalies";
    public const string MaterialFolder = "Assets/Material/Structures";
    public const string PrefabFolder = "Assets/Prefabs/Structures/Anomalies";
    public const string InfoFolder = "Assets/Scripts/ObjectSystem/ObjectInfo/Anomalies";
    private const string MaterialPath = MaterialFolder + "/AnomalyVertexColor.mat";
    private const string RockChunkPath = "Assets/Scripts/ObjectSystem/ObjectInfo/Environment/RockChunk.asset";
    private const string GeneratorPath = "Assets/Prefabs/MainPrefabs/World/MapGenerator.prefab";
    private const string ListField = "chunkGenerationSettings.structurePresets";

    private readonly struct AnomalySpec
    {
        public readonly string Name;
        public readonly string VentName;
        public readonly AnomalyKind Kind;
        public readonly Vector2Int Grid;
        public readonly float Chance;
        public readonly float Integrity;
        public readonly float Strength;
        public readonly float Radius;
        public readonly float Secondary;
        public readonly Color Color;
        public readonly Color Accent;
        public readonly bool IncludeRockChips;
        public readonly DensityMaskAuthoring Mask;

        public AnomalySpec(string name, string ventName, AnomalyKind kind, Vector2Int grid, float chance, float integrity,
            float strength, float radius, float secondary, Color color, Color accent, bool includeRockChips, DensityMaskAuthoring mask)
        {
            Name = name;
            VentName = ventName;
            Kind = kind;
            Grid = grid;
            Chance = chance;
            Integrity = integrity;
            Strength = strength;
            Radius = radius;
            Secondary = secondary;
            Color = color;
            Accent = accent;
            IncludeRockChips = includeRockChips;
            Mask = mask;
        }
    }

    private static AnomalySpec[] Specs() => new[]
    {
        new AnomalySpec("SporeRift", "SporeRiftVent", AnomalyKind.SporeRift, new Vector2Int(8, 8), 0.010f, 0.85f,
            2.5f, 26f, 1.5f, new Color(0.36f, 0.42f, 0.34f, 1f), new Color(0.68f, 0.78f, 0.42f, 1f), false,
            new DensityMaskAuthoring { heightMin = 0.05f, heightMax = 0.75f, tempMin = 0.1f, tempMax = 0.9f, moistMin = 0.4f, moistMax = 1f, noiseScale = 0.01f }),
        new AnomalySpec("ThermalFissure", "ThermalFissureVent", AnomalyKind.ThermalFissure, new Vector2Int(8, 8), 0.008f, 0.90f,
            12f, 28f, 0.18f, new Color(0.28f, 0.24f, 0.22f, 1f), new Color(0.88f, 0.42f, 0.18f, 1f), false,
            new DensityMaskAuthoring { heightMin = 0.05f, heightMax = 0.85f, tempMin = 0f, tempMax = 1f, moistMin = 0f, moistMax = 0.8f, noiseScale = 0.01f }),
        new AnomalySpec("StormBald", "StormBaldCairn", AnomalyKind.StormBald, new Vector2Int(10, 10), 0.007f, 0.75f,
            0.45f, 44f, 0f, new Color(0.42f, 0.44f, 0.48f, 1f), new Color(0.64f, 0.72f, 0.88f, 1f), false,
            new DensityMaskAuthoring { heightMin = 0.25f, heightMax = 1f, tempMin = 0f, tempMax = 1f, moistMin = 0f, moistMax = 1f, noiseScale = 0.01f }),
        new AnomalySpec("MineralOutcrop", "MineralOutcropCore", AnomalyKind.MineralOutcrop, new Vector2Int(10, 10), 0.012f, 0.88f,
            0.35f, 30f, 0f, new Color(0.50f, 0.47f, 0.44f, 1f), new Color(0.76f, 0.72f, 0.62f, 1f), true,
            new DensityMaskAuthoring { heightMin = 0.1f, heightMax = 0.9f, tempMin = 0f, tempMax = 1f, moistMin = 0f, moistMax = 0.9f, noiseScale = 0.01f }),
    };

    [MenuItem(MenuPath)]
    public static void Create()
    {
        EnsureFolder("Assets/Meshes/Structures");
        EnsureFolder(MeshFolder);
        EnsureFolder("Assets/Material");
        EnsureFolder(MaterialFolder);
        EnsureFolder("Assets/Prefabs/Structures");
        EnsureFolder(PrefabFolder);
        EnsureFolder("Assets/Scripts/ObjectSystem/ObjectInfo/Anomalies");
        EnsureFolder(PresetFolder);

        Material mat = EnsureMaterial();
        var rockChunk = AssetDatabase.LoadAssetAtPath<ObjectInfo>(RockChunkPath);
        var createdPresets = new List<GenerationSettingsSO>();

        foreach (AnomalySpec spec in Specs())
        {
            Mesh mesh = EnsureMesh(spec);
            GameObject prefab = EnsurePrefab(spec.VentName, mesh, mat);
            ObjectInfo ventInfo = EnsureObjectInfo(spec, prefab);
            GenerationSettingsSO preset = EnsurePreset(spec, ventInfo, spec.IncludeRockChips ? rockChunk : null);
            createdPresets.Add(preset);
        }

        RegisterInMapGenerator(createdPresets);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Anomalies] configured {createdPresets.Count} anomaly presets under {PresetFolder}");
    }

    private static Material EnsureMaterial()
    {
        Material existing = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (existing != null) return existing;
        Material shared = ItemModelAssets.SharedMaterial();
        Material mat = shared != null ? Object.Instantiate(shared) : new Material(Shader.Find("Universal Render Pipeline/Lit"));
        mat.name = "AnomalyVertexColor";
        AssetDatabase.CreateAsset(mat, MaterialPath);
        return mat;
    }

    private static Mesh EnsureMesh(in AnomalySpec spec)
    {
        string path = $"{MeshFolder}/{spec.VentName}.mesh";
        Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing != null) return existing;

        const int sides = 8;
        float outerR = spec.Kind == AnomalyKind.StormBald ? 0.65f : 0.95f;
        float innerR = spec.Kind == AnomalyKind.MineralOutcrop ? 0.25f : 0.42f;
        float topY = spec.Kind == AnomalyKind.StormBald ? 1.55f : spec.Kind == AnomalyKind.MineralOutcrop ? 1.15f : 0.55f;
        float innerY = spec.Kind == AnomalyKind.ThermalFissure || spec.Kind == AnomalyKind.SporeRift ? 0.14f : topY;

        var verts = new Vector3[sides * 3 + 1];
        var cols = new Color[verts.Length];
        var tris = new int[sides * 15];

        for (int i = 0; i < sides; i++)
        {
            float a = Mathf.PI * 2f * i / sides;
            float jitter = 0.9f + 0.2f * Mathf.Sin(i * 2.3f + (int)spec.Kind);
            float c = Mathf.Cos(a);
            float s = Mathf.Sin(a);
            verts[i] = new Vector3(c * outerR * jitter, 0f, s * outerR * jitter);
            verts[sides + i] = new Vector3(c * (outerR * 0.72f) * jitter, topY * jitter, s * (outerR * 0.72f) * jitter);
            verts[sides * 2 + i] = new Vector3(c * innerR, innerY, s * innerR);
            cols[i] = spec.Color * 0.78f;
            cols[sides + i] = spec.Color;
            cols[sides * 2 + i] = spec.Accent;
        }
        verts[sides * 3] = new Vector3(0f, innerY * 0.6f, 0f);
        cols[sides * 3] = spec.Accent;

        int t = 0;
        for (int i = 0; i < sides; i++)
        {
            int n = (i + 1) % sides;
            tris[t++] = i; tris[t++] = n; tris[t++] = sides + n;
            tris[t++] = i; tris[t++] = sides + n; tris[t++] = sides + i;
            tris[t++] = sides + i; tris[t++] = sides + n; tris[t++] = sides * 2 + n;
            tris[t++] = sides + i; tris[t++] = sides * 2 + n; tris[t++] = sides * 2 + i;
            tris[t++] = sides * 2 + i; tris[t++] = sides * 2 + n; tris[t++] = sides * 3;
        }

        var mesh = new Mesh { name = spec.VentName };
        mesh.vertices = verts;
        mesh.colors = cols;
        mesh.triangles = tris;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    private static GameObject EnsurePrefab(string name, Mesh mesh, Material mat)
    {
        string path = $"{PrefabFolder}/{name}.prefab";
        GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (existing != null) return existing;

        var temp = new GameObject(name);
        temp.AddComponent<MeshFilter>().sharedMesh = mesh;
        temp.AddComponent<MeshRenderer>().sharedMaterial = mat;
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(temp, path);
        Object.DestroyImmediate(temp);
        return prefab;
    }

    private static ObjectInfo EnsureObjectInfo(in AnomalySpec spec, GameObject prefab)
    {
        string path = $"{InfoFolder}/{spec.VentName}.asset";
        ObjectInfo info = AssetDatabase.LoadAssetAtPath<ObjectInfo>(path);
        if (info == null)
        {
            info = ScriptableObject.CreateInstance<ObjectInfo>();
            AssetDatabase.CreateAsset(info, path);
        }

        var so = new SerializedObject(info);
        so.FindProperty("objectPrefab").objectReferenceValue = prefab;
        so.FindProperty("instanceType").enumValueIndex = (int)InstanceType.Static;
        so.FindProperty("behaviourType").enumValueIndex = (int)BehaviourType.None;
        so.FindProperty("placementKind").enumValueIndex = (int)PlacementKind.Surface2D;
        so.FindProperty("levels").intValue = 1;
        so.FindProperty("defaultAmount").intValue = 1;
        so.FindProperty("objectCanBurn").boolValue = false;
        so.FindProperty("collisionKind").enumValueIndex = (int)CollisionKind.Cylinder;
        so.FindProperty("collisionRadius").floatValue = 0.75f;
        so.FindProperty("collisionHeight").floatValue = 1.1f;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(info);
        return info;
    }

    private static GenerationSettingsSO EnsurePreset(in AnomalySpec spec, ObjectInfo ventInfo, ObjectInfo chipInfo)
    {
        string dir = $"{PresetFolder}/{spec.Name}";
        EnsureFolder(dir);

        TileRuleSO center = EnsureTile($"{dir}/Center.asset", ventInfo, 0, 1, 1);
        TileRuleSO empty = EnsureTile($"{dir}/Empty.asset", null, 8, 1, 1);
        TileRuleSO chip = chipInfo != null ? EnsureTile($"{dir}/Chip.asset", chipInfo, 4, 1, 3) : null;

        var tiles = new List<TileRuleSO> { center, empty };
        if (chip != null) tiles.Add(chip);

        string path = $"{dir}/{spec.Name}.asset";
        GenerationSettingsSO preset = AssetDatabase.LoadAssetAtPath<GenerationSettingsSO>(path);
        if (preset == null)
        {
            preset = ScriptableObject.CreateInstance<GenerationSettingsSO>();
            AssetDatabase.CreateAsset(preset, path);
        }

        var so = new SerializedObject(preset);
        so.FindProperty("gridSize").vector2IntValue = spec.Grid;
        var list = so.FindProperty("_availableTiles");
        list.arraySize = tiles.Count;
        for (int i = 0; i < tiles.Count; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = tiles[i];
        so.FindProperty("initialTile").objectReferenceValue = center;
        so.FindProperty("collapseOrder").enumValueIndex = (int)GenerationSettingsSO.CollapseOrder.Random;
        so.FindProperty("IsGreedyCollapse").boolValue = true;
        so.FindProperty("maxPropagationIterations").intValue = 12;
        so.FindProperty("maxStepIterations").intValue = 16;
        so.FindProperty("chunkChance").floatValue = spec.Chance;
        so.FindProperty("maxPerChunk").intValue = 1;
        so.FindProperty("siteAttempts").intValue = 4;
        so.FindProperty("maxHeightSpan").floatValue = 5f;
        so.FindProperty("integrity").floatValue = spec.Integrity;
        so.FindProperty("standsWhole").boolValue = false;
        so.FindProperty("anomalyKind").enumValueIndex = (int)spec.Kind;
        so.FindProperty("anomalyStrength").floatValue = spec.Strength;
        so.FindProperty("anomalyRadius").floatValue = spec.Radius;
        so.FindProperty("anomalySecondary").floatValue = spec.Secondary;

        SerializedProperty mask = so.FindProperty("mask");
        mask.FindPropertyRelative("heightMin").floatValue = spec.Mask.heightMin;
        mask.FindPropertyRelative("heightMax").floatValue = spec.Mask.heightMax;
        mask.FindPropertyRelative("tempMin").floatValue = spec.Mask.tempMin;
        mask.FindPropertyRelative("tempMax").floatValue = spec.Mask.tempMax;
        mask.FindPropertyRelative("moistMin").floatValue = spec.Mask.moistMin;
        mask.FindPropertyRelative("moistMax").floatValue = spec.Mask.moistMax;
        mask.FindPropertyRelative("noiseScale").floatValue = spec.Mask.noiseScale;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(preset);
        return preset;
    }

    private static TileRuleSO EnsureTile(string path, ObjectInfo info, int weight, int minStack, int maxStack)
    {
        TileRuleSO tile = AssetDatabase.LoadAssetAtPath<TileRuleSO>(path);
        if (tile == null)
        {
            tile = ScriptableObject.CreateInstance<TileRuleSO>();
            AssetDatabase.CreateAsset(tile, path);
        }
        var so = new SerializedObject(tile);
        so.FindProperty("objectInfo").objectReferenceValue = info;
        so.FindProperty("weight").intValue = weight;
        so.FindProperty("minStack").intValue = minStack;
        so.FindProperty("maxStack").intValue = maxStack;
        so.FindProperty("fillCell").boolValue = false;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(tile);
        return tile;
    }

    private static void RegisterInMapGenerator(List<GenerationSettingsSO> presets)
    {
        GameObject prefab = PrefabUtility.LoadPrefabContents(GeneratorPath);
        if (prefab == null)
        {
            Debug.LogWarning($"[Anomalies] MapGenerator prefab not found at {GeneratorPath}");
            return;
        }
        try
        {
            var gen = prefab.GetComponent<MapGenerator>();
            if (gen == null) return;
            var so = new SerializedObject(gen);
            var list = so.FindProperty(ListField);
            if (list == null) return;

            bool changed = false;
            foreach (GenerationSettingsSO preset in presets)
            {
                bool found = false;
                for (int i = 0; i < list.arraySize; i++)
                {
                    if (list.GetArrayElementAtIndex(i).objectReferenceValue == preset) { found = true; break; }
                }
                if (found) continue;
                int idx = list.arraySize;
                list.InsertArrayElementAtIndex(idx);
                list.GetArrayElementAtIndex(idx).objectReferenceValue = preset;
                changed = true;
            }
            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(prefab, GeneratorPath);
            }
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(prefab);
        }
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int slash = path.LastIndexOf('/');
        EnsureFolder(path.Substring(0, slash));
        AssetDatabase.CreateFolder(path.Substring(0, slash), path.Substring(slash + 1));
    }
}
#endif
