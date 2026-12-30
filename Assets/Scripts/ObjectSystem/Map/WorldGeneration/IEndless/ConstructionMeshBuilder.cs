using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheRavine.Generator.EndlessGenerators
{
    internal sealed class ConstructionMeshBuilder
    {
        private readonly List<Vector3> vertices = new(256);
        private readonly List<Vector3> normals = new(256);
        private readonly List<Vector3> texture = new(256);
        private readonly List<Color32> colors = new(256);
        private readonly List<int> indices = new(384);
        private readonly bool linearColors = QualitySettings.activeColorSpace == ColorSpace.Linear;

        public int FaceCount => indices.Count / 6;

        public void Clear()
        {
            vertices.Clear();
            normals.Clear();
            texture.Clear();
            colors.Clear();
            indices.Clear();
        }

        public void Add(in ConstructionCoverage.Surface surface, Bounds original, in ConstructionAppearanceCatalog.Appearance appearance, Vector3 origin)
        {
            var face = surface.Face;
            Rect area = surface.Area;
            Vector3 min = original.min;
            Vector3 max = original.max;
            bool xFace = face == ConstructionCoverage.Face.West || face == ConstructionCoverage.Face.East;
            bool yFace = face == ConstructionCoverage.Face.Bottom || face == ConstructionCoverage.Face.Top;
            bool positive = ((int)face & 1) != 0;
            Vector2 uvMin = new(xFace ? min.z : min.x, yFace ? min.z : min.y);
            Vector2 uvSize = new(xFace ? max.z - min.z : max.x - min.x, yFace ? max.z - min.z : max.y - min.y);
            Vector3 axis = xFace ? Vector3.right : yFace ? Vector3.up : Vector3.forward;
            Vector3 normal = positive ? axis : -axis;
            Color32 tint = linearColors ? (Color32)((Color)appearance.tint).linear : appearance.tint;
            ConstructionAppearanceCatalog.FaceStyle style = appearance.Face((int)face);
            int start = vertices.Count;

            for (int corner = 0; corner < 4; corner++)
            {
                float u = corner == 0 || corner == 3 ? area.xMin : area.xMax;
                float v = corner < 2 ? area.yMin : area.yMax;
                float plane = surface.Plane;
                Vector3 p = xFace ? new Vector3(plane, v, u) : yFace ? new Vector3(u, plane, v) : new Vector3(u, v, plane);
                Vector2 uv = style.Orient(new Vector2((u - uvMin.x) / uvSize.x, (v - uvMin.y) / uvSize.y));
                vertices.Add(p - origin);
                normals.Add(normal);
                texture.Add(new Vector3(uv.x, uv.y, style.layer));
                colors.Add(tint);
            }

            bool forward = xFace || yFace ? !positive : positive;
            indices.Add(start);
            indices.Add(start + (forward ? 1 : 2));
            indices.Add(start + (forward ? 2 : 1));
            indices.Add(start);
            indices.Add(start + (forward ? 2 : 3));
            indices.Add(start + (forward ? 3 : 2));
        }

        public void Publish(Mesh mesh)
        {
            mesh.Clear();
            mesh.indexFormat = vertices.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, texture);
            mesh.SetColors(colors);
            mesh.subMeshCount = 1;
            mesh.SetTriangles(indices, 0, true);
        }

        public static Mesh CreateCube(in ConstructionAppearanceCatalog.Appearance appearance)
        {
            var builder = new ConstructionMeshBuilder();
            var bounds = new Bounds(Vector3.zero, Vector3.one);
            var area = Rect.MinMaxRect(-0.5f, -0.5f, 0.5f, 0.5f);
            for (int i = 0; i < 6; i++)
            {
                var face = new ConstructionCoverage.Surface((ConstructionCoverage.Face)i, (i & 1) == 0 ? -0.5f : 0.5f, area);
                builder.Add(in face, bounds, in appearance, Vector3.zero);
            }

            var mesh = new Mesh { name = "Construction block" };
            builder.Publish(mesh);
            return mesh;
        }
    }
}
