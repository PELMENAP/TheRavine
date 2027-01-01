using System.Linq;
using NUnit.Framework;
using UnityEditor;
using TheRavine.Generator;
using TheRavine.ObjectControl;

[Category("Assets")]
public class BranchAssetTests
{
    private const string MenuPath = "Tools/TheRavine/Setup/World Objects/Create Branches";
    private const string ObjectPath = "Assets/Scripts/ObjectSystem/ObjectInfo/Environment/Branch.asset";
    private const string TreeFolder = "Assets/Scripts/ObjectSystem/ObjectInfo/Tree";
    private const string ProfileFolder = "Assets/Scripts/ObjectSystem/Map/WorldGeneration/ObjectGenerator/SpawnProfiles";

    private ObjectInfo _info;

    [OneTimeSetUp]
    public void LoadAssets()
    {
        if (AssetDatabase.LoadAssetAtPath<ObjectInfo>(ObjectPath) == null)
            Assert.IsTrue(EditorApplication.ExecuteMenuItem(MenuPath), "menu item " + MenuPath + " not found");
        _info = AssetDatabase.LoadAssetAtPath<ObjectInfo>(ObjectPath);
        Assert.IsNotNull(_info, ObjectPath);
    }

    [Test]
    public void ABranchIsFuel()
    {
        Assert.IsTrue(ObjectSensor.IsFuel(_info));
        Assert.AreNotEqual(0, _info.Id);
    }

    [TestCase("Birch")]
    [TestCase("Spruce")]
    public void ADeadTreeDropsOneAndTheForestStartsWithThem(string tree)
    {
        var pattern = AssetDatabase.LoadAssetAtPath<SpreadPattern>($"{TreeFolder}/{tree}/Dead/{tree}DeadPattern.asset");
        CollectionAssert.Contains(pattern.other, _info);

        var profile = AssetDatabase.LoadAssetAtPath<ObjectSpawnProfileSO>($"{ProfileFolder}/{tree}/{tree}BranchSpawnProfile.asset");
        Assert.IsNotNull(profile);
        Assert.AreSame(_info, profile.objectInfo);
    }

    [TestCase("Birch")]
    [TestCase("Spruce")]
    public void ALivingTreeDropsBranchesAndNeverALog(string tree)
    {
        ObjectInfoRegistry registry = AssetDatabase.FindAssets("t:ObjectInfoRegistry").Select(AssetDatabase.GUIDToAssetPath)
            .Select(AssetDatabase.LoadAssetAtPath<ObjectInfoRegistry>).First(r => r.objectInfos.Count > 0);
        registry.Rebuild();
        var treeInfo = AssetDatabase.LoadAssetAtPath<ObjectInfo>($"{TreeFolder}/{tree}/{tree}Info.asset");
        var rules = new NalRules(registry);
        try
        {
            NalSpeciesParams p = rules.Species[registry.DenseIndexOf(treeInfo.Id)];
            bool branch = false;
            for (int i = 0; i < p.LitterCount; i++)
            {
                ObjectInfo litter = registry.GetDense(rules.LitterDense[p.LitterStart + i]);
                Assert.IsTrue(litter.IsMaterial && litter.InstanceType == InstanceType.Interactable, litter.name);
                branch |= litter == _info;
            }
            Assert.IsTrue(branch);
        }
        finally
        {
            rules.Dispose();
        }
    }
}
