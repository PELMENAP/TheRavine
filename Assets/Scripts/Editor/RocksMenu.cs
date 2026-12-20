using UnityEditor;
using UnityEngine;
using TheRavine.Generator;
using TheRavine.ObjectControl;

// Writes the rocks of the world: loose pebbles and stones, a rock mass block, spawn profiles and outcrop presets.
// Sizes are widths in world units, 1, 2, 4, 8, 16, 32 and 60, and the count per 100 x 100 units falls by exp(-Falloff) from size to size.
// Pebbles and stones are single objects a body can lift; the larger sizes are outcrops stacked from rock mass blocks by the structure generator,
// because the collision of one object reaches only a few cells (ObstacleQuery.MaxCellReach). The meshes are placeholder spheres and a cube.
// A run only fills what is missing or empty, so a model put into a prefab stays and a second run changes nothing.
public static class RocksMenu
{
    public const string MenuPath = "Tools/Ravine/World/Create Rocks";
    public const string Folder = "Assets/Prefabs/Rocks";
    public const string ObjectFolder = ItemPipelineValidator.DefaultInfoFolder + "/Environment/Rocks";
    public const string ProfileFolder = "Assets/Scripts/ObjectSystem/Map/WorldGeneration/ObjectGenerator/SpawnProfiles";
    public const float Falloff = 1.1f;
    public const float PebblesPerHundred = 90f;
    private const string Tag = "[Rocks]";
    private const int StackSize = 100;
    private const int PoolSize = 32;
    private static readonly Color RockColor = new(0.5f, 0.5f, 0.52f, 1f);

    private readonly struct Rock
    {
        public readonly string Id;
        public readonly float Size;
        public readonly int Rank;

        public Rock(string id, float size, int rank)
        {
            Id = id;
            Size = size;
            Rank = rank;
        }

        public string PrefabPath => Folder + "/" + Id + ".prefab";
        public string ItemPath => SolidBlockTool.ItemFolder + "/" + Id + ".asset";
        public string ObjectPath => ObjectFolder + "/" + Id + ".asset";
        public string ProfilePath => ProfileFolder + "/" + Id + "SpawnProfile.asset";
        public float Density => PebblesPerHundred * Mathf.Exp(-Falloff * Rank);
    }

    private static readonly Rock[] Rocks = { new("Pebble", 1f, 0), new("Stone", 2f, 1) };

    // The count per chunk of the first outcrop class, from the same law as the loose stones.
    private static float FirstOutcropPerChunk
    {
        get
        {
            float chunk = MapGenerator.chunkSize / 100f;
            return PebblesPerHundred * chunk * chunk * Mathf.Exp(-Falloff * Rocks.Length);
        }
    }

    [MenuItem(MenuPath)]
    public static void Create()
    {
        SolidBlockTool.Create(new[] { new SolidBlockTool.BlockSize("RockMass", new Vector3Int(2, 2, 2)) });

        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        if (db.ItemDatabases.Length != 1 || db.Registries.Length != 1)
        {
            Debug.LogError($"{Tag} expected exactly one DataItems and one ObjectInfoRegistry, found {db.ItemDatabases.Length} and {db.Registries.Length}");
            return;
        }

        EnsureFolder(Folder);
        EnsureFolder(ObjectFolder);
        bool written = false;
        Material material = SolidBlockTool.LoadOrCreate(Folder + "/Rock.mat", CreateMaterial, ref written);
        Sprite icon = SolidBlockTool.LoadOrCreate(Folder + "/RockIcon.png", () => SolidBlockTool.CreateIcon(Folder + "/RockIcon.png"), ref written);

        foreach (Rock rock in Rocks)
        {
            if (!CreateRock(rock, material, icon)) return;
            db = ItemPipelineValidator.Load();
        }

        AssetDatabase.SaveAssets();
        db = ItemPipelineValidator.Load();
        db.Registries[0].Rebuild();

        foreach (Rock rock in Rocks)
            if (!CreateProfile(rock, db)) return;
        AssetDatabase.SaveAssets();

        var outcrops = StructurePresetsMenu.WriteOutcrops(FirstOutcropPerChunk, Falloff);
        if (outcrops == null) return;
        Debug.Log($"{Tag} {Rocks.Length} loose rocks, a rock mass block and {outcrops.Count} outcrop presets written");
    }

    private static bool CreateRock(Rock rock, Material material, Sprite icon)
    {
        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        bool changed = false;
        GameObject prefab = SolidBlockTool.LoadOrCreate(rock.PrefabPath, () => CreatePrefab(rock, material), ref changed);

        InventoryItemInfo item = SolidBlockTool.FindItem(db, rock.Id) ?? SolidBlockTool.LoadOrCreateAsset<InventoryItemInfo>(rock.ItemPath, ref changed);
        changed |= ApplyItem(item, rock, prefab, icon);

        ObjectInfo info = SolidBlockTool.FindInfo(db, item) ?? SolidBlockTool.LoadOrCreateAsset<ObjectInfo>(rock.ObjectPath, ref changed);
        changed |= ApplyInfo(info, rock, prefab, item);

        ObjectInfoRegistry registry = db.Registries[0];
        DataItems items = db.ItemDatabases[0];
        if (!items.data.Contains(item))
        {
            ItemPipelineValidator.AddToItemDatabase(items, item);
            changed = true;
        }
        if (!registry.objectInfos.Contains(info))
        {
            ItemPipelineValidator.AddToRegistry(registry, info);
            changed = true;
        }
        if (info.Id == ObjectInfoRegistry.NoneId)
        {
            registry.EditorAssignMissingIds();
            changed = true;
        }

        if (changed) AssetDatabase.SaveAssets();
        registry.Rebuild();
        if (!registry.TryGetIdByPrefab(item.prefab, out int id) || registry.Get(id) != info)
        {
            Debug.LogError($"{Tag} item prefab of {rock.Id} does not resolve to the object, placement will fail", info);
            return false;
        }
        return true;
    }

    private static bool ApplyItem(InventoryItemInfo item, Rock rock, GameObject prefab, Sprite icon)
    {
        var so = new SerializedObject(item);
        so.FindProperty("_id").stringValue = rock.Id;
        so.FindProperty("_isPlaceable").boolValue = true;
        so.FindProperty("_maxItemsInInventorySlot").intValue = StackSize;
        so.FindProperty("_prefab").objectReferenceValue = prefab;
        SolidBlockTool.SetIfEmpty(so.FindProperty("_title"), rock.Id);
        SolidBlockTool.SetIfEmpty(so.FindProperty("_description"), $"A loose rock {rock.Size} units wide.");
        SerializedProperty sprite = so.FindProperty("_spriteIcon");
        if (sprite.objectReferenceValue == null) sprite.objectReferenceValue = icon;
        SerializedProperty infoSprite = so.FindProperty("_infoSprite");
        if (infoSprite.objectReferenceValue == null) infoSprite.objectReferenceValue = icon;
        return SolidBlockTool.Commit(so, item);
    }

    private static bool ApplyInfo(ObjectInfo info, Rock rock, GameObject prefab, InventoryItemInfo item)
    {
        var so = new SerializedObject(info);
        so.FindProperty("objectPrefab").objectReferenceValue = prefab;
        so.FindProperty("inventoryItemInfo").objectReferenceValue = item;
        so.FindProperty("instanceType").enumValueIndex = (int)InstanceType.Interactable;
        so.FindProperty("behaviourType").enumValueIndex = (int)BehaviourType.None;
        so.FindProperty("placementKind").enumValueIndex = (int)PlacementKind.Surface2D;
        so.FindProperty("levels").intValue = 1;
        so.FindProperty("additionalOccupiedCells").arraySize = 0;
        so.FindProperty("buildGrid").boolValue = false;
        so.FindProperty("defaultAmount").intValue = 1;
        so.FindProperty("initialPoolSize").intValue = PoolSize;
        so.FindProperty("visibleRings").intValue = 2;
        so.FindProperty("collisionKind").enumValueIndex = (int)CollisionKind.Cylinder;
        so.FindProperty("collisionRadius").floatValue = 0.5f * rock.Size;
        so.FindProperty("collisionHeight").floatValue = rock.Size;
        so.FindProperty("objectCanBurn").boolValue = false;
        so.FindProperty("stoneSize").floatValue = rock.Size;
        return SolidBlockTool.Commit(so, info);
    }

    private static bool CreateProfile(Rock rock, ItemPipelineValidator.Database db)
    {
        ObjectInfo info = SolidBlockTool.FindInfo(db, SolidBlockTool.FindItem(db, rock.Id));
        if (info == null)
        {
            Debug.LogError($"{Tag} object of {rock.Id} not found, no spawn profile written");
            return false;
        }

        bool created = false;
        var profile = SolidBlockTool.LoadOrCreateAsset<ObjectSpawnProfileSO>(rock.ProfilePath, ref created);
        var so = new SerializedObject(profile);
        so.FindProperty("layer").enumValueIndex = (int)SpawnLayer.Resources;
        so.FindProperty("density").floatValue = rock.Density;
        so.FindProperty("minDistance").floatValue = 2f;
        so.FindProperty("objectInfo").objectReferenceValue = info;
        SerializedProperty mask = so.FindProperty("mask");
        mask.FindPropertyRelative("heightMin").floatValue = 0.05f;
        mask.FindPropertyRelative("heightMax").floatValue = 0.95f;
        mask.FindPropertyRelative("tempMin").floatValue = 0f;
        mask.FindPropertyRelative("tempMax").floatValue = 1f;
        mask.FindPropertyRelative("moistMin").floatValue = 0f;
        mask.FindPropertyRelative("moistMax").floatValue = 1f;
        mask.FindPropertyRelative("noiseScale").floatValue = 0.01f;
        SerializedProperty clusters = so.FindProperty("clusters");
        clusters.FindPropertyRelative("useClusters").boolValue = true;
        clusters.FindPropertyRelative("clusterCount").intValue = 6;
        clusters.FindPropertyRelative("clusterSize").intValue = 8;
        clusters.FindPropertyRelative("clusterRadius").floatValue = 10f;
        SolidBlockTool.Commit(so, profile);

        MapGenerator[] generators = ItemPipelineValidator.LoadGenerators();
        if (generators.Length != 1)
        {
            Debug.LogError($"{Tag} expected one MapGenerator prefab, found {generators.Length}; {rock.Id} profile written but not listed");
            return false;
        }
        if (!Listed(generators[0], profile)) ItemPipelineValidator.AddToGenerator(generators[0], profile);
        return true;
    }

    private static bool Listed(MapGenerator generator, ObjectSpawnProfileSO profile)
    {
        ObjectSpawnProfileSO[] list = generator.Settings?.spawnProfiles;
        return list != null && System.Array.IndexOf(list, profile) >= 0;
    }

    private static GameObject CreatePrefab(Rock rock, Material material)
    {
        var root = new GameObject(rock.Id);
        var view = new GameObject("View");
        view.transform.SetParent(root.transform, false);
        view.transform.localScale = Vector3.one * rock.Size;
        view.transform.localPosition = new Vector3(0f, 0.5f * rock.Size, 0f);
        view.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
        view.AddComponent<MeshRenderer>().sharedMaterial = material;

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, rock.PrefabPath);
        Object.DestroyImmediate(root);
        return prefab;
    }

    private static Material CreateMaterial()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        var material = new Material(shader);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", RockColor);
        if (material.HasProperty("_Color")) material.SetColor("_Color", RockColor);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0f);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
        AssetDatabase.CreateAsset(material, Folder + "/Rock.mat");
        return material;
    }

    private static void EnsureFolder(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder)) return;
        int cut = folder.LastIndexOf('/');
        EnsureFolder(folder.Substring(0, cut));
        AssetDatabase.CreateFolder(folder.Substring(0, cut), folder.Substring(cut + 1));
    }
}
