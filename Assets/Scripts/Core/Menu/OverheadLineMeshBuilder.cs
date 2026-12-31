using System.Collections.Generic;
using UnityEngine;

namespace TheRavine.Base
{
    /// <summary>
    /// Runtime-accessible procedural geometry for overhead trolleybus poles and hanging wires.
    /// Matches MenuEnvironmentMeshBuilder.BuildSupportPole / BuildOverheadWireMesh dimensions
    /// so gameplay transit and menu environment share consistent proportions without UnityEditor references.
    /// </summary>
    public static class OverheadLineMeshBuilder
    {
        public const float DefaultBaseSize = 0.16f;
        public const float DefaultTopSize = 0.10f;
        public const float DefaultArmLength = 2.4f;
        public const float DefaultArmCenterX = 1.1f;
        public const float DefaultArmDropY = 0.55f;
        public const float DefaultInsulatorDropY = 0.65f;
        public const float DefaultWireSeparation = 0.5f;
        public const float DefaultInsulatorCenterX = 1.90f;

        private const float Tau = Mathf.PI * 2f;

        public sealed class Surface
        {
            public readonly List<Vector3> Vertices = new();
            public readonly List<Vector3> Normals = new();
            public readonly List<Vector2> Uvs = new();
            public readonly List<Color> Colors = new();
            public readonly List<int> Triangles = new();

            public void Clear()
            {
                Vertices.Clear();
                Normals.Clear();
                Uvs.Clear();
                Colors.Clear();
                Triangles.Clear();
            }

            public int Add(Vector3 pos, Vector2 uv, Color color, Vector3? normal = null)
            {
                Vertices.Add(pos);
                Uvs.Add(uv);
                Colors.Add(color);
                Normals.Add(normal ?? Vector3.up);
                return Vertices.Count - 1;
            }

            public void Tri(int a, int b, int c)
            {
                Triangles.Add(a);
                Triangles.Add(b);
                Triangles.Add(c);
            }

            public void Quad(int a, int b, int c, int d)
            {
                Tri(a, b, c);
                Tri(a, c, d);
            }

            public Mesh ToMesh(string name, bool recalculateNormals = true)
            {
                var mesh = new Mesh { name = name };
                FillMesh(mesh, recalculateNormals);
                return mesh;
            }

            public void FillMesh(Mesh mesh, bool recalculateNormals = true)
            {
                mesh.Clear();
                mesh.SetVertices(Vertices);
                if (Normals.Count == Vertices.Count) mesh.SetNormals(Normals);
                mesh.SetUVs(0, Uvs);
                mesh.SetColors(Colors);
                mesh.SetTriangles(Triangles, 0);
                if (recalculateNormals) mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
            }
        }

        /// <summary>
        /// Builds a tapered support pole with optional stepped cross-arm, brace, and twin porcelain insulators.
        /// Insulators are separated by <paramref name="wireSeparation"/> around local x = DefaultInsulatorCenterX
        /// (offset the child by -DefaultInsulatorCenterX on X so the prefab origin sits centered beneath the wires).
        /// </summary>
        public static Surface BuildSupportPole(
            float height,
            bool withCrossArm = true,
            float wireSeparation = DefaultWireSeparation,
            float baseSize = DefaultBaseSize,
            float topSize = DefaultTopSize,
            Surface target = null)
        {
            var s = target ?? new Surface();
            s.Clear();
            height = Mathf.Max(height, 1f);
            float mastTop = height + (withCrossArm ? DefaultInsulatorDropY : 0f);
            AddTaperedBox(s, Vector3.zero, mastTop, baseSize, topSize, new Color(0.28f, 0.05f, 0f, 0f));

            if (withCrossArm)
            {
                float armY = mastTop - DefaultArmDropY;
                float sep = Mathf.Max(wireSeparation, 0f);
                float armLength = Mathf.Max(DefaultArmLength, DefaultInsulatorCenterX + sep * 0.5f + 0.25f);
                float armCenterX = armLength * 0.5f - 0.1f;

                AddBox(s, new Vector3(armCenterX, armY, 0f), new Vector3(armLength, 0.07f, 0.07f), new Color(0.22f, 0.04f, 0f, 0f));
                AddBox(s, new Vector3(0.45f, armY - 0.25f, 0f), new Vector3(1.05f, 0.045f, 0.045f), new Color(0.22f, 0.04f, 0f, 0f), Quaternion.Euler(0f, 0f, 28f));

                float insY = armY - 0.10f;
                float halfSep = sep * 0.5f;
                AddBox(s, new Vector3(DefaultInsulatorCenterX - halfSep, insY, 0f), new Vector3(0.11f, 0.14f, 0.11f), new Color(0.35f, 0.02f, 0f, 0f));
                AddBox(s, new Vector3(DefaultInsulatorCenterX + halfSep, insY, 0f), new Vector3(0.11f, 0.14f, 0.11f), new Color(0.35f, 0.02f, 0f, 0f));
            }
            return s;
        }

        /// <summary>
        /// Builds a tube mesh along exact MenuCatenaryMath sample points, preserving attachment endpoints.
        /// Pass a reusable <paramref name="target"/> surface to avoid per-build list allocations.
        /// </summary>
        public static Surface BuildOverheadWireMesh(Vector3[] points, float radius = 0.06f, int sides = 5, Surface target = null)
        {
            var s = target ?? new Surface();
            s.Clear();
            if (points == null || points.Length < 2) return s;
            sides = Mathf.Max(sides, 3);
            radius = Mathf.Max(radius, 0.002f);

            int last = points.Length - 1;
            for (int p = 0; p < points.Length; p++)
            {
                Vector3 fwd = p < last
                    ? (points[p + 1] - points[p]).normalized
                    : (points[p] - points[p - 1]).normalized;
                if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.forward;
                Vector3 refUp = Mathf.Abs(fwd.y) < 0.9f ? Vector3.up : Vector3.forward;
                Vector3 right = Vector3.Cross(refUp, fwd).normalized;
                Vector3 up = Vector3.Cross(fwd, right);
                float t = p / (float)last;
                float sway = Mathf.Sin(t * Mathf.PI) * 0.12f;

                for (int i = 0; i <= sides; i++)
                {
                    float a = (i % sides) * Tau / sides;
                    Vector3 offset = (right * Mathf.Cos(a) + up * Mathf.Sin(a)) * radius;
                    s.Add(points[p] + offset, new Vector2(i / (float)sides, t * 4f), new Color(0.15f, 0f, 0f, sway), offset.normalized);
                }
            }

            int stride = sides + 1;
            for (int p = 0; p < last; p++)
            for (int i = 0; i < sides; i++)
            {
                int a = p * stride + i;
                s.Quad(a, a + stride, a + stride + 1, a + 1);
            }
            return s;
        }

        private static void AddTaperedBox(Surface s, Vector3 baseCenter, float height, float baseSize, float topSize, Color color)
        {
            float hb = baseSize * 0.5f;
            float ht = topSize * 0.5f;
            int b = s.Vertices.Count;
            s.Add(baseCenter + new Vector3(-hb, 0f, -hb), new Vector2(0f, 0f), color);
            s.Add(baseCenter + new Vector3(hb, 0f, -hb), new Vector2(1f, 0f), color);
            s.Add(baseCenter + new Vector3(hb, 0f, hb), new Vector2(2f, 0f), color);
            s.Add(baseCenter + new Vector3(-hb, 0f, hb), new Vector2(3f, 0f), color);
            s.Add(baseCenter + new Vector3(-ht, height, -ht), new Vector2(0f, height * 0.4f), color);
            s.Add(baseCenter + new Vector3(ht, height, -ht), new Vector2(1f, height * 0.4f), color);
            s.Add(baseCenter + new Vector3(ht, height, ht), new Vector2(2f, height * 0.4f), color);
            s.Add(baseCenter + new Vector3(-ht, height, ht), new Vector2(3f, height * 0.4f), color);
            for (int i = 0; i < 4; i++)
            {
                int n = (i + 1) & 3;
                s.Quad(b + i, b + 4 + i, b + 4 + n, b + n);
            }
            s.Quad(b + 4, b + 7, b + 6, b + 5);
        }

        private static void AddBox(Surface s, Vector3 center, Vector3 size, Color color, Quaternion? rot = null)
        {
            Quaternion q = rot ?? Quaternion.identity;
            Vector3 h = size * 0.5f;
            Vector3 c0 = center + q * new Vector3(-h.x, -h.y, -h.z);
            Vector3 c1 = center + q * new Vector3(h.x, -h.y, -h.z);
            Vector3 c2 = center + q * new Vector3(h.x, h.y, -h.z);
            Vector3 c3 = center + q * new Vector3(-h.x, h.y, -h.z);
            Vector3 c4 = center + q * new Vector3(-h.x, -h.y, h.z);
            Vector3 c5 = center + q * new Vector3(h.x, -h.y, h.z);
            Vector3 c6 = center + q * new Vector3(h.x, h.y, h.z);
            Vector3 c7 = center + q * new Vector3(-h.x, h.y, h.z);

            AddQuadFace(s, c0, c3, c2, c1, color);
            AddQuadFace(s, c5, c6, c7, c4, color);
            AddQuadFace(s, c4, c7, c3, c0, color);
            AddQuadFace(s, c1, c2, c6, c5, color);
            AddQuadFace(s, c3, c7, c6, c2, color);
            AddQuadFace(s, c4, c0, c1, c5, color);
        }

        private static void AddQuadFace(Surface s, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
        {
            int idx = s.Vertices.Count;
            s.Add(a, new Vector2(0f, 0f), color);
            s.Add(b, new Vector2(0f, 1f), color);
            s.Add(c, new Vector2(1f, 1f), color);
            s.Add(d, new Vector2(1f, 0f), color);
            s.Quad(idx, idx + 1, idx + 2, idx + 3);
        }
    }
}
