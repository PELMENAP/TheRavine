using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using TheRavine.Generator;

// The world presets written by Tools/TheRavine/Setup/World Objects/Create Structure Presets. The first run creates them when the folder is empty.
[Category("Assets")]
public class StructurePresetAssetTests
{
    private const string Folder = "Assets/Scripts/ObjectSystem/Map/WorldGeneration/StructGenerator/Presets";
    private const string MenuPath = "Tools/TheRavine/Setup/World Objects/Create Structure Presets";
    private const string GeneratorPath = "Assets/Prefabs/MainPrefabs/World/MapGenerator.prefab";
    private const int Seeds = 50;

    private static readonly string[] Names =
    {
        "RuinedEnclosure", "FallenTower", "FairyRing", "BirchGrove", "SpruceWindbreak", "Windfall", "CairnField"
    };

    // Share of cells that hold an object before integrity thins them, measured over thousands of collapses and widened.
    private static readonly Dictionary<string, (float min, float max)> Bands = new()
    {
        ["RuinedEnclosure"] = (0.17f, 0.21f),
        ["FallenTower"] = (0.28f, 1f),
        ["FairyRing"] = (0.17f, 0.45f),
        ["BirchGrove"] = (0.18f, 0.5f),
        ["SpruceWindbreak"] = (0.75f, 1f),
        ["Windfall"] = (0.09f, 0.45f),
        ["CairnField"] = (0.015f, 0.21f)
    };

    private readonly Dictionary<string, GenerationSettingsSO> _presets = new();

    [OneTimeSetUp]
    public void LoadPresets()
    {
        if (Find().Count < Names.Length)
            Assert.IsTrue(EditorApplication.ExecuteMenuItem(MenuPath), "menu item " + MenuPath + " not found");

        foreach (KeyValuePair<string, GenerationSettingsSO> pair in Find()) _presets.Add(pair.Key, pair.Value);
        foreach (string name in Names) Assert.IsTrue(_presets.ContainsKey(name), name + " is not under " + Folder);
    }

    private static Dictionary<string, GenerationSettingsSO> Find()
    {
        var found = new Dictionary<string, GenerationSettingsSO>();
        foreach (string guid in AssetDatabase.FindAssets("t:GenerationSettingsSO", new[] { Folder }))
        {
            var preset = AssetDatabase.LoadAssetAtPath<GenerationSettingsSO>(AssetDatabase.GUIDToAssetPath(guid));
            if (preset != null) found[preset.name] = preset;
        }
        return found;
    }

    private static string InfoName(StructureTable table, int tile) => tile >= 0 && table.TileInfos[tile] != null ? table.TileInfos[tile].name : "";

    private static int[] Collapse(StructureTable table, uint seed)
    {
        StructureCollapse collapse = StructureCollapse.Create(Allocator.Temp);
        try
        {
            var rng = new FastRandom(seed);
            int cells = collapse.Run(table.Presets[0], table.Allow, table.Weights, table.Seeds, ref rng);
            var result = new int[cells];
            for (int i = 0; i < cells; i++) result[i] = collapse.Result[i];
            return result;
        }
        finally
        {
            collapse.Dispose();
        }
    }

    private static bool Allows(StructureTable table, int a, int direction, int b) =>
        (table.Allow[a * 4 + direction] & (1UL << b)) != 0;

    [Test]
    public void EveryPresetBakesWithinTheLimits()
    {
        foreach (string name in Names)
        {
            GenerationSettingsSO preset = _presets[name];
            Assert.LessOrEqual(preset._availableTiles.Count, StructureTable.MaxTiles, name);
            Assert.That(preset._availableTiles, Has.None.Null, name);
            Assert.That(preset._availableTiles.Distinct().Count(), Is.EqualTo(preset._availableTiles.Count), name + " lists a tile twice");
            Assert.LessOrEqual(preset.gridSize.x, StructureTable.MaxSide, name);
            Assert.LessOrEqual(preset.gridSize.y, StructureTable.MaxSide, name);
            Assert.LessOrEqual(Mathf.Max(preset.gridSize.x, preset.gridSize.y), MapGenerator.TerrainSide, name + " does not fit a chunk");

            using StructureTable table = StructureTable.Bake(new[] { preset }, Allocator.Temp);
            Assert.AreEqual(1, table.Count, name);
            Assert.AreEqual(preset._availableTiles.Count, table.Presets[0].TileCount, name);
            Assert.AreEqual(preset.gridSize.x, table.Presets[0].Size.x, name);
            Assert.AreEqual(preset.gridSize.y, table.Presets[0].Size.y, name);
        }
    }

    [Test]
    public void RulesAndPinnedCellsNameOnlyTilesOfTheirPreset()
    {
        foreach (string name in Names)
        {
            GenerationSettingsSO preset = _presets[name];
            var own = new HashSet<TileRuleSO>(preset._availableTiles);
            foreach (TileRuleSO tile in preset._availableTiles)
                foreach (TileRule rule in tile.rules)
                    foreach (TileRuleSO other in rule.allowedNeighbors)
                        Assert.IsTrue(own.Contains(other), $"{name}/{tile.name} allows {other?.name}, which the preset does not list");

            if (preset.initialTile != null) Assert.IsTrue(own.Contains(preset.initialTile), name + " initial tile");
            if (preset.initialPattern != null)
                foreach (TilePattern pinned in preset.initialPattern.initialPatterns)
                    Assert.IsTrue(own.Contains(pinned.tile), $"{name} pins {pinned.tile?.name}, which the preset does not list");
        }
    }

    [Test]
    public void EveryPresetCollapsesToAConsistentStructure()
    {
        foreach (string name in Names)
        {
            GenerationSettingsSO preset = _presets[name];
            using StructureTable table = StructureTable.Bake(new[] { preset }, Allocator.Temp);
            int w = table.Presets[0].Size.x, h = table.Presets[0].Size.y;
            (float min, float max) = Bands[name];

            for (uint seed = 1; seed <= Seeds; seed++)
            {
                int[] grid = Collapse(table, seed);
                int objects = 0;
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int a = grid[y * w + x];
                    Assert.AreNotEqual(StructureCollapse.Undecided, a, $"{name} seed {seed}");
                    if (a < 0) continue;
                    if (table.Tiles[a].ObjectId >= 0) objects++;
                    if (x + 1 < w && grid[y * w + x + 1] >= 0)
                        Assert.IsTrue(Allows(table, a, (int)Direction.Right, grid[y * w + x + 1]), $"{name} seed {seed} at {x},{y}");
                    if (y + 1 < h && grid[(y + 1) * w + x] >= 0)
                        Assert.IsTrue(Allows(table, a, (int)Direction.Up, grid[(y + 1) * w + x]), $"{name} seed {seed} at {x},{y}");
                }

                float share = objects / (float)(w * h);
                Assert.That(share, Is.InRange(min, max), $"{name} seed {seed}: share of cells with an object");
            }
        }
    }

    [Test]
    public void EnclosureKeepsItsInteriorEmptyAndItsWallClosed()
    {
        using StructureTable table = StructureTable.Bake(new[] { _presets["RuinedEnclosure"] }, Allocator.Temp);
        for (uint seed = 1; seed <= Seeds; seed++)
        {
            int[] grid = Collapse(table, seed);
            for (int y = 0; y < 20; y++)
            for (int x = 0; x < 20; x++)
            {
                bool ring = x == 0 || y == 0 || x == 19 || y == 19;
                int tile = grid[y * 20 + x];
                Assert.GreaterOrEqual(tile, 0, $"seed {seed} at {x},{y}");
                string info = InfoName(table, tile);
                if (ring) Assert.AreEqual("SolidBlock", info, $"seed {seed} ring cell {x},{y}");
                else Assert.AreEqual("", info, $"seed {seed} interior cell {x},{y}");
            }
        }

        TileRuleSO wall = _presets["RuinedEnclosure"]._availableTiles.Single(t => t.minStack == 2 && t.maxStack == 6);
        Assert.IsTrue(wall.fillCell, "walls fill their cell");
        Assert.That(_presets["RuinedEnclosure"].integrity, Is.InRange(0.55f, 0.7f));
    }

    [Test]
    public void TowerStandsAloneAtTheCentre()
    {
        using StructureTable table = StructureTable.Bake(new[] { _presets["FallenTower"] }, Allocator.Temp);
        for (uint seed = 1; seed <= Seeds; seed++)
        {
            int[] grid = Collapse(table, seed);
            int centre = grid[5 * 10 + 5];
            Assert.AreEqual("SolidBlock2x2x2", InfoName(table, centre), $"seed {seed}");
            Assert.AreEqual(4, table.Tiles[centre].MinStack);
            Assert.AreEqual(8, table.Tiles[centre].MaxStack);
            Assert.IsFalse(table.Tiles[centre].Fill, "a two-cell block does not fill the cell");
            Assert.AreEqual(1, grid.Count(t => t == centre), $"seed {seed}: one tower");
            foreach (int near in new[] { grid[4 * 10 + 5], grid[6 * 10 + 5], grid[5 * 10 + 4], grid[5 * 10 + 6] })
                Assert.AreEqual("SolidBlock", InfoName(table, near), $"seed {seed}: rubble ring");
        }
    }

    [Test]
    public void FairyRingStandsOnTheRimAroundAnEmptyCentre()
    {
        using StructureTable table = StructureTable.Bake(new[] { _presets["FairyRing"] }, Allocator.Temp);
        var mushrooms = new HashSet<string> { "ToadStoolInfo", "Saffron", "PorchiniInfo" };
        for (uint seed = 1; seed <= Seeds; seed++)
        {
            int[] grid = Collapse(table, seed);
            for (int y = 0; y < 14; y++)
            for (int x = 0; x < 14; x++)
            {
                string info = InfoName(table, grid[y * 14 + x]);
                bool rim = x == 0 || y == 0 || x == 13 || y == 13;
                if (!rim) Assert.AreEqual("", info, $"seed {seed} centre cell {x},{y}");
                else Assert.That(info == "" || mushrooms.Contains(info), $"seed {seed} rim cell {x},{y}: {info}");

                if (x + 1 < 14 && mushrooms.Contains(info) && mushrooms.Contains(InfoName(table, grid[y * 14 + x + 1])))
                    Assert.AreEqual(info, InfoName(table, grid[y * 14 + x + 1]), $"seed {seed}: one species along the rim");
                if (y + 1 < 14 && mushrooms.Contains(info) && mushrooms.Contains(InfoName(table, grid[(y + 1) * 14 + x])))
                    Assert.AreEqual(info, InfoName(table, grid[(y + 1) * 14 + x]), $"seed {seed}: one species along the rim");
            }
        }
    }

    [Test]
    public void GroveHasOneGigantAtTheCentreAndNoSaplingNextToIt()
    {
        using StructureTable table = StructureTable.Bake(new[] { _presets["BirchGrove"] }, Allocator.Temp);
        for (uint seed = 1; seed <= Seeds; seed++)
        {
            int[] grid = Collapse(table, seed);
            Assert.AreEqual("Gigant_BirchInfo", InfoName(table, grid[14 * 28 + 14]), $"seed {seed}");
            for (int y = 0; y < 28; y++)
            for (int x = 0; x < 28; x++)
            {
                if (grid[y * 28 + x] < 0 || InfoName(table, grid[y * 28 + x]) != "Gigant_BirchInfo") continue;
                foreach ((int dx, int dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= 28 || ny >= 28 || grid[ny * 28 + nx] < 0) continue;
                    string next = InfoName(table, grid[ny * 28 + nx]);
                    Assert.AreNotEqual("Gigant_BirchInfo", next, $"seed {seed}");
                    Assert.AreNotEqual("SaplingBirchInfo", next, $"seed {seed}");
                }
            }
        }
    }

    [Test]
    public void WindbreakIsSpruceOnlyWithIsolatedGaps()
    {
        using StructureTable table = StructureTable.Bake(new[] { _presets["SpruceWindbreak"] }, Allocator.Temp);
        for (uint seed = 1; seed <= Seeds; seed++)
        {
            int[] grid = Collapse(table, seed);
            for (int y = 0; y < 6; y++)
            for (int x = 0; x < 32; x++)
            {
                string info = InfoName(table, grid[y * 32 + x]);
                Assert.That(info, Is.EqualTo("").Or.EqualTo("SpruceInfo").Or.EqualTo("TeenSpruceInfo"), $"seed {seed}");
                if (info != "") continue;
                if (x + 1 < 32) Assert.AreNotEqual("", InfoName(table, grid[y * 32 + x + 1]), $"seed {seed}: gaps do not touch");
                if (y + 1 < 6) Assert.AreNotEqual("", InfoName(table, grid[(y + 1) * 32 + x]), $"seed {seed}: gaps do not touch");
            }
        }
    }

    [Test]
    public void WindfallMushroomsStandNextToDeadWoodOrAStump()
    {
        using StructureTable table = StructureTable.Bake(new[] { _presets["Windfall"] }, Allocator.Temp);
        var wood = new HashSet<string> { "DeadBirch", "DeadSpruce", "BirchStump", "SpruceStump" };
        int mushrooms = 0;
        for (uint seed = 1; seed <= Seeds; seed++)
        {
            int[] grid = Collapse(table, seed);
            for (int y = 0; y < 24; y++)
            for (int x = 0; x < 24; x++)
            {
                string info = InfoName(table, grid[y * 24 + x]);
                bool border = x == 0 || y == 0 || x == 23 || y == 23;
                if (border) Assert.AreEqual("", info, $"seed {seed}: the border stays empty");
                if (info != "Aspen Bolete" && info != "Birch Bolete") continue;

                mushrooms++;
                bool hosted = false;
                foreach ((int dx, int dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    int next = grid[(y + dy) * 24 + x + dx];
                    hosted |= next >= 0 && wood.Contains(InfoName(table, next));
                }
                Assert.IsTrue(hosted, $"seed {seed}: {info} at {x},{y} has no dead wood or stump beside it");
            }
        }
        Assert.Greater(mushrooms, 0, "no mushroom in any seed");
    }

    [Test]
    public void CairnsNeverTouchAndAreOneToTwoBlocksHigh()
    {
        using StructureTable table = StructureTable.Bake(new[] { _presets["CairnField"] }, Allocator.Temp);
        for (uint seed = 1; seed <= Seeds; seed++)
        {
            int[] grid = Collapse(table, seed);
            for (int y = 0; y < 24; y++)
            for (int x = 0; x < 24; x++)
            {
                int tile = grid[y * 24 + x];
                if (InfoName(table, tile) == "") continue;
                Assert.AreEqual("SolidBlock2x1x1", InfoName(table, tile));
                Assert.AreEqual(2, table.Tiles[tile].MinStack);
                Assert.AreEqual(4, table.Tiles[tile].MaxStack);
                Assert.IsFalse(table.Tiles[tile].Fill);
                if (x + 1 < 24) Assert.AreEqual("", InfoName(table, grid[y * 24 + x + 1]), $"seed {seed}");
                if (y + 1 < 24) Assert.AreEqual("", InfoName(table, grid[(y + 1) * 24 + x]), $"seed {seed}");
            }
        }
    }

    [Test]
    public void RunningTheMenuAgainKeepsTheAssetsAndListsEachPresetOnce()
    {
        string[] before = Guids();
        Assert.IsTrue(EditorApplication.ExecuteMenuItem(MenuPath), "menu item " + MenuPath + " not found");
        CollectionAssert.AreEquivalent(before, Guids(), "same assets, same GUIDs");

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(GeneratorPath);
        Assert.IsNotNull(prefab, GeneratorPath);
        GenerationSettingsSO[] listed = prefab.GetComponentInChildren<MapGenerator>(true).Settings.structurePresets;
        foreach (string name in Names)
            Assert.AreEqual(1, listed.Count(p => p == _presets[name]), name + " in the MapGenerator list");
    }

    private static string[] Guids()
    {
        var all = new List<string>();
        foreach (string guid in AssetDatabase.FindAssets("t:ScriptableObject", new[] { Folder }))
            all.Add(guid + ":" + AssetDatabase.GUIDToAssetPath(guid));
        all.Sort();
        return all.ToArray();
    }
}
