using NUnit.Framework;
using UnityEditor;
using UnityEngine;

[Category("Assets")]
public class RemainsAssetTests
{
    private const string MenuPath = "Tools/TheRavine/Setup/World Objects/Build Stumps, Logs, Meat and Saplings";
    private const string Structs = "Assets/Prefabs/Structs/";

    [OneTimeSetUp]
    public void BuildAssets()
    {
        if (Load("spruce/SPRUCE_SAPLING").GetComponent<RemainsPlacer>() == null)
            Assert.IsTrue(EditorApplication.ExecuteMenuItem(MenuPath), "menu item " + MenuPath + " not found");
    }

    [TestCase("birch/STUMP")]
    [TestCase("birch/DEAD_BIRCH")]
    [TestCase("spruce/SPRUSE_STUMP")]
    [TestCase("spruce/DEAD_SPRUCE")]
    [TestCase("birch/BIRCH_SAPLING")]
    [TestCase("spruce/SPRUCE_SAPLING")]
    [TestCase("Corpse/Corpse")]
    public void EveryVariantIsAMeshWithFallingDetail(string prefab)
    {
        GameObject root = Load(prefab);
        Assert.IsNull(root.GetComponentInChildren<SpriteRenderer>(true));
        Assert.IsNotNull(root.GetComponentInChildren<MeshRenderer>(true).sharedMaterial);

        SerializedProperty variants = new SerializedObject(root.GetComponent<RemainsPlacer>()).FindProperty("variants");
        Assert.Greater(variants.arraySize, 1);
        for (int i = 0; i < variants.arraySize; i++)
        {
            var mesh = (Mesh)variants.GetArrayElementAtIndex(i).objectReferenceValue;
            Assert.AreEqual(3, mesh.lodCount, mesh.name);
            for (int lod = 1; lod < mesh.lodCount; lod++)
                Assert.Less(mesh.GetLod(0, lod).indexCount, mesh.GetLod(0, lod - 1).indexCount, mesh.name);
        }
    }

    [TestCase("birch/DEAD_BIRCH")]
    [TestCase("spruce/DEAD_SPRUCE")]
    public void TheTrunkTurnsTogetherWithItsCapsule(string prefab)
    {
        GameObject root = Load(prefab);
        Assert.AreSame(root.GetComponentInChildren<MeshFilter>(true).gameObject, root.GetComponentInChildren<CapsuleCollider>(true).gameObject);
    }

    private static GameObject Load(string prefab)
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(Structs + prefab + ".prefab");
        Assert.IsNotNull(asset, prefab);
        return asset;
    }
}
