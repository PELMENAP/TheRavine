using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using TheRavine.Generator;
using TheRavine.ObjectControl;

// The rocks written by Tools/Ravine/World/Create Rocks: loose stones, their spawn profiles and the outcrop presets.
public class RockAssetTests
{
    private const string MenuPath = "Tools/Ravine/World/Create Rocks";
    private const string OutcropFolder = "Assets/Scripts/ObjectSystem/Map/WorldGeneration/StructGenerator/Rocks";
    private const string InfoFolder = "Assets/Scripts/ObjectSystem/ObjectInfo/Environment";
    private const string ProfileFolder = "Assets/Scripts/ObjectSystem/Map/WorldGeneration/ObjectGenerator/SpawnProfiles";
    private const string GeneratorPath = "Assets/Prefabs/MainPrefabs/World/MapGenerator.prefab";
    private const int Seeds = 50;
    private static readonly string[] Outcrops = { "Outcrop4", "Outcrop8", "Outcrop16", "Outcrop32", "Outcrop60" };

    private readonly Dictionary<string, GenerationSettingsSO> _presets = new();

    [OneTimeSetUp]
    public void LoadAssets()
    {
        if (Find().Count < Outcrops.Length || AssetDatabase.LoadAssetAtPath<ObjectInfo>(InfoFolder + "/Rocks/Stone.asset") == null)
            Assert.IsTrue(EditorApplication.ExecuteMenuItem(MenuPath), "menu item " + MenuPath + " not found");

        foreach (KeyValuePair<string, GenerationSettingsSO> pair in Find()) _presets.Add(pair.Key, pair.Value);
        foreach (string name in Outcrops) Assert.IsTrue(_presets.ContainsKey(name), name + " is not under " + OutcropFolder);
    }

    private static Dictionary<string, GenerationSettingsSO> Find()
    {
        var found = new Dictionary<string, GenerationSettingsSO>();
        if (!AssetDatabase.IsValidFolder(OutcropFolder)) return found;
        foreach (string guid in AssetDatabase.FindAssets("t:GenerationSettingsSO", new[] { OutcropFolder }))
        {
            var preset = AssetDatabase.LoadAssetAtPath<GenerationSettingsSO>(AssetDatabase.GUIDToAssetPath(guid));
            if (preset != null) found[preset.name] = preset;
        }
        return found;
    }

    private static ObjectInfo Info(string path) => AssetDatabase.LoadAssetAtPath<ObjectInfo>(InfoFolder + "/" + path);

    [Test]
    public void LooseRocksAreLiftableStoneWithACylinderOfTheirWidth()
    {
        foreach ((string name, float size) in new[] { ("Pebble", 1f), ("Stone", 2f) })
        {
            ObjectInfo info = Info("Rocks/" + name + ".asset");
            Assert.IsNotNull(info, name);
            Assert.AreEqual(size, info.StoneSize, name);
            Assert.AreEqual(InstanceType.Interactable, info.InstanceType, name);
            Assert.AreEqual(PlacementKind.Surface2D, info.PlacementKind, name);
            Assert.IsFalse(info.BuildGrid, name);
            Assert.AreEqual(CollisionKind.Cylinder, info.CollisionKind, name);
            Assert.AreEqual(0.5f * size, new SerializedObject(info).FindProperty("collisionRadius").floatValue, 1e-4f, name);
            Assert.IsTrue(info.InventoryItemInfo.isPlaceable, name);
            Assert.AreNotEqual(ObjectInfoRegistry.NoneId, info.Id, name);
        }
    }

    [Test]
    public void TheRockMassIsABoxOfTwoLevelsAndNotStone()
    {
        ObjectInfo mass = Info("RockMass.asset");
        Assert.IsNotNull(mass);
        Assert.AreEqual(0f, mass.StoneSize, "the outcrop is not gathered");
        Assert.AreEqual(CollisionKind.Box, mass.CollisionKind);
        Assert.AreEqual(new Vector3Int(2, 2, 2), new SerializedObject(mass).FindProperty("collisionSteps").vector3IntValue);
        Assert.AreEqual(2, mass.Levels);
    }

    [Test]
    public void LooseRockDensityFallsExponentiallyWithSize()
    {
        var pebble = AssetDatabase.LoadAssetAtPath<ObjectSpawnProfileSO>(ProfileFolder + "/PebbleSpawnProfile.asset");
        var stone = AssetDatabase.LoadAssetAtPath<ObjectSpawnProfileSO>(ProfileFolder + "/StoneSpawnProfile.asset");
        Assert.IsNotNull(pebble);
        Assert.IsNotNull(stone);
        Assert.AreEqual(Mathf.Exp(-1.1f), stone.density / pebble.density, 1e-3f);
        Assert.Greater(pebble.density, stone.density);
    }

    [Test]
    public void OutcropsGetRarerWithSize()
    {
        float last = float.MaxValue;
        foreach (string name in Outcrops)
        {
            GenerationSettingsSO preset = _presets[name];
            float sites = preset.chunkChance * preset.maxPerChunk;
            Assert.Less(sites, last, name + " is not rarer than the class below");
            Assert.LessOrEqual(preset.siteAttempts, 24, name);
            last = sites;
        }
    }

    [Test]
    public void EveryOutcropBakesWithinTheLimits()
    {
        foreach (string name in Outcrops)
        {
            GenerationSettingsSO preset = _presets[name];
            Assert.LessOrEqual(preset._availableTiles.Count, StructureTable.MaxTiles, name);
            Assert.That(preset._availableTiles, Has.None.Null, name);
            Assert.LessOrEqual(Mathf.Max(preset.gridSize.x, preset.gridSize.y), StructureTable.MaxSide, name);
            Assert.LessOrEqual(Mathf.Max(preset.gridSize.x, preset.gridSize.y), MapGenerator.TerrainSide, name + " does not fit a chunk");
            using StructureTable table = StructureTable.Bake(new[] { preset }, Allocator.Temp);
            Assert.AreEqual(1, table.Count, name);
        }
    }

    [Test]
    public void OutcropsStandOnTheirCoreAndKeepTheNeighbourRules()
    {
        foreach (string name in Outcrops)
        {
            using StructureTable table = StructureTable.Bake(new[] { _presets[name] }, Allocator.Temp);
            int w = table.Presets[0].Size.x, h = table.Presets[0].Size.y;
            for (uint seed = 1; seed <= Seeds; seed++)
            {
                StructureCollapse collapse = StructureCollapse.Create(Allocator.Temp);
                try
                {
                    var rng = new FastRandom(seed);
                    collapse.Run(table.Presets[0], table.Allow, table.Weights, table.Seeds, ref rng);
                    int mass = 0;
                    for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int a = collapse.Result[y * w + x];
                        Assert.AreNotEqual(StructureCollapse.Undecided, a, $"{name} seed {seed}");
                        if (a < 0) continue;
                        if (table.TileInfos[a] != null && table.TileInfos[a].name == "RockMass") mass++;
                        if (x + 1 < w && collapse.Result[y * w + x + 1] >= 0)
                            Assert.IsTrue((table.Allow[a * 4 + (int)Direction.Right] & (1UL << collapse.Result[y * w + x + 1])) != 0, $"{name} seed {seed} at {x},{y}");
                        if (y + 1 < h && collapse.Result[(y + 1) * w + x] >= 0)
                            Assert.IsTrue((table.Allow[a * 4 + (int)Direction.Up] & (1UL << collapse.Result[(y + 1) * w + x])) != 0, $"{name} seed {seed} at {x},{y}");
                    }
                    Assert.GreaterOrEqual(mass / (float)(w * h), 0.5f, $"{name} seed {seed}: share of rock mass cells");
                }
                finally
                {
                    collapse.Dispose();
                }
            }
        }
    }

    [Test]
    public void RunningTheMenuAgainKeepsTheAssetsAndListsEachRockOnce()
    {
        string[] before = Guids();
        Assert.IsTrue(EditorApplication.ExecuteMenuItem(MenuPath), "menu item " + MenuPath + " not found");
        CollectionAssert.AreEquivalent(before, Guids(), "same assets, same GUIDs");

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(GeneratorPath);
        Assert.IsNotNull(prefab, GeneratorPath);
        ChunkGenerationSettings settings = prefab.GetComponentInChildren<MapGenerator>(true).Settings;
        foreach (string name in Outcrops)
            Assert.AreEqual(1, settings.structurePresets.Count(p => p == _presets[name]), name + " in the structure list");
        foreach (string name in new[] { "Pebble", "Stone" })
        {
            var profile = AssetDatabase.LoadAssetAtPath<ObjectSpawnProfileSO>(ProfileFolder + "/" + name + "SpawnProfile.asset");
            Assert.AreEqual(1, settings.spawnProfiles.Count(p => p == profile), name + " in the spawn list");
        }
    }

    private static string[] Guids()
    {
        var all = new List<string>();
        foreach (string folder in new[] { OutcropFolder, InfoFolder + "/Rocks" })
            foreach (string guid in AssetDatabase.FindAssets("t:ScriptableObject", new[] { folder }))
                all.Add(guid + ":" + AssetDatabase.GUIDToAssetPath(guid));
        all.Sort();
        return all.ToArray();
    }
}
