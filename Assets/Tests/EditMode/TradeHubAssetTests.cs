using System.Linq;
using NUnit.Framework;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using TheRavine.Generator;

// The assets of Tools/TheRavine/Setup/World Objects/Create Trade Hub. Ignored until the author has run the menu.
[Category("Assets")]
public class TradeHubAssetTests
{
    private const string MenuPath = "Tools/TheRavine/Setup/World Objects/Create Trade Hub";
    private const string Preset = "Assets/Scripts/ObjectSystem/Map/WorldGeneration/StructGenerator/Hub/TradeHub.asset";
    private const string ObjectFolder = "Assets/Scripts/ObjectSystem/ObjectInfo/Environment/";
    private const string Cross = "MarketCross";
    private const string Terminal = "MarketTerminal";
    private const string GeneratorPath = "Assets/Prefabs/MainPrefabs/World/MapGenerator.prefab";

    private static GenerationSettingsSO Load()
    {
        var preset = AssetDatabase.LoadAssetAtPath<GenerationSettingsSO>(Preset);
        if (preset == null) Assert.Ignore("No trade hub in the project: run " + MenuPath + " and commit its assets");
        return preset;
    }

    [Test]
    public void TheHubStaysWholeWithAnAccessibleTerminal()
    {
        GenerationSettingsSO preset = Load();
        Assert.IsTrue(preset.standsWhole);
        Assert.AreEqual(1f, preset.integrity);

        int width = preset.gridSize.x, height = preset.gridSize.y;
        using StructureTable table = StructureTable.Bake(new[] { preset }, Allocator.Temp);
        Assert.IsFalse(table.Presets[0].Rocky, "a hub stands in every biome");
        StructureCollapse collapse = StructureCollapse.Create(Allocator.Temp);
        try
        {
            for (uint seed = 1; seed <= 20; seed++)
            {
                var rng = new FastRandom(seed);
                Assert.AreEqual(width * height, collapse.Run(table.Presets[0], table.Allow, table.Weights, table.Seeds, ref rng));
                var cells = Enumerable.Range(0, width * height).Select(i => At(i % width, i / width)).ToArray();
                Assert.AreEqual(1, cells.Count(id => id == Cross));
                Assert.AreEqual(Cross, At(width / 2, height / 2));
                Assert.AreEqual(1, cells.Count(id => id == Terminal));
                int terminal = System.Array.IndexOf(cells, Terminal);
                int x = terminal % width, y = terminal / width;
                Assert.AreEqual(width / 2, x);
                Assert.That(y, Is.GreaterThan(height / 2).And.LessThan(height - 1));
                Assert.AreEqual("", At(x, y + 1), "the way to the terminal is open");
                Assert.AreEqual(12, cells.Count(id => id == "SolidBlock"), "corner walls");
                foreach (string id in new[] { "Radio", "SlotMachine" })
                {
                    int index = System.Array.IndexOf(cells, id);
                    if (!table.TileInfos.Any(info => info != null && info.name == id)) continue;
                    Assert.GreaterOrEqual(index, 0, id);
                    Assert.AreEqual(1, cells.Count(cell => cell == id), id);
                    Assert.AreEqual(y, index / width, id);
                    Assert.IsTrue(id == "Radio" ? index < terminal : index > terminal, id);
                }
                Assert.IsTrue(cells.All(id => id is "" or Cross or Terminal or "SolidBlock" or "Radio" or "SlotMachine"));
            }
        }
        finally
        {
            collapse.Dispose();
        }

        string At(int x, int y)
        {
            int tile = collapse.Result[y * width + x];
            return tile >= 0 && table.TileInfos[tile] != null ? table.TileInfos[tile].name : "";
        }
    }

    [Test]
    public void OnlyTheTerminalOpensTheExchangeAndNobodyCarriesItAway()
    {
        Load();
        var cross = AssetDatabase.LoadAssetAtPath<ObjectInfo>(ObjectFolder + Cross + ".asset");
        var terminal = AssetDatabase.LoadAssetAtPath<ObjectInfo>(ObjectFolder + Terminal + ".asset");
        Assert.IsTrue(terminal.IsMarketTerminal);
        Assert.IsFalse(cross.IsMarketTerminal);
        foreach (ObjectInfo part in new[] { cross, terminal })
        {
            Assert.IsNull(part.InventoryItemInfo, part.name);
            Assert.IsFalse(ObjectTraits.CanLift(part), part.name);
            Assert.AreEqual(CollisionKind.Box, part.CollisionKind, part.name);
        }
    }

    [Test]
    public void TheValleyListsTheHubOnce()
    {
        GenerationSettingsSO preset = Load();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(GeneratorPath);
        Assert.AreEqual(1, prefab.GetComponentInChildren<MapGenerator>(true).Settings.structurePresets.Count(p => p == preset));
    }
}
