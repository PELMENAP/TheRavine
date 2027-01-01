using NUnit.Framework;
using UnityEditor;
using UnityEngine;

[Category("Assets")]
public class NormalMapAssetTests
{
    private const string Folder = "Assets/Sprites/Textures/Normals/";
    private const int SurfaceLayers = 12;

    [Test]
    public void SurfaceNormalsHoldEveryGroundLayerThenRockAndSnow()
    {
        var normals = AssetDatabase.LoadAssetAtPath<Texture2DArray>(Folder + "SurfaceNormals.png");
        var albedo = AssetDatabase.LoadAssetAtPath<Texture2DArray>("Assets/Sprites/TerrainTextureArray.asset");
        Assert.IsNotNull(normals);
        Assert.AreEqual(SurfaceLayers, normals.depth);
        Assert.AreEqual(albedo.depth + 2, normals.depth);
        Assert.AreEqual(albedo.width, normals.width);
        Assert.Greater(normals.mipmapCount, 1);
    }

    [TestCase("BirchBarkNormal")]
    [TestCase("SpruceBarkNormal")]
    [TestCase("BranchNormal")]
    [TestCase("BlockNormal")]
    public void ObjectMapsImportAsNormalMaps(string map)
    {
        var importer = AssetImporter.GetAtPath(Folder + map + ".png") as TextureImporter;
        Assert.IsNotNull(importer);
        Assert.AreEqual(TextureImporterType.NormalMap, importer.textureType);
    }
}
