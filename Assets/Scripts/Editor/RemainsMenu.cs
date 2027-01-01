using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// Bakes the meshes of stumps, fallen trunks, meat and saplings and puts them on the existing prefabs in place of the sprites.
// Prefab ids, object infos and colliders stay as they are; a rerun rebuilds the meshes in place.
public static class RemainsMenu
{
    public const string MenuPath = "Tools/TheRavine/Setup/World Objects/Build Stumps, Logs, Meat and Saplings";
    public const string MeshFolder = "Assets/Meshes/Remains";
    public const string MaterialFolder = "Assets/Material/Remains";

    internal const string ShaderName = "The Ravine/Objects/Remains";
    private const string BirchBark = "Assets/Sprites/Textures/Birch1 1.png";
    private const string SpruceBark = "Assets/Sprites/Textures/Spruce 1.png";
    private const string BirchLeaves = "Assets/Sprites/Textures/Birch1 2.png";
    private const string SpruceLeaves = "Assets/Sprites/Textures/Spruce 2.png";
    private const string Structs = "Assets/Prefabs/Structs";
    private const string Tag = "[Remains]";
    private const int TrunkVariants = 4;
    private const float MeatGloss = 0.35f;
    private const float LeafTranslucency = 0.5f;

    // Size on screen in pixels under which the second and the third level of detail take over.
    private static readonly Vector2 StumpPixels = new(110f, 45f);
    private static readonly Vector2 LogPixels = new(420f, 170f);
    private static readonly Vector2 SaplingPixels = new(100f, 40f);
    private static readonly Vector2 MeatPixels = new(50f, 22f);

    [MenuItem(MenuPath)]
    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning($"{Tag} not available in play mode");
            return;
        }

        Shader shader = Shader.Find(ShaderName);
        if (shader == null)
        {
            Debug.LogError($"{Tag} shader {ShaderName} not found");
            return;
        }

        EnsureFolder("Assets/Meshes", "Remains");
        EnsureFolder("Assets/Material", "Remains");
        Material birch = LoadMaterial("BirchDeadwood", shader, BirchBark, 0f);
        Material spruce = LoadMaterial("SpruceDeadwood", shader, SpruceBark, 0f);
        Material meat = LoadMaterial("Meat", shader, null, MeatGloss);

        BuildTrunks(RemainsMeshBuilder.Species.Birch, birch, "birch/STUMP", "birch/DEAD_BIRCH");
        BuildSaplings(RemainsMeshBuilder.Species.Birch, LoadFoliage("BirchSapling", shader, BirchLeaves), "birch/BIRCH_SAPLING");
        BuildTrunks(RemainsMeshBuilder.Species.Spruce, spruce, "spruce/SPRUSE_STUMP", "spruce/DEAD_SPRUCE");
        BuildSaplings(RemainsMeshBuilder.Species.Spruce, LoadFoliage("SpruceSapling", shader, SpruceLeaves), "spruce/SPRUCE_SAPLING");

        var cuts = (RemainsMeshBuilder.Cut[])System.Enum.GetValues(typeof(RemainsMeshBuilder.Cut));
        var meats = new Mesh[cuts.Length];
        for (int i = 0; i < cuts.Length; i++)
        {
            RemainsMeshBuilder.Cut cut = cuts[i];
            meats[i] = SaveMesh($"Meat{cut}", lod => RemainsMeshBuilder.Meat(cut, lod), MeatPixels);
        }
        FitPrefab("Corpse/Corpse", meats, meat, new Vector2(1f, 0.8f));

        AssetDatabase.SaveAssets();
        Debug.Log($"{Tag} meshes are in {MeshFolder}, the prefabs of stumps, dead trees, saplings and the corpse use them");
    }

    private static void BuildTrunks(RemainsMeshBuilder.Species species, Material material, string stumpPrefab, string logPrefab)
    {
        var stumps = new Mesh[TrunkVariants];
        var logs = new Mesh[TrunkVariants];
        for (int i = 0; i < TrunkVariants; i++)
        {
            int seed = i + 1;
            stumps[i] = SaveMesh($"{species}Stump{i}", lod => RemainsMeshBuilder.Stump(species, seed, lod), StumpPixels);
            logs[i] = SaveMesh($"{species}Log{i}", lod => RemainsMeshBuilder.Log(species, seed, lod), LogPixels);
        }
        FitPrefab(stumpPrefab, stumps, material, Vector2.zero);
        FitPrefab(logPrefab, logs, material, new Vector2(RemainsMeshBuilder.LogLength * 0.4f, 0f));
    }

    private static void BuildSaplings(RemainsMeshBuilder.Species species, Material material, string prefab)
    {
        var saplings = new Mesh[TrunkVariants];
        for (int i = 0; i < TrunkVariants; i++)
        {
            int seed = i + 1;
            saplings[i] = SaveMesh($"{species}Sapling{i}", lod => RemainsMeshBuilder.Sapling(species, seed, lod), SaplingPixels);
        }
        FitPrefab(prefab, saplings, material, Vector2.zero);
    }

    internal static Mesh SaveMesh(string name, System.Func<int, RemainsMeshBuilder.Surface> build, Vector2 pixels,
        string folder = MeshFolder, float? gloss = null)
    {
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var colors = new List<Color>();
        var triangles = new List<int>();
        var ranges = new MeshLodRange[RemainsMeshBuilder.LodCount];
        bool linear = PlayerSettings.colorSpace == ColorSpace.Linear;

        for (int lod = 0; lod < ranges.Length; lod++)
        {
            RemainsMeshBuilder.Surface surface = build(lod);
            int baseVertex = vertices.Count;
            ranges[lod] = new MeshLodRange((uint)triangles.Count, (uint)surface.Triangles.Count);
            vertices.AddRange(surface.Vertices);
            normals.AddRange(surface.Normals);
            uvs.AddRange(surface.Uvs);
            for (int i = 0; i < surface.Colors.Count; i++)
            {
                Color color = linear ? surface.Colors[i].linear : surface.Colors[i];
                if (gloss.HasValue) color.a = gloss.Value;
                colors.Add(color);
            }
            for (int i = 0; i < surface.Triangles.Count; i++) triangles.Add(surface.Triangles[i] + baseVertex);
        }

        var mesh = new Mesh { name = name };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetColors(colors);
        mesh.SetTriangles(triangles, 0);
        mesh.lodCount = ranges.Length;
        for (int lod = 0; lod < ranges.Length; lod++) mesh.SetLod(0, lod, ranges[lod]);
        mesh.lodSelectionCurve = CurveFor(pixels);
        mesh.RecalculateBounds();

        string path = $"{folder}/{name}.mesh";
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        EditorUtility.CopySerialized(mesh, existing);
        EditorUtility.SetDirty(existing);
        Object.DestroyImmediate(mesh);
        return existing;
    }

    // Unity picks level = bias - slope * log2(pixels across the bounds); the curve passes level 1 and 2 at the given sizes.
    private static Mesh.LodSelectionCurve CurveFor(Vector2 pixels)
    {
        float slope = 1f / Mathf.Log(pixels.x / pixels.y, 2f);
        return new Mesh.LodSelectionCurve(slope, 1f + slope * Mathf.Log(pixels.x, 2f));
    }

    internal static Material LoadMaterial(string name, Shader shader, string texturePath, float gloss)
    {
        string path = $"{MaterialFolder}/{name}.mat";
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null) return existing;

        var material = new Material(shader);
        if (texturePath != null)
        {
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            if (texture == null) Debug.LogError($"{Tag} {texturePath} not found, {name} stays without bark");
            material.SetTexture("_BaseMap", texture);
        }
        material.SetFloat("_Gloss", gloss);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    // Two-sided cards cut by the alpha of the foliage texture; an existing material keeps what was tuned by hand.
    private static Material LoadFoliage(string name, Shader shader, string texturePath)
    {
        bool isNew = AssetDatabase.LoadAssetAtPath<Material>($"{MaterialFolder}/{name}.mat") == null;
        Material material = LoadMaterial(name, shader, texturePath, 0f);
        if (!isNew) return material;

        material.SetFloat("_AlphaClip", 1f);
        material.EnableKeyword("_ALPHATEST_ON");
        material.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
        material.SetFloat("_Translucency", LeafTranslucency);
        material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
        EditorUtility.SetDirty(material);
        return material;
    }

    private static void FitPrefab(string name, Mesh[] variants, Material material, Vector2 reach)
    {
        string path = $"{Structs}/{name}.prefab";
        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
        {
            Debug.LogError($"{Tag} {path} not found");
            return;
        }

        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            foreach (SpriteRenderer sprite in root.GetComponentsInChildren<SpriteRenderer>(true)) Object.DestroyImmediate(sprite);

            // The capsule of a dead tree sits on its child, so it turns together with the trunk.
            Transform view = root.transform.childCount > 0 ? root.transform.GetChild(0) : null;
            if (view == null)
            {
                view = new GameObject("View").transform;
                view.SetParent(root.transform, false);
            }
            root.transform.localScale = Vector3.one;

            var filter = GetOrAdd<MeshFilter>(view.gameObject);
            filter.sharedMesh = variants[0];
            GetOrAdd<MeshRenderer>(view.gameObject).sharedMaterial = material;

            var so = new SerializedObject(GetOrAdd<RemainsPlacer>(root));
            SerializedProperty meshes = so.FindProperty("variants");
            meshes.arraySize = variants.Length;
            for (int i = 0; i < variants.Length; i++) meshes.GetArrayElementAtIndex(i).objectReferenceValue = variants[i];
            so.FindProperty("filter").objectReferenceValue = filter;
            so.FindProperty("reach").vector2Value = reach;
            so.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static T GetOrAdd<T>(GameObject target) where T : Component =>
        target.TryGetComponent(out T component) ? component : target.AddComponent<T>();

    internal static void EnsureFolder(string parent, string name)
    {
        if (!AssetDatabase.IsValidFolder($"{parent}/{name}")) AssetDatabase.CreateFolder(parent, name);
    }
}
