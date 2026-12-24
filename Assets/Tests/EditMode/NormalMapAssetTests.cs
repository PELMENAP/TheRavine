using NUnit.Framework;
using UnityEditor;
using UnityEngine;

public class NormalMapAssetTests
{
    [Test]
    public void SurfaceNormalsHoldEveryGroundLayerThenRockAndSnow()
    {
        var normals = AssetDatabase.LoadAssetAtPath<Texture2DArray>(NormalMapSetup.Folder + "SurfaceNormals.png");
        var albedo = AssetDatabase.LoadAssetAtPath<Texture2DArray>("Assets/Sprites/TerrainTextureArray.asset");
        Assert.IsNotNull(normals);
        Assert.AreEqual(NormalMapSetup.SurfaceLayers, normals.depth);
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
        var importer = AssetImporter.GetAtPath(NormalMapSetup.Folder + map + ".png") as TextureImporter;
        Assert.IsNotNull(importer);
        Assert.AreEqual(TextureImporterType.NormalMap, importer.textureType);
    }
}
