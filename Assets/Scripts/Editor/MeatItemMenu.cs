using System;
using System.Collections.Generic;
using System.IO;
using TheRavine.Editor;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using UnityEditor;
using UnityEngine;

// Creates and wires the Meat item for Corpse.asset so players and agents share pickup, carry, crafting, and spoilage rules.
// Uses an imported CC0 model under Assets/Meshes/Items/Meat/ when present; otherwise builds a compact low-poly vertex-colored slab.
// Rerunning leaves existing asset GUIDs and hand-tuned material vectors unchanged.
public static class MeatItemMenu
{
    public const string MenuPath = "Tools/TheRavine/Setup/World Objects/Create Meat Item";
    public const string MeatId = "Meat";
    public const string ItemPath = "Assets/Scripts/ScriptableData/Item/ItemInfo/Meat.asset";
    public const string MeshPath = ItemModelAssets.MeshFolder + "/Meat.mesh";
    public const string ImportFolder = ItemModelAssets.MeshFolder + "/Meat";
    public const int StackSize = 4;

    private const string Tag = "[Meat]";
    private const float MeatWeight = 1f;
    private const float MaxFootprint = MapGenerator.TerrainScale;
    private static readonly Color LeanColor = new(0.66f, 0.16f, 0.15f, 0f);
    private static readonly Color DarkColor = new(0.42f, 0.08f, 0.09f, 0f);
    private static readonly Color FatColor = new(0.92f, 0.84f, 0.72f, 0f);
    private static readonly Color BoneColor = new(0.90f, 0.87f, 0.78f, 0f);

    // Weighted on bioactivity, energy, and binding so meat combines with bark/mushrooms into Ration (recipe 1).
    private static readonly MaterialVector DefaultMaterial = new(0.08f, 0.28f, 0.38f, 0.02f, 0.72f, 0.26f);

    private static readonly string[] ModelExtensions = { ".fbx", ".glb", ".gltf" };

    [MenuItem(MenuPath)]
    public static void Create()
    {
        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        if (db.ItemDatabases.Length != 1 || db.Registries.Length != 1)
        {
            Debug.LogError($"{Tag} expected one DataItems and one ObjectInfoRegistry, found {db.ItemDatabases.Length} and {db.Registries.Length}");
            return;
        }

        ObjectInfo corpse = FindCorpse(db);
        if (corpse == null)
        {
            Debug.LogError($"{Tag} no Corpse ObjectInfo (FoodKind.Meat) found in registry");
            return;
        }

        RemainsMenu.EnsureFolder("Assets/Meshes", "Items");
        Material material = ItemModelAssets.SharedMaterial();
        Mesh mesh = BuildOrImportMesh();
        GameObject itemPrefab = EnsureMeatPrefab(mesh, material);

        bool changed = false;
        InventoryItemInfo item = SolidBlockTool.FindItem(db, MeatId)
            ?? SolidBlockTool.LoadOrCreateAsset<InventoryItemInfo>(ItemPath, ref changed);
        changed |= ApplyItem(item, corpse, itemPrefab);

        DataItems database = db.ItemDatabases[0];
        if (!database.data.Contains(item))
        {
            ItemPipelineValidator.AddToItemDatabase(database, item);
            changed = true;
        }

        changed |= ApplyCorpseInfo(corpse, item);

        ObjectInfoRegistry registry = db.Registries[0];
        if (!registry.objectInfos.Contains(corpse))
        {
            ItemPipelineValidator.AddToRegistry(registry, corpse);
            changed = true;
        }
        if (corpse.Id == ObjectInfoRegistry.NoneId)
        {
            registry.EditorAssignMissingIds();
            changed = true;
        }

        AssetDatabase.SaveAssets();
        registry.Rebuild();

        if (!registry.TryGetIdByPrefab(item.prefab, out int resolvedId) || registry.Get(resolvedId) != corpse)
            Debug.LogError($"{Tag} item prefab of {MeatId} does not resolve to {corpse.name}", corpse);
        else
            Debug.Log($"{Tag} {(changed ? "created or updated" : "already up to date")}: item {item.id}, object {corpse.name} (id {corpse.Id})", corpse);

        ItemPipelineValidator.Run(false);
    }

    private static ObjectInfo FindCorpse(ItemPipelineValidator.Database db)
    {
        for (int i = 0; i < db.Infos.Length; i++)
        {
            ObjectInfo info = db.Infos[i];
            if (info != null && info.name == "Corpse" && info.IsFood && info.FoodKind == FoodKind.Meat) return info;
        }
        for (int i = 0; i < db.Infos.Length; i++)
        {
            ObjectInfo info = db.Infos[i];
            if (info != null && info.IsFood && info.FoodKind == FoodKind.Meat) return info;
        }
        return null;
    }

    private static bool ApplyItem(InventoryItemInfo item, ObjectInfo corpse, GameObject iconPrefab)
    {
        bool missingIcon = item.spriteIcon == null || ItemPipelineStubs.IsStub(item.spriteIcon);
        bool missingInfo = item.infoSprite == null || ItemPipelineStubs.IsStub(item.infoSprite);
        Sprite icon = missingIcon || missingInfo ? ItemIconBaker.Bake(MeatId, iconPrefab) : null;

        var so = new SerializedObject(item);
        so.FindProperty("_id").stringValue = MeatId;
        so.FindProperty("_isPlaceable").boolValue = true;
        so.FindProperty("_maxItemsInInventorySlot").intValue = StackSize;
        so.FindProperty("_prefab").objectReferenceValue = corpse.ObjectPrefab != null ? corpse.ObjectPrefab : iconPrefab;
        SolidBlockTool.SetIfEmpty(so.FindProperty("_title"), MeatId);
        SolidBlockTool.SetIfEmpty(so.FindProperty("_description"), "Raw flesh cut from a fallen creature. Feeds well while fresh and spoils back into the soil.");
        if (missingIcon && icon != null) so.FindProperty("_spriteIcon").objectReferenceValue = icon;
        if (missingInfo && icon != null) so.FindProperty("_infoSprite").objectReferenceValue = icon;
        return SolidBlockTool.Commit(so, item);
    }

    private static bool ApplyCorpseInfo(ObjectInfo corpse, InventoryItemInfo item)
    {
        var so = new SerializedObject(corpse);
        so.FindProperty("instanceType").enumValueIndex = (int)InstanceType.Interactable;
        so.FindProperty("defaultAmount").intValue = 1;
        so.FindProperty("inventoryItemInfo").objectReferenceValue = item;
        so.FindProperty("isFood").boolValue = true;
        so.FindProperty("foodKind").enumValueIndex = (int)FoodKind.Meat;
        if (so.FindProperty("weight").floatValue <= 0f) so.FindProperty("weight").floatValue = MeatWeight;
        if (so.FindProperty("yieldMul").floatValue <= 0f) so.FindProperty("yieldMul").floatValue = 1f;
        bool changed = SolidBlockTool.Commit(so, corpse);
        changed |= ThingTool.WriteMaterial(corpse, in DefaultMaterial);
        return changed;
    }

    private static GameObject EnsureMeatPrefab(Mesh mesh, Material material)
    {
        string path = ThingTool.PrefabPath(MeatId);
        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (existing != null)
        {
            GameObject contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Transform view = contents.transform.Find("View") ?? contents.transform;
                var filter = view.GetComponent<MeshFilter>() ?? view.gameObject.AddComponent<MeshFilter>();
                var renderer = view.GetComponent<MeshRenderer>() ?? view.gameObject.AddComponent<MeshRenderer>();
                if (filter.sharedMesh != mesh || renderer.sharedMaterial != material)
                {
                    filter.sharedMesh = mesh;
                    renderer.sharedMaterial = material;
                    PrefabUtility.SaveAsPrefabAsset(contents, path);
                }
            }
            finally { PrefabUtility.UnloadPrefabContents(contents); }
            return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        var root = new GameObject(MeatId);
        var child = new GameObject("View");
        child.transform.SetParent(root.transform, false);
        child.AddComponent<MeshFilter>().sharedMesh = mesh;
        child.AddComponent<MeshRenderer>().sharedMaterial = material;
        return ThingTool.Save(root, MeatId);
    }

    private static Mesh BuildOrImportMesh()
    {
        Mesh built = TryImportNormalizedMesh() ?? BuildProceduralMeatMesh();
        built.name = MeatId;

        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(built, MeshPath);
            return built;
        }

        EditorUtility.CopySerialized(built, existing);
        EditorUtility.SetDirty(existing);
        UnityEngine.Object.DestroyImmediate(built);
        return existing;
    }

    private static Mesh TryImportNormalizedMesh()
    {
        if (!AssetDatabase.IsValidFolder(ImportFolder)) return null;
        string[] files = Directory.GetFiles(ImportFolder);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < files.Length; i++)
        {
            string ext = Path.GetExtension(files[i]).ToLowerInvariant();
            if (Array.IndexOf(ModelExtensions, ext) < 0) continue;

            string assetPath = files[i].Replace('\\', '/');
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            for (int a = 0; a < assets.Length; a++)
            {
                if (assets[a] is not Mesh source || source.vertexCount == 0) continue;
                return NormalizeMesh(source);
            }
        }
        return null;
    }

    private static Mesh NormalizeMesh(Mesh source)
    {
        var copy = UnityEngine.Object.Instantiate(source);
        Vector3[] verts = copy.vertices;
        Bounds bounds = new(verts[0], Vector3.zero);
        for (int i = 1; i < verts.Length; i++) bounds.Encapsulate(verts[i]);

        float footprint = Mathf.Max(bounds.size.x, bounds.size.z);
        float maxSpan = MaxFootprint * 0.65f;
        float scale = footprint > 1e-4f ? Mathf.Min(1f, maxSpan / footprint) : 1f;
        Vector3 pivotOffset = new(-bounds.center.x, -bounds.min.y, -bounds.center.z);
        for (int i = 0; i < verts.Length; i++) verts[i] = (verts[i] + pivotOffset) * scale;
        copy.vertices = verts;

        if (copy.colors == null || copy.colors.Length != copy.vertexCount)
        {
            Color tint = ToSpace(LeanColor);
            var colors = new Color[copy.vertexCount];
            Array.Fill(colors, tint);
            copy.colors = colors;
        }
        else if (PlayerSettings.colorSpace == ColorSpace.Linear)
        {
            Color[] colors = copy.colors;
            for (int i = 0; i < colors.Length; i++)
            {
                Color c = colors[i];
                c.a = 0f;
                colors[i] = c;
            }
            copy.colors = colors;
        }

        copy.RecalculateNormals();
        copy.RecalculateBounds();
        return copy;
    }

    // Low-poly slab of meat with fat rim and central bone, bottom-center pivot, footprint <= 1 terrain cell.
    private static Mesh BuildProceduralMeatMesh()
    {
        const int sides = 10;
        const float radiusX = 0.56f;
        const float radiusZ = 0.42f;
        const float height = 0.34f;
        const float boneRadius = 0.12f;

        var verts = new List<Vector3>();
        var colors = new List<Color>();
        var tris = new List<int>();

        Vector3 RingPoint(int i, float scale, float y)
        {
            float a = i * Mathf.PI * 2f / sides;
            float wobble = 1f + 0.1f * Mathf.Cos(a * 2f + 0.5f) + 0.08f * Mathf.Sin(a * 3f - 0.6f);
            return new Vector3(Mathf.Cos(a) * radiusX * wobble * scale, y, Mathf.Sin(a) * radiusZ * wobble * scale);
        }

        int Add(Vector3 p, Color srgb)
        {
            verts.Add(p);
            colors.Add(ToSpace(srgb));
            return verts.Count - 1;
        }

        void Quad(int a, int b, int c, int d)
        {
            tris.Add(a); tris.Add(b); tris.Add(c);
            tris.Add(a); tris.Add(c); tris.Add(d);
        }

        int bottomCenter = Add(Vector3.zero, DarkColor);
        int topCenter = Add(new Vector3(-0.08f, height + 0.03f, -0.04f), BoneColor);

        int[] bottomRing = new int[sides];
        int[] midRing = new int[sides];
        int[] topOuter = new int[sides];
        int[] topInner = new int[sides];

        for (int i = 0; i < sides; i++)
        {
            Color sideTint = i % 3 == 0 ? FatColor : Color.Lerp(DarkColor, LeanColor, 0.55f);
            bottomRing[i] = Add(RingPoint(i, 0.9f, 0f), DarkColor);
            midRing[i] = Add(RingPoint(i, 1.0f, height * 0.55f), sideTint);
            topOuter[i] = Add(RingPoint(i, 0.94f, height), FatColor);

            float a = i * Mathf.PI * 2f / sides;
            Vector3 inner = new(-0.08f + Mathf.Cos(a) * boneRadius, height + 0.03f, -0.04f + Mathf.Sin(a) * boneRadius);
            topInner[i] = Add(inner, LeanColor);
        }

        for (int i = 0; i < sides; i++)
        {
            int next = (i + 1) % sides;
            // Bottom cap (facing -Y)
            tris.Add(bottomCenter); tris.Add(bottomRing[i]); tris.Add(bottomRing[next]);
            // Side walls
            Quad(bottomRing[i], midRing[i], midRing[next], bottomRing[next]);
            Quad(midRing[i], topOuter[i], topOuter[next], midRing[next]);
            // Top meat face
            Quad(topOuter[i], topInner[i], topInner[next], topOuter[next]);
            // Bone cap
            tris.Add(topCenter); tris.Add(topInner[next]); tris.Add(topInner[i]);
        }

        var mesh = new Mesh { name = MeatId };
        mesh.SetVertices(verts);
        mesh.SetColors(colors);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Color ToSpace(Color srgb)
    {
        Color c = PlayerSettings.colorSpace == ColorSpace.Linear ? srgb.linear : srgb;
        c.a = 0f;
        return c;
    }
}
