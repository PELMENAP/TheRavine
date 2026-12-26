using UnityEditor;
using UnityEngine;

namespace TheRavine.Editor
{
    public static class ItemModelAssets
    {
        public const string MaterialPath = ThingTool.MaterialFolder + "/VertexColor.mat";
        public const string MeshFolder = "Assets/Meshes/Items";
        public const float Stone = 0.5f;
        public const float Wood = 1f;

        public static Material SharedMaterial()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material != null) return material;

            var shader = Shader.Find(RemainsMenu.ShaderName);
            if (shader == null) throw new System.InvalidOperationException(RemainsMenu.ShaderName);
            material = new Material(shader);
            material.SetFloat("_ItemSurfaces", 1f);
            material.EnableKeyword("_ITEM_SURFACES");
            SetMissingNormals(material);
            RemainsMenu.EnsureFolder("Assets/Material", "Items");
            AssetDatabase.CreateAsset(material, MaterialPath);
            return material;
        }

        public static void SetMissingNormals(Material material)
        {
            if (material.GetTexture("_BumpMap") == null) material.SetTexture("_BumpMap", Normal("BranchNormal"));
            if (material.GetTexture("_StoneNormal") == null) material.SetTexture("_StoneNormal", Normal("BlockNormal"));
        }

        private static Texture2D Normal(string name)
        {
            string path = NormalMapSetup.Folder + name + ".png";
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture == null) throw new System.InvalidOperationException(path);
            return texture;
        }

        // Source boxes stay editable. Every size of stone uses the same unit mesh.
        public static Mesh Box(string name, Color tint, float surface = 0f)
        {
            string path = $"{MeshFolder}/{name}.mesh";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh != null) return mesh;

            mesh = Object.Instantiate(Resources.GetBuiltinResource<Mesh>("Cube.fbx"));
            mesh.name = name;
            if (PlayerSettings.colorSpace == ColorSpace.Linear) tint = tint.linear;
            tint.a = surface;
            var colors = new Color[mesh.vertexCount];
            System.Array.Fill(colors, tint);
            mesh.colors = colors;
            RemainsMenu.EnsureFolder("Assets/Meshes", "Items");
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }
    }
}
