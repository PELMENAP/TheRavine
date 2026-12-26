using System.Linq;
using NUnit.Framework;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using TheRavine.Generator;

// The assets of Tools/Ravine/World/Create Trade Hub. Ignored until the author has run the menu.
public class TradeHubAssetTests
{
    private const string MenuPath = "Tools/Ravine/World/Create Trade Hub";
    private const string Preset = "Assets/Scripts/ObjectSystem/Map/WorldGeneration/StructGenerator/Hub/TradeHub.asset";
    private const string ObjectFolder = "Assets/Scripts/ObjectSystem/ObjectInfo/Environment/";
    private const string Cross = "MarketCross";
    private const string Terminal = "MarketTerminal";
    private const string GeneratorPath = "Assets/Prefabs/MainPrefabs/World/MapGenerator.prefab";
    private const int Side = 18;

    private static GenerationSettingsSO Load()
    {
        var preset = AssetDatabase.LoadAssetAtPath<GenerationSettingsSO>(Preset);
        if (preset == null) Assert.Ignore("No trade hub in the project: run " + MenuPath + " and commit its assets");
        return preset;
    }

    [Test]
    public void TheHubStandsWholeWithItsThingsInARow()
    {
        GenerationSettingsSO preset = Load();
        Assert.IsTrue(preset.standsWhole);
        Assert.AreEqual(1f, preset.integrity);

        using StructureTable table = StructureTable.Bake(new[] { preset }, Allocator.Temp);
        Assert.IsFalse(table.Presets[0].Rocky, "a hub stands in every biome");
        StructureCollapse collapse = StructureCollapse.Create(Allocator.Temp);
        try
        {
            for (uint seed = 1; seed <= 20; seed++)
            {
                var rng = new FastRandom(seed);
                Assert.AreEqual(Side * Side, collapse.Run(table.Presets[0], table.Allow, table.Weights, table.Seeds, ref rng));
                Assert.AreEqual(Cross, At(9, 9));
                Assert.AreEqual(Terminal, At(9, 13));
                Assert.That(At(5, 13), Is.EqualTo("Radio").Or.EqualTo(""));
                Assert.That(At(13, 13), Is.EqualTo("SlotMachine").Or.EqualTo(""));
                Assert.AreEqual("", At(9, 14), "the way to the terminal is open");
                int objects = Enumerable.Range(0, Side * Side).Count(i => At(i % Side, i / Side) != "");
                Assert.That(objects, Is.InRange(14, 16), "twelve cells of wall, the cross and the things");
            }
        }
        finally
        {
            collapse.Dispose();
        }

        string At(int x, int y)
        {
            int tile = collapse.Result[y * Side + x];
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
