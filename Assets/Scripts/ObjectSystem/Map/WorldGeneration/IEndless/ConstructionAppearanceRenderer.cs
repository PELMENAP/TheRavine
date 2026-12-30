using System;
using System.Collections.Generic;
using TheRavine.ObjectControl;
using UnityEngine;

namespace TheRavine.Generator.EndlessGenerators
{
    internal sealed class ConstructionAppearanceRenderer : IDisposable
    {
        public const string ShaderPath = "Rendering/ConstructionBlock";
        private static readonly int LayersId = Shader.PropertyToID("_Layers");

        private struct Original
        {
            public MeshRenderer Renderer;
            public MeshFilter Filter;
            public Material Material;
            public Mesh Mesh;
        }

        private readonly Dictionary<PooledObject, Original> originals = new();
        private readonly Dictionary<ushort, Mesh> cubes = new();
        private Texture2DArray ownedTextures;
        public bool RepeatingTextures { get; private set; }
        public Material Material { get; private set; }

        public bool Apply(PooledObject obj, MeshRenderer renderer, MeshFilter filter, in ConstructionAppearanceCatalog.Appearance appearance)
        {
            if (!EnsureMaterial()) return false;
            if (!originals.ContainsKey(obj))
                originals.Add(obj, new Original { Renderer = renderer, Filter = filter, Material = renderer.sharedMaterial, Mesh = filter.sharedMesh });
            if (!cubes.TryGetValue(appearance.id, out Mesh mesh))
                cubes.Add(appearance.id, mesh = ConstructionMeshBuilder.CreateCube(in appearance));
            renderer.sharedMaterial = Material;
            filter.sharedMesh = mesh;
            return true;
        }

        public void Restore(PooledObject obj)
        {
            if (obj == null || !originals.Remove(obj, out Original original)) return;
            if (original.Renderer != null) original.Renderer.sharedMaterial = original.Material;
            if (original.Filter != null) original.Filter.sharedMesh = original.Mesh;
        }

        private bool EnsureMaterial()
        {
            if (Material != null) return true;
            if (!SystemInfo.supports2DArrayTextures) return false;
            Shader shader = Resources.Load<Shader>(ShaderPath);
            if (shader == null || !shader.isSupported) return false;
            Texture2DArray textures = ConstructionAppearanceCatalog.Active?.Textures;
            if (textures == null) textures = ownedTextures = ConstructionAppearanceCatalog.CreateBuiltInTextures();
            RepeatingTextures = textures.wrapModeU == TextureWrapMode.Repeat && textures.wrapModeV == TextureWrapMode.Repeat;
            Material = new Material(shader) { name = "Near construction", enableInstancing = true };
            Material.SetTexture(LayersId, textures);
            return true;
        }

        public void Dispose()
        {
            foreach (var original in originals.Values)
            {
                if (original.Renderer != null) original.Renderer.sharedMaterial = original.Material;
                if (original.Filter != null) original.Filter.sharedMesh = original.Mesh;
            }
            originals.Clear();
            foreach (Mesh mesh in cubes.Values) UnityEngine.Object.Destroy(mesh);
            cubes.Clear();
            if (Material != null) UnityEngine.Object.Destroy(Material);
            if (ownedTextures != null) UnityEngine.Object.Destroy(ownedTextures);
        }
    }
}
