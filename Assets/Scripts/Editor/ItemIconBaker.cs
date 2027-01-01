using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Pool;

namespace TheRavine.Editor
{
    // Orthographic software preview. The editor and headless builds use the same LOD, light and transparent background.
    public static class ItemIconBaker
    {
        public const string Folder = "Assets/Sprites/UI/Items";
        private const int Size = 48;
        private const int Samples = 3;
        private const int Resolution = Size * Samples;
        private const int Margin = 3;
        private static readonly Vector3 Light = new Vector3(-0.55f, 0.85f, -0.35f).normalized;

        private struct Part
        {
            public Vector3[] Points;
            public Color[] Colors;
            public int[] Indices;
            public int Count;
        }

        public static string PathFor(string id) => $"{Folder}/{id}Icon.png";

        public static void Update(InventoryItemInfo item)
        {
            if (string.IsNullOrEmpty(item.id) || item.prefab == null || ItemPipelineStubs.IsStub(item.prefab)) return;
            bool missing = item.spriteIcon == null || ItemPipelineStubs.IsStub(item.spriteIcon);
            if (!missing && AssetDatabase.GetAssetPath(item.spriteIcon) != PathFor(item.id)) return;
            string path = AssetDatabase.GetAssetPath(item.prefab);
            if (!path.StartsWith("Assets/") || path.StartsWith("Assets/Packages/") || path.StartsWith("Assets/Plugins/")) return;
            Hash128 hash = AssetDatabase.GetAssetDependencyHash(path);
            bool missingDrag = item.infoSprite == null || ItemPipelineStubs.IsStub(item.infoSprite);
            string cacheKey = $"TheRavine.ItemIconBaker.{item.id}";
            string hashText = hash.ToString();
            if (!missing && !missingDrag && File.Exists(PathFor(item.id)) && SessionState.GetString(cacheKey, null) == hashText) return;
            Sprite icon = Bake(item.id, item.prefab);
            if (icon == null) return;
            SessionState.SetString(cacheKey, hashText);
            if (!missing && !missingDrag) return;
            using var so = new SerializedObject(item);
            if (missing) so.FindProperty("_spriteIcon").objectReferenceValue = icon;
            if (missingDrag) so.FindProperty("_infoSprite").objectReferenceValue = icon;
            if (so.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(item);
        }

        public static Sprite Bake(string id, GameObject prefab)
        {
            if (prefab == null || string.IsNullOrEmpty(id) || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                id.Contains('/') || id.Contains('\\')) return null;
            // A mixed prefab can contain helper meshes unrelated to the visible sprite.
            if (prefab.GetComponentInChildren<SpriteRenderer>() != null || prefab.GetComponentInChildren<SkinnedMeshRenderer>() != null) return null;
            var parts = Project(id, prefab, out Bounds bounds);
            float span = Mathf.Max(bounds.size.x, bounds.size.y);
            if (parts.Count == 0 || span <= 0f) return null;

            var pixels = new Color[Resolution * Resolution];
            var depth = new float[pixels.Length];
            System.Array.Fill(depth, float.PositiveInfinity);
            // Keep the smaller grid pieces visibly smaller than their two-cell counterparts.
            if (id == SolidBlockTool.ItemId || id == CraftMenu.ChunkId) span /= 0.72f;
            float scale = (Size - Margin * 2) * Samples / span;
            foreach (Part part in parts)
            {
                for (int i = 0; i < part.Points.Length; i++)
                    part.Points[i] = (part.Points[i] - bounds.center) * scale + new Vector3(Resolution / 2f, Resolution / 2f, 0f);
                for (int i = 0; i < part.Count; i += 3)
                    Triangle(part, part.Indices[i], part.Indices[i + 1], part.Indices[i + 2], pixels, depth);
            }

            Color32[] result = Resolve(pixels);
            if (!System.Array.Exists(result, c => c.a != 0)) return null;
            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
            try
            {
                texture.SetPixels32(result);
                return Save(PathFor(id), texture.EncodeToPNG());
            }
            finally { Object.DestroyImmediate(texture); }
        }

        private static List<Part> Project(string id, GameObject prefab, out Bounds bounds)
        {
            var parts = new List<Part>();
            bounds = default;
            bool linear = PlayerSettings.colorSpace == ColorSpace.Linear;
            // The radio and slot machine face +Z. Look down more steeply on things lying on the ground.
            Vector3 eye = id switch
            {
                RadioMenu.RadioId or SlotMachineMenu.MachineId => new Vector3(-0.35f, 0.28f, 1f),
                CraftMenu.ChunkId or StoneToolsMenu.SlabId or StoneToolsMenu.MassId => new Vector3(0.52f, 0.54f, 1f),
                _ => new Vector3(-0.65f, 0.85f, 1f)
            };
            var view = Matrix4x4.Rotate(Quaternion.Inverse(Quaternion.LookRotation(-eye, Vector3.up)));
            using var pooled = ListPool<MeshRenderer>.Get(out var renderers);
            prefab.GetComponentsInChildren(false, renderers);
            foreach (MeshRenderer renderer in renderers)
            {
                if (!renderer.enabled || !renderer.TryGetComponent(out MeshFilter filter)) continue;
                Mesh mesh = filter.sharedMesh;
                Material material = renderer.sharedMaterial;
                if (mesh == null || !mesh.isReadable || mesh.subMeshCount != 1 || material == null ||
                    mesh.GetTopology(0) != MeshTopology.Triangles) return new List<Part>();

                Matrix4x4 model = view * prefab.transform.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                Matrix4x4 normalMatrix = Mathf.Abs(model.determinant) > 1e-12f ? model.inverse.transpose : Matrix4x4.identity;
                var part = new Part { Points = mesh.vertices, Colors = mesh.colors, Indices = mesh.GetIndices(0) };
                part.Count = part.Indices.Length;
                if (mesh.lodCount > 1)
                {
                    MeshLodRange lod = mesh.GetLod(0, 0);
                    int start = (int)lod.indexStart;
                    part.Count = (int)lod.indexCount;
                    if (start < 0 || part.Count < 0 || start + part.Count > part.Indices.Length) return new List<Part>();
                    if (start != 0) System.Array.Copy(part.Indices, start, part.Indices, 0, part.Count);
                }
                Vector3[] normals = mesh.normals;
                bool unlit = material.shader != null && material.shader.name.Contains("Unlit", System.StringComparison.OrdinalIgnoreCase);
                Color tint = material.HasProperty("_BaseColor")
                    ? material.GetColor("_BaseColor")
                    : material.HasProperty("_Color") ? material.GetColor("_Color") : Color.white;
                if (linear) tint = tint.linear;
                if (part.Colors.Length == 0)
                {
                    part.Colors = new Color[part.Points.Length];
                    System.Array.Fill(part.Colors, Color.white);
                }
                for (int i = 0; i < part.Points.Length; i++)
                {
                    part.Points[i] = model.MultiplyPoint3x4(part.Points[i]);
                    Vector3 normal = normals.Length == 0 ? Vector3.back : normalMatrix.MultiplyVector(normals[i]).normalized;
                    float light = unlit ? 1f : 0.43f + 0.17f * normal.y + 0.9f * Mathf.Max(0f, Vector3.Dot(normal, Light));
                    Color color = part.Colors[i] * tint * light;
                    color.a = 1f;
                    part.Colors[i] = linear ? color.gamma : color;
                }
                if (part.Count == 0) continue;
                if (parts.Count == 0) bounds = new Bounds(part.Points[part.Indices[0]], Vector3.zero);
                for (int i = 0; i < part.Count; i++) bounds.Encapsulate(part.Points[part.Indices[i]]);
                parts.Add(part);
            }
            return parts;
        }

        private static void Triangle(Part part, int a, int b, int c, Color[] pixels, float[] depth)
        {
            Vector3 p = part.Points[a], q = part.Points[b], r = part.Points[c];
            Vector3 u = q - p, v = r - p;
            float area = u.x * v.y - u.y * v.x;
            if (Mathf.Abs(area) < 0.0001f) return;
            Vector3 min = Vector3.Min(p, Vector3.Min(q, r)), max = Vector3.Max(p, Vector3.Max(q, r));
            int minY = Mathf.Max(0, Mathf.FloorToInt(min.y)), maxY = Mathf.Min(Resolution - 1, Mathf.CeilToInt(max.y));
            int minX = Mathf.Max(0, Mathf.FloorToInt(min.x)), maxX = Mathf.Min(Resolution - 1, Mathf.CeilToInt(max.x));
            for (int y = minY; y <= maxY; y++)
                for (int x = minX; x <= maxX; x++)
                {
                    float dx = x + 0.5f - p.x, dy = y + 0.5f - p.y;
                    float s = (dx * v.y - dy * v.x) / area, t = (dy * u.x - dx * u.y) / area;
                    if (s < 0f || t < 0f || s + t > 1f) continue;
                    int index = y * Resolution + x;
                    float z = p.z + s * u.z + t * v.z;
                    if (z >= depth[index]) continue;
                    depth[index] = z;
                    pixels[index] = part.Colors[a] * (1f - s - t) + part.Colors[b] * s + part.Colors[c] * t;
                }
        }

        private static Color32[] Resolve(Color[] pixels)
        {
            var result = new Color32[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    Color sum = Color.clear;
                    for (int j = 0; j < Samples; j++)
                        for (int i = 0; i < Samples; i++)
                            sum += pixels[(y * Samples + j) * Resolution + x * Samples + i];
                    if (sum.a == 0f) continue;
                    float coverage = sum.a / (Samples * Samples);
                    sum /= sum.a;
                    sum.a = coverage;
                    result[y * Size + x] = sum;
                }
            return result;
        }

        private static Sprite Save(string path, byte[] png)
        {
            RemainsMenu.EnsureFolder("Assets/Sprites/UI", "Items");
            if (!File.Exists(path) || !System.Linq.Enumerable.SequenceEqual(File.ReadAllBytes(path), png))
            {
                File.WriteAllBytes(path, png);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            }
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return null;
            if (importer.textureType != TextureImporterType.Sprite || importer.spriteImportMode != SpriteImportMode.Single ||
                importer.filterMode != FilterMode.Point || importer.mipmapEnabled || importer.spritePixelsPerUnit != Size ||
                importer.textureCompression != TextureImporterCompression.Uncompressed)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spritePixelsPerUnit = Size;
                importer.filterMode = FilterMode.Point;
                importer.mipmapEnabled = false;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }
    }
}
