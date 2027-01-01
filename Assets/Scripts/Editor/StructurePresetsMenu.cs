using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using TheRavine.Generator;

// Writes the world structure presets: tiles, patterns and presets under Presets/, and lists the presets in the MapGenerator prefab.
// A run only sets fields of assets it finds by path, so a second run changes nothing: same assets, same GUIDs, one list entry per preset.
public static class StructurePresetsMenu
{
    public const string MenuPath = "Tools/TheRavine/Setup/World Objects/Create Structure Presets";
    public const string Root = "Assets/Scripts/ObjectSystem/Map/WorldGeneration/StructGenerator/Presets";
    public const string RocksRoot = "Assets/Scripts/ObjectSystem/Map/WorldGeneration/StructGenerator/Rocks";
    public const string HubRoot = "Assets/Scripts/ObjectSystem/Map/WorldGeneration/StructGenerator/Hub";
    private const string InfoFolder = "Assets/Scripts/ObjectSystem/ObjectInfo/";
    private const string ListField = "chunkGenerationSettings.structurePresets";
    private const string Tag = "[StructurePresets]";

    private const string RockMass = "Environment/RockMass.asset";
    private const string RockChunk = "Environment/RockChunk.asset";
    private const string Block = "Environment/SolidBlock.asset";
    private const string Block2x1 = "Environment/SolidBlock2x1x1.asset";
    private const string Block2x2 = "Environment/SolidBlock2x2x2.asset";
    private const string ToadStool = "ToadStoolInfo.asset";
    private const string Saffron = "Saffron.asset";
    private const string Porchini = "PorchiniInfo.asset";
    private const string AspenBolete = "Aspen Bolete.asset";
    private const string BirchBolete = "Birch Bolete.asset";
    private const string BirchSapling = "Tree/Birch/SaplingBirchInfo.asset";
    private const string BirchLittle = "Tree/Birch/LittleBirchInfo.asset";
    private const string BirchTeen = "Tree/Birch/TeenBirchInfo.asset";
    private const string BirchAdult = "Tree/Birch/BirchInfo.asset";
    private const string BirchGigant = "Tree/Birch/Gigant_BirchInfo.asset";
    private const string SpruceTeen = "Tree/Spruce/TeenSpruceInfo.asset";
    private const string SpruceAdult = "Tree/Spruce/SpruceInfo.asset";
    private const string DeadBirch = "Tree/Birch/Dead/DeadBirch.asset";
    private const string DeadSpruce = "Tree/Spruce/Dead/DeadSpruce.asset";
    private const string StumpBirch = "Tree/Birch/Dead/BirchStump.asset";
    private const string StumpSpruce = "Tree/Spruce/Dead/SpruceStump.asset";

    private static readonly Direction[] Directions = { Direction.Up, Direction.Right, Direction.Down, Direction.Left };

    private sealed class TileDef
    {
        public string Name, Info;
        public int Weight, MinStack = 1, MaxStack = 1;
        public bool Fill;
        public readonly Dictionary<Direction, string[]> Rules = new();

        public TileDef Stack(int min, int max, bool fill)
        {
            MinStack = min;
            MaxStack = max;
            Fill = fill;
            return this;
        }

        // Allowed neighbours in the given directions; all four when none is named.
        public TileDef Allow(string[] neighbours, params Direction[] directions)
        {
            foreach (Direction d in directions.Length == 0 ? Directions : directions) Rules[d] = neighbours;
            return this;
        }
    }

    private sealed class PresetDef
    {
        public string Name;
        public Vector2Int Grid;
        public TileDef[] Tiles;
        public string InitialTile;
        public readonly List<(Vector2Int offset, string tile)> Seeds = new();
        public GenerationSettingsSO.CollapseOrder Order = GenerationSettingsSO.CollapseOrder.Random;
        public bool Greedy = true;
        public int Propagation = 20, Steps = 20;
        public float Chance, Integrity = 1f, MaxHeightSpan;
        public int MaxPerChunk = 1, SiteAttempts = 6;
        public bool StandsWhole;
        public DensityMaskAuthoring Mask;

        // Pins a rectangle of cells, in grid coordinates, to one tile.
        public PresetDef Fill(int x0, int x1, int y0, int y1, string tile)
        {
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                Seeds.Add((new Vector2Int(x - (Grid.x >> 1), y - (Grid.y >> 1)), tile));
            return this;
        }

        public PresetDef Pin(int x, int y, string tile) => Fill(x, x, y, y, tile);

        public PresetDef Border(string tile)
        {
            for (int i = 0; i < Grid.x; i++) { Pin(i, 0, tile); Pin(i, Grid.y - 1, tile); }
            for (int i = 1; i < Grid.y - 1; i++) { Pin(0, i, tile); Pin(Grid.x - 1, i, tile); }
            return this;
        }
    }

    private static TileDef Tile(string name, string info, int weight) => new() { Name = name, Info = info, Weight = weight };

    private static DensityMaskAuthoring Mask(float tempMin, float tempMax, float moistMin, float moistMax) => new()
    {
        heightMin = 0.1f, heightMax = 0.6f,
        tempMin = tempMin, tempMax = tempMax,
        moistMin = moistMin, moistMax = moistMax,
        noiseScale = 0.01f
    };

    // Tiles are position-blind, so shapes come from pinned cells (initialPattern, initialTile) and from the neighbour rules.
    // A weight of 0 marks a tile only the pinned cells place.
    private static PresetDef[] Definitions()
    {
        return new[] { Enclosure(), FallenTower(), FairyRing(), BirchGrove(), SpruceWindbreak(), Windfall(), CairnField() };
    }

    private static PresetDef Enclosure()
    {
        TileDef inside = Tile("Void", null, 0);
        TileDef wall = Tile("Wall", Block, 12).Stack(2, 6, true);
        TileDef rubble = Tile("Rubble", Block, 4).Allow(new[] { "Wall", "Void" });
        return new PresetDef
        {
            Name = "RuinedEnclosure", Grid = new Vector2Int(20, 20), Tiles = new[] { inside, wall, rubble },
            Order = GenerationSettingsSO.CollapseOrder.LeastOptions,
            Chance = 0.03f, Integrity = 0.62f, MaxHeightSpan = 4f, Mask = Mask(0.1f, 0.9f, 0.15f, 0.85f)
        }.Fill(1, 18, 1, 18, "Void");
    }

    private static PresetDef FallenTower()
    {
        TileDef tower = Tile("Tower", Block2x2, 0).Stack(4, 8, false).Allow(new[] { "Rubble" });
        TileDef rubble = Tile("Rubble", Block, 6);
        TileDef open = Tile("Void", null, 4);
        return new PresetDef
        {
            Name = "FallenTower", Grid = new Vector2Int(10, 10), Tiles = new[] { tower, rubble, open },
            Chance = 0.012f, Integrity = 0.6f, MaxHeightSpan = 6f, Mask = Mask(0.1f, 0.9f, 0.15f, 0.85f)
        }.Pin(5, 5, "Tower");
    }

    private static PresetDef FairyRing()
    {
        TileDef inside = Tile("Void", null, 0);
        TileDef gap = Tile("Gap", null, 1).Allow(new[] { "ToadStool", "Saffron", "Porchini", "Void" });
        TileDef toad = Tile("ToadStool", ToadStool, 10).Allow(new[] { "ToadStool", "Gap", "Void" });
        TileDef saffron = Tile("Saffron", Saffron, 10).Allow(new[] { "Saffron", "Gap", "Void" });
        TileDef porchini = Tile("Porchini", Porchini, 10).Allow(new[] { "Porchini", "Gap", "Void" });
        return new PresetDef
        {
            Name = "FairyRing", Grid = new Vector2Int(14, 14), Tiles = new[] { inside, gap, toad, saffron, porchini },
            Chance = 0.06f, MaxHeightSpan = 4f, Mask = Mask(0.2f, 0.8f, 0.55f, 1f)
        }.Fill(1, 12, 1, 12, "Void").Pin(0, 7, "Gap").Pin(13, 7, "Gap");
    }

    private static PresetDef BirchGrove()
    {
        TileDef gigant = Tile("Gigant", BirchGigant, 1).Allow(new[] { "Adult", "Teen", "Empty" });
        TileDef adult = Tile("Adult", BirchAdult, 6).Allow(new[] { "Gigant", "Adult", "Teen", "Little", "Empty" });
        TileDef teen = Tile("Teen", BirchTeen, 8).Allow(new[] { "Gigant", "Adult", "Teen", "Little", "Sapling", "Empty" });
        TileDef little = Tile("Little", BirchLittle, 8).Allow(new[] { "Adult", "Teen", "Little", "Sapling", "Empty" });
        TileDef sapling = Tile("Sapling", BirchSapling, 8).Allow(new[] { "Teen", "Little", "Sapling", "Empty" });
        TileDef empty = Tile("Empty", null, 55);
        return new PresetDef
        {
            Name = "BirchGrove", Grid = new Vector2Int(28, 28), Tiles = new[] { gigant, adult, teen, little, sapling, empty },
            InitialTile = "Gigant", Steps = 80,
            Chance = 0.05f, MaxHeightSpan = 10f, Mask = Mask(0.25f, 0.75f, 0.3f, 0.8f)
        };
    }

    private static PresetDef SpruceWindbreak()
    {
        TileDef adult = Tile("Adult", SpruceAdult, 12);
        TileDef teen = Tile("Teen", SpruceTeen, 6).Allow(new[] { "Adult", "Gap" });
        TileDef gap = Tile("Gap", null, 1).Allow(new[] { "Adult", "Teen" });
        return new PresetDef
        {
            Name = "SpruceWindbreak", Grid = new Vector2Int(32, 6), Tiles = new[] { adult, teen, gap },
            Steps = 8,
            Chance = 0.05f, MaxHeightSpan = 8f, Mask = Mask(0f, 0.45f, 0.3f, 1f)
        };
    }

    // A mushroom variant names the side its host stands on: the cell on that side is dead wood or a stump,
    // and the variant never touches empty cells on that side. The ring of empty cells keeps a variant from facing the grid border.
    private static PresetDef Windfall()
    {
        string[] wood = { "DeadBirch", "DeadSpruce", "StumpBirch", "StumpSpruce" };
        string[] free = { "Empty", "DeadBirch", "DeadSpruce", "StumpBirch", "StumpSpruce" };
        var tiles = new List<TileDef>
        {
            Tile("DeadBirch", DeadBirch, 5), Tile("DeadSpruce", DeadSpruce, 5),
            Tile("StumpBirch", StumpBirch, 4), Tile("StumpSpruce", StumpSpruce, 4), Tile("Empty", null, 40)
        };
        foreach ((string species, string info) in new[] { ("Aspen", AspenBolete), ("Birch", BirchBolete) })
        foreach (Direction host in Directions)
            tiles.Add(Tile(species + "Host" + host, info, 1).Allow(free).Allow(wood, host));

        return new PresetDef
        {
            Name = "Windfall", Grid = new Vector2Int(24, 24), Tiles = tiles.ToArray(), Steps = 80,
            Chance = 0.06f, Integrity = 0.8f, MaxHeightSpan = 10f, Mask = Mask(0.1f, 0.9f, 0.2f, 0.9f)
        }.Border("Empty");
    }

    private static PresetDef CairnField()
    {
        TileDef cairn = Tile("Cairn", Block2x1, 2).Stack(2, 4, false).Allow(new[] { "Empty" });
        TileDef empty = Tile("Empty", null, 14);
        return new PresetDef
        {
            Name = "CairnField", Grid = new Vector2Int(24, 24), Tiles = new[] { cairn, empty }, Steps = 60,
            Chance = 0.04f, Integrity = 0.5f, MaxHeightSpan = 8f, Mask = Mask(0.2f, 1f, 0f, 0.35f)
        };
    }

    // Rock outcrops, one preset per size class: a side doubles from class to class (the name is its width in world units),
    // and the count per chunk falls from class to class by an exponential law (RocksMenu).
    // A chunk rolls each preset once, then places up to MaxPerChunk of it, so a mean count above one is a count of sites.
    public static readonly int[] OutcropSides = { 4, 8, 16, 32, 60 };

    private static PresetDef Outcrop(int side, float perChunk)
    {
        TileDef core = Tile("Core", RockMass, 0).Stack(6, 8, false).Allow(new[] { "Core", "Ridge", "Chip" });
        TileDef ridge = Tile("Ridge", RockMass, 10).Stack(4, 6, false).Allow(new[] { "Core", "Ridge", "Edge", "Chip" });
        TileDef edge = Tile("Edge", RockMass, 8).Stack(2, 4, false).Allow(new[] { "Ridge", "Edge", "Chip", "Void" });
        TileDef chip = Tile("Chip", RockChunk, 8).Stack(2, 4, false).Allow(new[] { "Core", "Ridge", "Edge", "Chip", "Void" });
        TileDef open = Tile("Void", null, 24).Allow(new[] { "Edge", "Chip", "Void" });
        int sites = Mathf.Clamp(Mathf.CeilToInt(perChunk), 1, 12);
        var def = new PresetDef
        {
            Name = "Outcrop" + side * MapGenerator.TerrainScale, Grid = new Vector2Int(side, side), Tiles = new[] { core, ridge, edge, chip, open },
            InitialTile = "Core", Steps = 60, Chance = Mathf.Min(perChunk, 1f), MaxPerChunk = sites, SiteAttempts = sites * 2,
            MaxHeightSpan = 4f + side * 0.5f,
            Mask = new DensityMaskAuthoring { heightMin = 0.05f, heightMax = 0.95f, tempMin = 0f, tempMax = 1f, moistMin = 0f, moistMax = 1f, noiseScale = 0.01f }
        };
        int quarter = side / 4;
        if (quarter > 0) def.Fill((side >> 1) - quarter, (side >> 1) + quarter - 1, (side >> 1) - quarter, (side >> 1) + quarter - 1, "Core");
        return def;
    }

    // Writes the outcrop presets under RocksRoot with the expected count per chunk of the first class, and lists them in the MapGenerator.
    // The rock mass and rock chunk objects must exist: RocksMenu writes them first.
    internal static List<GenerationSettingsSO> WriteOutcrops(float firstPerChunk, float falloff)
    {
        var presets = new List<GenerationSettingsSO>(OutcropSides.Length);
        for (int i = 0; i < OutcropSides.Length; i++)
        {
            GenerationSettingsSO preset = Write(Outcrop(OutcropSides[i], firstPerChunk * Mathf.Exp(-falloff * i)), RocksRoot);
            if (preset == null) return null;
            presets.Add(preset);
        }

        foreach (int side in OutcropSides)
            foreach (string stale in new[] { "Scree", "Chips" })
                AssetDatabase.DeleteAsset(RocksRoot + "/Tiles/Outcrop" + side * MapGenerator.TerrainScale + "_" + stale + ".asset");

        AssetDatabase.SaveAssets();
        if (!AddToGenerator(presets)) return null;
        AssetDatabase.SaveAssets();
        return presets;
    }

    // The trade hub: a market cross in the middle, the things of trade in a row before it, their fronts to +Z, and low walls at the corners.
    // A place without its object stays empty; nothing here is stone, so every biome has hubs.
    private static PresetDef TradeHub(string cross, string radio, string terminal, string machine, float chance)
    {
        TileDef open = Tile("Void", null, 1);
        TileDef wall = Tile("Wall", Block, 0).Stack(2, 4, true);
        PresetDef def = new PresetDef
        {
            Name = "TradeHub", Grid = new Vector2Int(18, 18),
            Tiles = new[] { open, wall, Tile("Cross", cross, 0), Tile("Radio", radio, 0), Tile("Terminal", terminal, 0), Tile("Machine", machine, 0) },
            StandsWhole = true, Chance = chance, SiteAttempts = 32, MaxHeightSpan = 4f,
            Mask = new DensityMaskAuthoring { heightMin = 0.05f, heightMax = 0.7f, tempMin = -0.5f, tempMax = 1.5f, moistMin = -0.5f, moistMax = 1.5f, noiseScale = 0.01f }
        }.Pin(9, 9, "Cross").Pin(5, 13, "Radio").Pin(9, 13, "Terminal").Pin(13, 13, "Machine");
        foreach (int x in new[] { 0, 17 })
        foreach (int y in new[] { 0, 17 })
            def.Pin(x, y, "Wall").Pin(x == 0 ? 1 : 16, y, "Wall").Pin(x, y == 0 ? 1 : 16, "Wall");
        return def;
    }

    // Writes the preset under HubRoot and lists it last, so the other presets keep their places in the world. Null stands for a thing that is not made yet.
    internal static GenerationSettingsSO WriteTradeHub(ObjectInfo cross, ObjectInfo radio, ObjectInfo terminal, ObjectInfo machine, float chance)
    {
        GenerationSettingsSO preset = Write(TradeHub(InfoName(cross), InfoName(radio), InfoName(terminal), InfoName(machine), chance), HubRoot);
        if (preset == null) return null;
        AssetDatabase.SaveAssets();
        if (!AddToGenerator(new List<GenerationSettingsSO> { preset })) return null;
        AssetDatabase.SaveAssets();
        return preset;
    }

    private static string InfoName(ObjectInfo info) => info == null ? null : AssetDatabase.GetAssetPath(info).Substring(InfoFolder.Length);

    [MenuItem(MenuPath)]
    public static void CreateOrUpdate()
    {
        PresetDef[] defs = Definitions();
        var presets = new List<GenerationSettingsSO>(defs.Length);

        foreach (PresetDef def in defs)
        {
            GenerationSettingsSO preset = Write(def, Root);
            if (preset == null) return;
            presets.Add(preset);
        }

        AssetDatabase.SaveAssets();
        if (!AddToGenerator(presets)) return;
        AssetDatabase.SaveAssets();
        Debug.Log($"{Tag} {presets.Count} presets written under {Root}");
    }

    private static GenerationSettingsSO Write(PresetDef def, string root)
    {
        var tiles = new Dictionary<string, TileRuleSO>();
        foreach (TileDef t in def.Tiles)
        {
            TileRuleSO tile = LoadOrCreate<TileRuleSO>(root + "/Tiles", def.Name + "_" + t.Name);
            if (tile == null) return null;
            tiles.Add(t.Name, tile);
        }

        foreach (TileDef t in def.Tiles)
        {
            ObjectInfo info = null;
            if (t.Info != null)
            {
                info = AssetDatabase.LoadAssetAtPath<ObjectInfo>(InfoFolder + t.Info);
                if (info == null)
                {
                    Debug.LogError($"{Tag} {def.Name}: object {InfoFolder + t.Info} is missing");
                    return null;
                }
            }
            if (!WriteTile(def, t, tiles, info)) return null;
        }

        TilePatternSO pattern = null;
        if (def.Seeds.Count > 0)
        {
            pattern = LoadOrCreate<TilePatternSO>(root + "/Patterns", def.Name + "_Pattern");
            if (pattern == null || !WritePattern(def, pattern, tiles)) return null;
        }

        GenerationSettingsSO preset = LoadOrCreate<GenerationSettingsSO>(root, def.Name);
        if (preset == null || !WritePreset(def, preset, tiles, pattern)) return null;
        return preset;
    }

    private static bool WriteTile(PresetDef def, TileDef t, Dictionary<string, TileRuleSO> tiles, ObjectInfo info)
    {
        var so = new SerializedObject(tiles[t.Name]);
        so.FindProperty("objectInfo").objectReferenceValue = info;
        so.FindProperty("weight").intValue = t.Weight;
        so.FindProperty("minStack").intValue = t.MinStack;
        so.FindProperty("maxStack").intValue = t.MaxStack;
        so.FindProperty("fillCell").boolValue = t.Fill;

        SerializedProperty rules = so.FindProperty("rules");
        rules.arraySize = t.Rules.Count;
        int r = 0;
        foreach (Direction d in Directions)
        {
            if (!t.Rules.TryGetValue(d, out string[] allowed)) continue;
            SerializedProperty rule = rules.GetArrayElementAtIndex(r++);
            rule.FindPropertyRelative("direction").enumValueIndex = (int)d;
            SerializedProperty list = rule.FindPropertyRelative("allowedNeighbors");
            list.arraySize = allowed.Length;
            for (int i = 0; i < allowed.Length; i++)
            {
                if (!tiles.TryGetValue(allowed[i], out TileRuleSO neighbour))
                {
                    Debug.LogError($"{Tag} {def.Name}/{t.Name}: neighbour {allowed[i]} is not a tile of the preset");
                    return false;
                }
                list.GetArrayElementAtIndex(i).objectReferenceValue = neighbour;
            }
        }

        Save(so, tiles[t.Name]);
        return true;
    }

    private static bool WritePattern(PresetDef def, TilePatternSO pattern, Dictionary<string, TileRuleSO> tiles)
    {
        var so = new SerializedObject(pattern);
        SerializedProperty list = so.FindProperty("initialPatterns");
        list.arraySize = def.Seeds.Count;
        for (int i = 0; i < def.Seeds.Count; i++)
        {
            if (!tiles.TryGetValue(def.Seeds[i].tile, out TileRuleSO tile))
            {
                Debug.LogError($"{Tag} {def.Name}: pinned tile {def.Seeds[i].tile} is not a tile of the preset");
                return false;
            }
            SerializedProperty entry = list.GetArrayElementAtIndex(i);
            entry.FindPropertyRelative("startOffset").vector2IntValue = def.Seeds[i].offset;
            entry.FindPropertyRelative("tile").objectReferenceValue = tile;
        }
        Save(so, pattern);
        return true;
    }

    private static bool WritePreset(PresetDef def, GenerationSettingsSO preset, Dictionary<string, TileRuleSO> tiles, TilePatternSO pattern)
    {
        TileRuleSO initial = null;
        if (def.InitialTile != null && !tiles.TryGetValue(def.InitialTile, out initial))
        {
            Debug.LogError($"{Tag} {def.Name}: initial tile {def.InitialTile} is not a tile of the preset");
            return false;
        }

        var so = new SerializedObject(preset);
        so.FindProperty("gridSize").vector2IntValue = def.Grid;
        so.FindProperty("initialTile").objectReferenceValue = initial;
        so.FindProperty("initialPattern").objectReferenceValue = pattern;
        so.FindProperty("collapseOrder").enumValueIndex = (int)def.Order;
        so.FindProperty("IsGreedyCollapse").boolValue = def.Greedy;
        so.FindProperty("maxPropagationIterations").intValue = def.Propagation;
        so.FindProperty("maxStepIterations").intValue = def.Steps;
        so.FindProperty("chunkChance").floatValue = def.Chance;
        so.FindProperty("maxPerChunk").intValue = def.MaxPerChunk;
        so.FindProperty("siteAttempts").intValue = def.SiteAttempts;
        so.FindProperty("maxHeightSpan").floatValue = def.MaxHeightSpan;
        so.FindProperty("integrity").floatValue = def.Integrity;
        so.FindProperty("standsWhole").boolValue = def.StandsWhole;

        SerializedProperty mask = so.FindProperty("mask");
        mask.FindPropertyRelative("heightMin").floatValue = def.Mask.heightMin;
        mask.FindPropertyRelative("heightMax").floatValue = def.Mask.heightMax;
        mask.FindPropertyRelative("tempMin").floatValue = def.Mask.tempMin;
        mask.FindPropertyRelative("tempMax").floatValue = def.Mask.tempMax;
        mask.FindPropertyRelative("moistMin").floatValue = def.Mask.moistMin;
        mask.FindPropertyRelative("moistMax").floatValue = def.Mask.moistMax;
        mask.FindPropertyRelative("noiseScale").floatValue = def.Mask.noiseScale;
        mask.FindPropertyRelative("noiseThreshold").floatValue = def.Mask.noiseThreshold;
        mask.FindPropertyRelative("noiseWeight").floatValue = def.Mask.noiseWeight;

        SerializedProperty available = so.FindProperty("_availableTiles");
        available.arraySize = def.Tiles.Length;
        for (int i = 0; i < def.Tiles.Length; i++)
            available.GetArrayElementAtIndex(i).objectReferenceValue = tiles[def.Tiles[i].Name];

        Save(so, preset);
        return true;
    }

    // Adds each preset the MapGenerator prefab does not list yet; the other fields of the prefab are left as they are.
    private static bool AddToGenerator(List<GenerationSettingsSO> presets)
    {
        MapGenerator[] generators = ItemPipelineValidator.LoadGenerators();
        if (generators.Length != 1)
        {
            Debug.LogError($"{Tag} expected one MapGenerator prefab, found {generators.Length}; presets are written but not listed");
            return false;
        }

        var so = new SerializedObject(generators[0]);
        SerializedProperty list = so.FindProperty(ListField);
        if (list == null)
        {
            Debug.LogError($"{Tag} {ListField} not found on MapGenerator");
            return false;
        }

        int added = 0;
        foreach (GenerationSettingsSO preset in presets)
        {
            if (Contains(list, preset)) continue;
            int index = list.arraySize;
            list.InsertArrayElementAtIndex(index);
            list.GetArrayElementAtIndex(index).objectReferenceValue = preset;
            added++;
        }

        if (added == 0) return true;
        so.ApplyModifiedProperties();
        EditorUtility.SetDirty(generators[0]);
        PrefabUtility.SavePrefabAsset(generators[0].transform.root.gameObject);
        Debug.Log($"{Tag} {added} presets added to {AssetDatabase.GetAssetPath(generators[0].transform.root.gameObject)}");
        return true;
    }

    private static bool Contains(SerializedProperty list, Object asset)
    {
        for (int i = 0; i < list.arraySize; i++)
            if (list.GetArrayElementAtIndex(i).objectReferenceValue == asset) return true;
        return false;
    }

    private static T LoadOrCreate<T>(string folder, string name) where T : ScriptableObject
    {
        string path = folder + "/" + name + ".asset";
        var asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (asset != null) return asset;

        if (!EnsureFolder(folder))
        {
            Debug.LogError($"{Tag} cannot create folder {folder}");
            return null;
        }
        asset = ScriptableObject.CreateInstance<T>();
        AssetDatabase.CreateAsset(asset, path);
        return asset;
    }

    private static bool EnsureFolder(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder)) return true;
        int cut = folder.LastIndexOf('/');
        if (cut <= 0 || !EnsureFolder(folder.Substring(0, cut))) return false;
        return !string.IsNullOrEmpty(AssetDatabase.CreateFolder(folder.Substring(0, cut), folder.Substring(cut + 1)));
    }

    private static void Save(SerializedObject so, Object asset)
    {
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(asset);
    }
}
