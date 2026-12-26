using NUnit.Framework;
using UnityEditor;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.U2D;

namespace TheRavine.Tests.EditMode
{
    public class ItemModelAssetTests
    {
        private const string Folder = "Assets/Prefabs/Structs/Enviroment/";

        [Test]
        public void InventoryAtlasContainsSlotAndDragSpritesOnce()
        {
            const string path = "Assets/Sprites/UI/InventoryIcons.spriteatlasv2";
            var atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(path);
            Assert.IsNotNull(atlas, path);
            var importer = (SpriteAtlasImporter)AssetImporter.GetAtPath(path);
            Assert.IsTrue(importer.includeInBuild);
            Assert.IsFalse(importer.packingSettings.enableRotation);
            Assert.IsFalse(importer.packingSettings.enableTightPacking);
            Assert.AreEqual(FilterMode.Point, importer.textureSettings.filterMode);

            var database = AssetDatabase.LoadAssetAtPath<DataItems>("Assets/Scripts/ScriptableData/Item/BaseData.asset");
            Assert.IsNotNull(database);
            Object[] sprites = atlas.GetPackables();
            CollectionAssert.AllItemsAreUnique(sprites);
            foreach (InventoryItemInfo item in database.data)
            {
                if (item.spriteIcon != null) CollectionAssert.Contains(sprites, item.spriteIcon, item.id);
                if (item.infoSprite != null) CollectionAssert.Contains(sprites, item.infoSprite, item.id);
            }
        }

        [TestCase("Branch", 2)]
        [TestCase("Bark", 2)]
        [TestCase("Charcoal", 2)]
        [TestCase("Ration", 2)]
        [TestCase("Resin", 2)]
        [TestCase("Torch", 2)]
        [TestCase("Thread", 3)]
        [TestCase("ThreadWad", 2)]
        public void ImportedBoxesShareOneRendererAndKeepAllFaces(string id, int boxes)
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + id + ".prefab");
            Assert.IsNotNull(root, id);
            var renderers = root.GetComponentsInChildren<MeshRenderer>();
            Assert.AreEqual(1, renderers.Length);
            Assert.IsTrue(renderers[0].enabled);
            Assert.AreEqual($"Assets/Material/Items/{id}.mat", AssetDatabase.GetAssetPath(renderers[0].sharedMaterial));
            Mesh mesh = renderers[0].GetComponent<MeshFilter>().sharedMesh;
            Mesh cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            Assert.AreEqual(1, mesh.subMeshCount);
            Assert.AreEqual(boxes * cube.GetIndexCount(0), mesh.GetIndexCount(0));
        }

        [Test]
        public void MaulKeepsSeparateStoneAndWood()
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "StoneMaul.prefab");
            Assert.IsNotNull(root);
            var renderers = root.GetComponentsInChildren<MeshRenderer>();
            Assert.AreEqual(2, renderers.Length);
            CollectionAssert.AreEquivalent(
                new[] { "Assets/Material/Items/SolidBlock.mat", "Assets/Material/Items/StoneMaul.mat" },
                System.Array.ConvertAll(renderers, renderer => AssetDatabase.GetAssetPath(renderer.sharedMaterial)));
        }
    }
}
