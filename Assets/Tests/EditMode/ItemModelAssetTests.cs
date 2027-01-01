using NUnit.Framework;
using UnityEditor;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.U2D;

namespace TheRavine.Tests.EditMode
{
    [Category("Assets")]
    public class ItemModelAssetTests
    {
        private const string Folder = "Assets/Prefabs/Structs/Enviroment/";
        private const string MaterialPath = "Assets/Material/Items/VertexColor.mat";

        [Test]
        public void InventoryAtlasContainsSlotAndDragSpritesOnce()
        {
            const string path = "Assets/Sprites/UI/InventoryIcons.spriteatlasv2";
            const string litPath = "Assets/Sprites/UI/InventoryIconsLit.spriteatlasv2";
            var atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(path);
            Assert.IsNotNull(atlas, path);
            var litAtlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(litPath);
            AssertAtlasSettings(path);
            if (litAtlas != null) AssertAtlasSettings(litPath);

            Object[] plainSprites = atlas.GetPackables();
            Object[] litSprites = litAtlas != null ? litAtlas.GetPackables() : System.Array.Empty<Object>();
            var all = new System.Collections.Generic.List<Object>(plainSprites.Length + litSprites.Length);
            all.AddRange(plainSprites);
            all.AddRange(litSprites);
            CollectionAssert.AllItemsAreUnique(all);

            foreach (Object sprite in plainSprites)
                Assert.IsFalse(HasSecondaryTextures(sprite), $"{sprite.name} has secondary textures in {path}");
            foreach (Object sprite in litSprites)
                Assert.IsTrue(HasSecondaryTextures(sprite), $"{sprite.name} lacks secondary textures in {litPath}");

            var database = AssetDatabase.LoadAssetAtPath<DataItems>("Assets/Scripts/ScriptableData/Item/BaseData.asset");
            Assert.IsNotNull(database);
            foreach (InventoryItemInfo item in database.data)
            {
                if (item.spriteIcon != null) CollectionAssert.Contains(all, item.spriteIcon, item.id);
                if (item.infoSprite != null) CollectionAssert.Contains(all, item.infoSprite, item.id);
            }
        }

        private static void AssertAtlasSettings(string path)
        {
            var importer = (SpriteAtlasImporter)AssetImporter.GetAtPath(path);
            Assert.IsTrue(importer.includeInBuild, path);
            Assert.IsFalse(importer.packingSettings.enableRotation, path);
            Assert.IsFalse(importer.packingSettings.enableTightPacking, path);
            Assert.AreEqual(FilterMode.Point, importer.textureSettings.filterMode, path);
            Assert.IsFalse(importer.textureSettings.generateMipMaps, path);
        }

        private static bool HasSecondaryTextures(Object sprite)
        {
            string assetPath = AssetDatabase.GetAssetPath(sprite);
            if (AssetImporter.GetAtPath(assetPath) is not TextureImporter importer) return false;
            SecondarySpriteTexture[] secondary = importer.secondarySpriteTextures;
            return secondary != null && secondary.Length > 0;
        }

        [TestCase("Branch", 2)]
        [TestCase("Bark", 2)]
        [TestCase("Charcoal", 2)]
        [TestCase("Ration", 2)]
        [TestCase("Resin", 2)]
        [TestCase("Torch", 2)]
        [TestCase("Thread", 3)]
        [TestCase("ThreadWad", 2)]
        [TestCase("StoneMaul", 2)]
        public void ImportedBoxesShareOneRendererAndKeepAllFaces(string id, int boxes)
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + id + ".prefab");
            Assert.IsNotNull(root, id);
            var renderers = root.GetComponentsInChildren<MeshRenderer>();
            Assert.AreEqual(1, renderers.Length);
            Assert.IsTrue(renderers[0].enabled);
            Assert.AreEqual(MaterialPath, AssetDatabase.GetAssetPath(renderers[0].sharedMaterial));
            Mesh mesh = renderers[0].GetComponent<MeshFilter>().sharedMesh;
            Mesh cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            Assert.AreEqual(1, mesh.subMeshCount);
            Assert.AreEqual(boxes * cube.GetIndexCount(0), mesh.GetIndexCount(0));
            Assert.AreEqual(mesh.vertexCount, mesh.colors.Length);
        }

        [Test]
        public void MaulKeepsBothStoneAndWoodInOneMesh()
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "StoneMaul.prefab");
            Assert.IsNotNull(root);
            var renderers = root.GetComponentsInChildren<MeshRenderer>();
            Assert.AreEqual(1, renderers.Length);
            Color[] colors = renderers[0].GetComponent<MeshFilter>().sharedMesh.colors;
            Assert.IsTrue(System.Array.Exists(colors, c => Mathf.Approximately(c.a, 0.5f) && Mathf.Approximately(c.r, c.b)));
            Assert.IsTrue(System.Array.Exists(colors, c => c.a == 0f && c.r > c.b));
        }

        [Test]
        public void ItemSurfaceSelectsBothNormalMaps()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            Assert.IsNotNull(material);
            Assert.IsTrue(material.IsKeywordEnabled("_ITEM_SURFACES"));
            Assert.AreEqual("BranchNormal", material.GetTexture("_BumpMap").name);
            Assert.AreEqual("BlockNormal", material.GetTexture("_StoneNormal").name);
        }

        [TestCase("Branch", 1f)]
        [TestCase("Radio", 0.15f)]
        [TestCase("SlotMachine", 0.2f)]
        [TestCase("SolidBlock", 0.5f)]
        [TestCase("RockMass", 0.5f)]
        [TestCase("RockSlab", 0.5f)]
        [TestCase("RockChunk", 0.5f)]
        public void ModelHasVertexSurfaceAndInventoryPreview(string id, float surface)
        {
            var item = AssetDatabase.LoadAssetAtPath<InventoryItemInfo>($"Assets/Scripts/ScriptableData/Item/ItemInfo/Environment/{id}.asset");
            Assert.IsNotNull(item, id);
            MeshRenderer renderer = item.prefab.GetComponentInChildren<MeshRenderer>();
            Assert.AreEqual(MaterialPath, AssetDatabase.GetAssetPath(renderer.sharedMaterial));
            Color[] colors = renderer.GetComponent<MeshFilter>().sharedMesh.colors;
            Assert.IsNotEmpty(colors);
            Assert.IsTrue(System.Array.TrueForAll(colors, c => Mathf.Abs(c.a - surface) < 0.001f));
            Assert.AreEqual($"Assets/Sprites/UI/Items/{id}Icon.png", AssetDatabase.GetAssetPath(item.spriteIcon));
            Assert.AreSame(item.spriteIcon, item.infoSprite);
            Assert.AreEqual(new Vector2(48, 48), item.spriteIcon.rect.size);
        }
    }
}
