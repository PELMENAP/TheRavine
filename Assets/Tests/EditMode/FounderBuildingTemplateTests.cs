using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

// The founder templates written by Tools/Ravine/Buildings/Create Founder Templates. The first run creates them when the folder is empty.
[Category("Assets")]
public class FounderBuildingTemplateTests
{
    private const string Folder = "Assets/Scripts/EntitySystem/AI/Buildings/Founders";
    private const string MenuPath = "Tools/Ravine/Buildings/Create Founder Templates";
    private const int Seeds = 40;
    private const int First = GeneticParameters.IdxBuildRadius;
    private const int Last = GeneticParameters.IdxBuildMaterial;

    private static readonly string[] Names = { "LeanTo", "RoundHut", "LongHouse", "WatchPost", "Corral" };

    private readonly Dictionary<string, FounderBuildingTemplate> _templates = new();
    private readonly List<Object> _owned = new();

    [OneTimeSetUp]
    public void LoadTemplates()
    {
        if (Find().Count < Names.Length)
            Assert.IsTrue(EditorApplication.ExecuteMenuItem(MenuPath), "menu item " + MenuPath + " not found");

        foreach (KeyValuePair<string, FounderBuildingTemplate> pair in Find()) _templates.Add(pair.Key, pair.Value);
        foreach (string name in Names) Assert.IsTrue(_templates.ContainsKey(name), name + " is not under " + Folder);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object o in _owned) Object.DestroyImmediate(o);
        _owned.Clear();
    }

    private static Dictionary<string, FounderBuildingTemplate> Find()
    {
        var found = new Dictionary<string, FounderBuildingTemplate>();
        foreach (string guid in AssetDatabase.FindAssets("t:FounderBuildingTemplate", new[] { Folder }))
        {
            var template = AssetDatabase.LoadAssetAtPath<FounderBuildingTemplate>(AssetDatabase.GUIDToAssetPath(guid));
            if (template != null) found[template.name] = template;
        }
        return found;
    }

    private static BuildingLimits Limits() => new BuildingLimits(384, 8, 12, 4, 1.2f, 0f);

    // The shape of a developed plan: footprint extents, wall levels, the cells above the walls and the highest level used.
    private readonly struct Shape
    {
        public readonly int Length, Width, WallLevels, RoofCells, TopLevel;

        public Shape(BuildPlan plan)
        {
            Length = 2 * plan.HalfX + 1;
            Width = 2 * plan.HalfY + 1;
            WallLevels = plan.Height;
            RoofCells = 0;
            TopLevel = 0;
            for (int i = 0; i < plan.CellCount; i++)
            {
                int level = plan.CellAt(i).Level;
                if (level >= plan.Height) RoofCells++;
                if (level > TopLevel) TopLevel = level;
            }
        }
    }

    private Shape MeanShape(string name, uint seed)
    {
        GeneticParameters genes = GeneticParameters.Neutral;
        _templates[name].WriteMean(ref genes);
        var plan = new BuildPlan();
        var limits = Limits();
        var rng = new XorShift32(seed);
        Assert.IsTrue(BuildingDevelopment.Develop(in genes, new FlatProbe(), in limits, new[] { 40 }, ref rng, plan), $"{name} seed {seed}");
        return new Shape(plan);
    }

    [Test]
    public void LeanToHasEightWallLevelsAndARoof()
    {
        for (uint seed = 1; seed <= Seeds; seed++)
        {
            Shape shape = MeanShape("LeanTo", seed);
            Assert.AreEqual(8, shape.WallLevels, $"seed {seed}");
            Assert.AreEqual(5, shape.Length, $"seed {seed}: radius 2");
            Assert.Greater(shape.RoofCells, 0, $"seed {seed}");
        }
    }

    [Test]
    public void RoundHutIsRoundAndRoofed()
    {
        for (uint seed = 1; seed <= Seeds; seed++)
        {
            Shape shape = MeanShape("RoundHut", seed);
            Assert.AreEqual(shape.Length, shape.Width, $"seed {seed}");
            Assert.That(shape.Length, Is.InRange(7, 9), $"seed {seed}");
            Assert.AreEqual(8, shape.WallLevels, $"seed {seed}");
            Assert.Greater(shape.RoofCells, 0, $"seed {seed}");
        }
    }

    [Test]
    public void LongHouseIsAtLeastTwiceAsLongAsWide()
    {
        for (uint seed = 1; seed <= Seeds; seed++)
        {
            Shape shape = MeanShape("LongHouse", seed);
            Assert.GreaterOrEqual(shape.Length, 2 * shape.Width, $"seed {seed}");
            Assert.AreEqual(8, shape.WallLevels, $"seed {seed}");
        }
    }

    [Test]
    public void WatchPostReachesTwelveLevelsUnderASmallRoof()
    {
        for (uint seed = 1; seed <= Seeds; seed++)
        {
            Shape shape = MeanShape("WatchPost", seed);
            Assert.GreaterOrEqual(shape.WallLevels, 12, $"seed {seed}");
            Assert.GreaterOrEqual(shape.TopLevel, 12, $"seed {seed}");
            Assert.Greater(shape.RoofCells, 0, $"seed {seed}");
            Assert.LessOrEqual(shape.RoofCells, 7, $"seed {seed}");
            Assert.AreEqual(5, shape.Length, $"seed {seed}: radius 2");
        }
    }

    [Test]
    public void CorralHasNoCellAboveTheGround()
    {
        for (uint seed = 1; seed <= Seeds; seed++)
        {
            Shape shape = MeanShape("Corral", seed);
            Assert.AreEqual(0, shape.TopLevel, $"seed {seed}");
            Assert.AreEqual(0, shape.RoofCells, $"seed {seed}");
            Assert.GreaterOrEqual(shape.Length, 13, $"seed {seed}: radius 6 or more");
        }
    }

    [Test]
    public void FoundersDrawAroundTheMeanAndTouchOnlyBuildingGenes()
    {
        foreach (string name in Names)
        {
            GeneticParameters start = GeneticParameters.Neutral;
            GeneticParameters mean = start;
            _templates[name].WriteMean(ref mean);

            bool moved = false;
            for (int n = 0; n < 50; n++)
            {
                GeneticParameters founder = start;
                _templates[name].WriteFounder(ref founder);
                var f = GeneticParameters.AsReadOnlySpan(in founder);
                var s = GeneticParameters.AsReadOnlySpan(in start);
                var m = GeneticParameters.AsReadOnlySpan(in mean);
                for (int g = 0; g < f.Length; g++)
                {
                    var (min, max, _) = GeneticParameters.ParameterRanges[g];
                    if (g < First || g > Last)
                    {
                        Assert.AreEqual(s[g], f[g], $"{name} gene {g} is not a building gene");
                        continue;
                    }
                    Assert.That(f[g], Is.InRange(min, max), $"{name} gene {g}");
                    Assert.LessOrEqual(Mathf.Abs(f[g] - m[g]), 0.5f * (max - min), $"{name} gene {g} strays from its mean");
                    moved |= !Mathf.Approximately(f[g], m[g]);
                }
            }
            Assert.IsTrue(moved, name + " founders are the mean, not a draw around it");
        }
    }

    [Test]
    public void RulesDrawTemplatesByWeight()
    {
        var rules = ScriptableObject.CreateInstance<SimulationRules>();
        _owned.Add(rules);
        Assert.IsNull(rules.DrawFounderBuilding(), "no templates listed");

        var so = new SerializedObject(rules);
        SerializedProperty list = so.FindProperty("founderBuildingTemplates");
        list.arraySize = 2;
        list.GetArrayElementAtIndex(0).FindPropertyRelative("template").objectReferenceValue = _templates["Corral"];
        list.GetArrayElementAtIndex(0).FindPropertyRelative("weight").floatValue = 0f;
        list.GetArrayElementAtIndex(1).FindPropertyRelative("template").objectReferenceValue = _templates["WatchPost"];
        list.GetArrayElementAtIndex(1).FindPropertyRelative("weight").floatValue = 3f;
        so.ApplyModifiedPropertiesWithoutUndo();

        for (int i = 0; i < 50; i++) Assert.AreSame(_templates["WatchPost"], rules.DrawFounderBuilding(), "a zero weight is never drawn");

        list.GetArrayElementAtIndex(0).FindPropertyRelative("weight").floatValue = 3f;
        so.ApplyModifiedPropertiesWithoutUndo();
        var drawn = new HashSet<FounderBuildingTemplate>();
        for (int i = 0; i < 200; i++) drawn.Add(rules.DrawFounderBuilding());
        Assert.AreEqual(2, drawn.Count, "equal weights draw both");

        list.GetArrayElementAtIndex(0).FindPropertyRelative("weight").floatValue = 0f;
        list.GetArrayElementAtIndex(1).FindPropertyRelative("weight").floatValue = 0f;
        so.ApplyModifiedPropertiesWithoutUndo();
        Assert.IsNull(rules.DrawFounderBuilding(), "all weights zero");
    }

    [Test]
    public void RunningTheMenuAgainKeepsTheTemplates()
    {
        string[] before = Guids();
        Assert.IsTrue(EditorApplication.ExecuteMenuItem(MenuPath), "menu item " + MenuPath + " not found");
        CollectionAssert.AreEquivalent(before, Guids(), "same assets, same GUIDs");
        Assert.AreEqual(Names.Length, before.Length);
    }

    private static string[] Guids()
        => AssetDatabase.FindAssets("t:FounderBuildingTemplate", new[] { Folder })
            .Select(g => g + ":" + AssetDatabase.GUIDToAssetPath(g)).OrderBy(x => x).ToArray();
}
