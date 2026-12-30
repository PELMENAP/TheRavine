#if UNITY_EDITOR
using System.Collections.Generic;
using TheRavine.Base;
using UnityEngine;

namespace TheRavine.MenuEditor
{
    /// <summary>
    /// Deterministic procedural geometry builders for the Menu lakeshore diorama.
    /// Follows RemainsMeshBuilder conventions: bottom-center pivots, explicit normals/UVs/tangents,
    /// and vertex color masks (r: frost/moss/wetness, g: season tint, b: deciduous shed, a: wind sway).
    /// </summary>
    public static class MenuEnvironmentMeshBuilder
    {
        public const int LodCount = 3;
        private const float Tau = Mathf.PI * 2f;

        public sealed class Surface
        {
            public readonly List<Vector3> Vertices = new();
            public readonly List<Vector3> Normals = new();
            public readonly List<Vector2> Uvs = new();
            public readonly List<Color> Colors = new();
            public readonly List<int> Triangles = new();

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
                mesh.SetVertices(Vertices);
                if (Normals.Count == Vertices.Count) mesh.SetNormals(Normals);
                mesh.SetUVs(0, Uvs);
                mesh.SetColors(Colors);
                mesh.SetTriangles(Triangles, 0);
                if (recalculateNormals) mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                return mesh;
            }
        }

        /// <summary>
        /// Single source of truth for shoreline elevation so the assembler grounds camera, trolleybus,
        /// poles, rocks, roots, vegetation, and waterline with exact contact.
        /// </summary>
        public static float SampleShorelineHeight(float px, float pz, int seed = 11)
        {
            const float width = 28f;
            const float depth = 22f;
            float ox = seed * 3.17f;
            float oz = seed * 5.41f;
            float vx = Mathf.Clamp01(px / width + 0.5f);
            float vz = Mathf.Clamp01(pz / depth + 0.35f);

            float shoreLine = 5.4f + Mathf.Sin(px * 0.22f + 0.6f) * 1.35f + Mathf.Cos(px * 0.09f) * 0.9f;
            float shoreDist = shoreLine - pz;
            float slope = Mathf.Clamp(shoreDist * 0.14f, -0.95f, 1.15f);

            float flank = Mathf.Abs(vx - 0.5f) * 2f;
            float terraceRaw = Mathf.SmoothStep(0.42f, 0.96f, flank) * Mathf.Clamp01(shoreDist * 0.15f);
            float stepped = Mathf.Floor(terraceRaw * 3f + 0.35f) / 3f;
            float terrace = Mathf.Lerp(terraceRaw, stepped, 0.55f) * 0.95f;

            float pathCenter = -3.8f + vz * 5.2f + Mathf.Sin(vz * Mathf.PI) * 1.1f;
            float pathMask = Mathf.Exp(-Mathf.Pow((px - pathCenter) / 1.15f, 2f)) * Mathf.Clamp01(1f - Mathf.Max(0f, pz - 4.8f) * 0.35f);

            float micro = (Mathf.PerlinNoise(px * 0.28f + ox, pz * 0.28f + oz) - 0.5f) * 0.18f;
            float y = slope + terrace - pathMask * 0.10f + micro;
            if (shoreDist < 0f) y = Mathf.Lerp(y, -0.85f, Mathf.Clamp01(-shoreDist * 0.34f));
            return y;
        }

        /// <summary>
        /// Compact shoreline terrain patch with worn path groove, bank slope into shallow water,
        /// and stepped rock shelf echoing the ravine strata.
        /// </summary>
        public static Surface BuildShorelinePatch(int seed, int lod)
        {
            int segX = lod == 0 ? 44 : lod == 1 ? 26 : 14;
            int segZ = lod == 0 ? 34 : lod == 1 ? 20 : 12;
            const float width = 28f;
            const float depth = 22f;
            float ox = seed * 3.17f;
            float oz = seed * 5.41f;

            var s = new Surface();
            for (int z = 0; z <= segZ; z++)
            {
                float vz = z / (float)segZ;
                float pz = (vz - 0.35f) * depth; // negative behind camera, positive towards lake
                for (int x = 0; x <= segX; x++)
                {
                    float vx = x / (float)segX;
                    float px = (vx - 0.5f) * width;

                    float shoreLine = 5.4f + Mathf.Sin(px * 0.22f + 0.6f) * 1.35f + Mathf.Cos(px * 0.09f) * 0.9f;
                    float shoreDist = shoreLine - pz;
                    float pathCenter = -3.8f + vz * 5.2f + Mathf.Sin(vz * Mathf.PI) * 1.1f;
                    float pathMask = Mathf.Exp(-Mathf.Pow((px - pathCenter) / 1.15f, 2f)) * Mathf.Clamp01(1f - Mathf.Max(0f, pz - 4.8f) * 0.35f);
                    float y = SampleShorelineHeight(px, pz, seed);

                    float wetness = Mathf.Clamp01(1f - Mathf.Max(shoreDist, 0f) * 0.42f);
                    float mossMask = Mathf.Clamp01(Mathf.PerlinNoise(px * 0.35f + ox + 11f, pz * 0.35f + oz) * 1.3f - 0.35f);
                    float r = Mathf.Clamp01(Mathf.Max(wetness, mossMask * 0.85f));
                    float g = Mathf.Clamp01((1f - pathMask * 0.7f) * 0.65f);
                    s.Add(new Vector3(px, y, pz), new Vector2(px * 0.22f, pz * 0.22f), new Color(r, g, 0f, 0f));
                }
            }

            int stride = segX + 1;
            for (int z = 0; z < segZ; z++)
            for (int x = 0; x < segX; x++)
            {
                int a = z * stride + x;
                s.Quad(a, a + stride, a + stride + 1, a + 1);
            }
            return s;
        }

        /// <summary>
        /// Stepped eroded bank segment echoing sedimentary rock layers.
        /// </summary>
        public static Surface BuildErodedBank(int seed, int lod)
        {
            int segX = lod == 0 ? 20 : lod == 1 ? 12 : 8;
            int segY = lod == 0 ? 8 : lod == 1 ? 5 : 4;
            const float width = 7.5f;
            const float height = 1.6f;

            var s = new Surface();
            for (int y = 0; y <= segY; y++)
            {
                float vy = y / (float)segY;
                float stepLedge = Mathf.Floor(vy * 3f) * 0.08f;
                for (int x = 0; x <= segX; x++)
                {
                    float vx = x / (float)segX;
                    float px = (vx - 0.5f) * width;
                    float edgeTaper = 1f - Mathf.Pow((vx - 0.5f) * 2f, 4f);
                    float noise = Mathf.PerlinNoise(px * 0.65f + seed * 1.9f, vy * 3.2f) - 0.5f;
                    float py = vy * height * edgeTaper;
                    float undercut = vy < 0.35f ? -0.22f * (1f - vy / 0.35f) : 0f;
                    float pz = (stepLedge + undercut + noise * 0.28f) * edgeTaper;
                    Color c = new(Mathf.Clamp01(0.35f + (1f - vy) * 0.65f), 0.22f, 0f, 0f);
                    s.Add(new Vector3(px, py, pz), new Vector2(vx * 2.5f, vy * 1.2f), c);
                }
            }

            int stride = segX + 1;
            for (int y = 0; y < segY; y++)
            for (int x = 0; x < segX; x++)
            {
                int a = y * stride + x;
                s.Quad(a, a + stride, a + stride + 1, a + 1);
            }
            return s;
        }

        /// <summary>
        /// Organic tapering exposed tree root following a curved shoreline spline.
        /// </summary>
        public static Surface BuildExposedRoot(int seed, int lod)
        {
            var rng = new System.Random(seed);
            int rings = lod == 0 ? 10 : lod == 1 ? 7 : 4;
            int sides = lod == 0 ? 8 : lod == 1 ? 6 : 4;
            float length = Range(rng, 2.2f, 3.6f);
            float bend = Range(rng, -0.55f, 0.55f);

            var s = new Surface();
            for (int r = 0; r <= rings; r++)
            {
                float t = r / (float)rings;
                Vector3 center = new(
                    Mathf.Sin(t * Mathf.PI) * bend,
                    Mathf.Sin(t * Mathf.PI) * 0.22f + (1f - t) * 0.32f - 0.08f,
                    t * length);
                float rad = Mathf.Lerp(0.16f, 0.03f, Mathf.Pow(t, 0.85f));
                for (int i = 0; i <= sides; i++)
                {
                    float a = (i % sides) * Tau / sides;
                    Vector3 offset = new(Mathf.Cos(a) * rad, Mathf.Sin(a) * rad * 0.82f, 0f);
                    s.Add(center + offset, new Vector2(i / (float)sides, t * 2f), new Color(0.45f, 0.12f, 0f, 0f));
                }
            }

            int stride = sides + 1;
            for (int r = 0; r < rings; r++)
            for (int i = 0; i < sides; i++)
            {
                int a = r * stride + i;
                s.Quad(a, a + 1, a + stride + 1, a + stride);
            }
            return s;
        }

        /// <summary>
        /// Differentiated shoreline stone: 0 = stepped rock slab, 1 = rounded boulder, 2 = cobble cluster.
        /// </summary>
        public static Surface BuildStratifiedStone(int variant, int seed, int lod)
        {
            var s = new Surface();
            var rng = new System.Random(seed);
            int stones = variant == 2 ? (lod == 2 ? 3 : 5) : 1;

            for (int st = 0; st < stones; st++)
            {
                Vector3 origin = stones == 1 ? Vector3.zero : new Vector3(Range(rng, -0.55f, 0.55f), 0f, Range(rng, -0.45f, 0.45f));
                float sx = variant == 0 ? Range(rng, 0.85f, 1.35f) : variant == 1 ? Range(rng, 0.55f, 0.92f) : Range(rng, 0.14f, 0.28f);
                float sy = variant == 0 ? Range(rng, 0.22f, 0.42f) : variant == 1 ? Range(rng, 0.42f, 0.68f) : Range(rng, 0.08f, 0.16f);
                float sz = variant == 0 ? Range(rng, 0.65f, 1.05f) : variant == 1 ? Range(rng, 0.50f, 0.88f) : Range(rng, 0.12f, 0.26f);

                int rings = lod == 0 ? 6 : lod == 1 ? 4 : 3;
                int segs = lod == 0 ? 10 : lod == 1 ? 7 : 5;
                int baseV = s.Vertices.Count;

                for (int r = 0; r <= rings; r++)
                {
                    float phi = r / (float)rings * Mathf.PI;
                    float pyNorm = -Mathf.Cos(phi);
                    float ringRad = Mathf.Sin(phi);
                    // Flatten underside for grounded contact; step slab flanks.
                    float py = Mathf.Max(0f, (pyNorm + 1f) * 0.5f * sy);
                    if (variant == 0) py = Mathf.Lerp(py, Mathf.Round(py * 6f) / 6f, 0.45f);

                    for (int k = 0; k <= segs; k++)
                    {
                        float theta = (k % segs) * Tau / segs;
                        float n = 0.82f + 0.34f * Mathf.PerlinNoise(Mathf.Cos(theta) * 1.4f + seed + st * 3.1f, pyNorm * 2.1f + Mathf.Sin(theta));
                        Vector3 p = origin + new Vector3(
                            Mathf.Cos(theta) * ringRad * sx * n,
                            py,
                            Mathf.Sin(theta) * ringRad * sz * n);
                        float moss = Mathf.Clamp01((pyNorm + 0.2f) * 0.9f);
                        s.Add(p, new Vector2(k / (float)segs, r / (float)rings), new Color(moss, 0.18f, 0f, 0f));
                    }
                }

                int stride = segs + 1;
                for (int r = 0; r < rings; r++)
                for (int k = 0; k < segs; k++)
                {
                    int a = baseV + r * stride + k;
                    s.Quad(a, a + stride, a + stride + 1, a + 1);
                }
            }
            return s;
        }

        /// <summary>
        /// Curved foreground grass tussock with tip sway weights in vertex alpha.
        /// </summary>
        public static Surface BuildGrassTussock(int seed, int lod)
        {
            var rng = new System.Random(seed);
            int blades = lod == 0 ? 11 : lod == 1 ? 7 : 4;
            int segs = lod == 0 ? 3 : 2;
            var s = new Surface();

            for (int b = 0; b < blades; b++)
            {
                float angle = b / (float)blades * Tau + Range(rng, -0.35f, 0.35f);
                Vector3 dir = new(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                Vector3 side = new(-dir.z, 0f, dir.x);
                float h = Range(rng, 0.36f, 0.72f);
                float arch = Range(rng, 0.14f, 0.32f);
                float wBase = Range(rng, 0.032f, 0.052f);
                Vector3 root = dir * Range(rng, 0.02f, 0.16f);

                int baseV = s.Vertices.Count;
                for (int i = 0; i <= segs; i++)
                {
                    float t = i / (float)segs;
                    float w = wBase * (1f - t * 0.88f);
                    Vector3 center = root + dir * (arch * t * t) + Vector3.up * (h * t);
                    Color c = new(Mathf.Clamp01(0.3f + t * 0.5f), 0.78f, 0.12f, t * t);
                    s.Add(center - side * w, new Vector2(0f, t), c);
                    s.Add(center + side * w, new Vector2(1f, t), c);
                }
                for (int i = 0; i < segs; i++)
                {
                    int a = baseV + i * 2;
                    s.Quad(a, a + 2, a + 3, a + 1);
                }
            }
            return s;
        }

        /// <summary>
        /// Shoreline reed clump with arching blades and slender cattail stalks.
        /// </summary>
        public static Surface BuildReedCluster(int seed, int lod)
        {
            var rng = new System.Random(seed);
            int stalks = lod == 0 ? 12 : lod == 1 ? 8 : 5;
            int segs = lod == 0 ? 4 : 2;
            var s = new Surface();

            for (int st = 0; st < stalks; st++)
            {
                float angle = Range(rng, 0f, Tau);
                float dist = Range(rng, 0.02f, 0.38f);
                Vector3 dir = new(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                Vector3 side = new(-dir.z, 0f, dir.x);
                Vector3 root = dir * dist;
                float h = Range(rng, 1.15f, 2.05f);
                float lean = Range(rng, 0.18f, 0.52f);
                float wBase = Range(rng, 0.024f, 0.042f);

                int baseV = s.Vertices.Count;
                for (int i = 0; i <= segs; i++)
                {
                    float t = i / (float)segs;
                    Vector3 center = root + dir * (lean * t * t) + Vector3.up * (h * t);
                    float w = wBase * (1f - t * 0.75f);
                    Color c = new(Mathf.Clamp01(0.25f + t * 0.65f), 0.62f, 0.08f, t * t);
                    s.Add(center - side * w, new Vector2(0f, t), c);
                    s.Add(center + side * w, new Vector2(1f, t), c);
                }
                for (int i = 0; i < segs; i++)
                {
                    int a = baseV + i * 2;
                    s.Quad(a, a + 2, a + 3, a + 1);
                }
            }
            return s;
        }

        /// <summary>
        /// Low shore shrub: twig frame + folded deciduous cards that shed cleanly in winter.
        /// </summary>
        public static Surface BuildShoreShrub(int seed, int lod)
        {
            var rng = new System.Random(seed);
            var s = new Surface();
            int cards = lod == 0 ? 12 : lod == 1 ? 8 : 4;

            for (int i = 0; i < cards; i++)
            {
                float a = i / (float)cards * Tau + Range(rng, -0.3f, 0.3f);
                float h = Range(rng, 0.35f, 0.95f);
                float r = Range(rng, 0.25f, 0.78f);
                Vector3 center = new(Mathf.Cos(a) * r, h, Mathf.Sin(a) * r);
                Vector3 outDir = new(Mathf.Cos(a), 0.45f, Mathf.Sin(a));
                outDir.Normalize();
                Vector3 side = Vector3.Cross(Vector3.up, outDir).normalized;
                float size = Range(rng, 0.45f, 0.85f);
                AddLeafCard(s, center, outDir, side, size, Mathf.Clamp01(h / 1.1f), 0.65f);
            }
            return s;
        }

        public static Surface BuildMossCushion(int seed, int lod)
        {
            var s = new Surface();
            int rings = lod == 0 ? 5 : 3;
            int segs = lod == 0 ? 10 : 6;
            for (int r = 0; r <= rings; r++)
            {
                float t = r / (float)rings;
                float rad = Mathf.Lerp(0.05f, 0.72f, t);
                float h = Mathf.Cos(t * Mathf.PI * 0.5f) * 0.14f;
                for (int k = 0; k <= segs; k++)
                {
                    float a = (k % segs) * Tau / segs;
                    float n = 0.85f + 0.3f * Mathf.PerlinNoise(Mathf.Cos(a) + seed, Mathf.Sin(a) + t * 2f);
                    s.Add(new Vector3(Mathf.Cos(a) * rad * n, h, Mathf.Sin(a) * rad * n),
                        new Vector2(0.5f + Mathf.Cos(a) * t * 0.5f, 0.5f + Mathf.Sin(a) * t * 0.5f),
                        new Color(0.8f, 0.85f, 0.0f, 0.05f));
                }
            }
            int stride = segs + 1;
            for (int r = 0; r < rings; r++)
            for (int k = 0; k < segs; k++)
            {
                int a = r * stride + k;
                s.Quad(a, a + stride, a + stride + 1, a + 1);
            }
            return s;
        }

        public static Surface BuildFallenLeavesPatch(int seed, int lod)
        {
            var rng = new System.Random(seed);
            int count = lod == 0 ? 22 : lod == 1 ? 12 : 6;
            var s = new Surface();
            for (int i = 0; i < count; i++)
            {
                float a = Range(rng, 0f, Tau);
                float dist = Mathf.Sqrt((float)rng.NextDouble()) * 2.2f;
                float yaw = Range(rng, 0f, Tau);
                float sz = Range(rng, 0.08f, 0.16f);
                Vector3 c = new(Mathf.Cos(a) * dist, Range(rng, 0.01f, 0.04f), Mathf.Sin(a) * dist);
                Vector3 u = new(Mathf.Cos(yaw) * sz, 0f, Mathf.Sin(yaw) * sz);
                Vector3 v = new(-u.z * 0.7f, Range(rng, 0f, 0.015f), u.x * 0.7f);
                Color col = new(0.25f, Range(rng, 0.55f, 1f), 0.15f, 0f);
                int b = s.Vertices.Count;
                s.Add(c - u - v, new Vector2(0f, 0f), col, Vector3.up);
                s.Add(c + u - v, new Vector2(1f, 0f), col, Vector3.up);
                s.Add(c + u + v, new Vector2(1f, 1f), col, Vector3.up);
                s.Add(c - u + v, new Vector2(0f, 1f), col, Vector3.up);
                s.Quad(b, b + 1, b + 2, b + 3);
            }
            return s;
        }

        /// <summary>
        /// Concrete/steel trolleybus overhead support pole with stepped bracket, cross-arm, and porcelain insulators.
        /// Straight human-made geometry designed to echo stepped ravine strata.
        /// </summary>
        public static Surface BuildSupportPole(float height, bool withCrossArm)
        {
            var s = new Surface();
            AddTaperedBox(s, Vector3.zero, height, 0.16f, 0.10f, new Color(0.28f, 0.05f, 0f, 0f));

            if (withCrossArm)
            {
                float armY = height - 0.55f;
                AddBox(s, new Vector3(1.1f, armY, 0f), new Vector3(2.4f, 0.07f, 0.07f), new Color(0.22f, 0.04f, 0f, 0f));
                // Diagonal brace
                AddBox(s, new Vector3(0.45f, armY - 0.25f, 0f), new Vector3(1.05f, 0.045f, 0.045f), new Color(0.22f, 0.04f, 0f, 0f), Quaternion.Euler(0f, 0f, 28f));
                // Twin porcelain insulators
                AddBox(s, new Vector3(1.65f, armY - 0.10f, 0f), new Vector3(0.11f, 0.14f, 0.11f), new Color(0.35f, 0.02f, 0f, 0f));
                AddBox(s, new Vector3(2.15f, armY - 0.10f, 0f), new Vector3(0.11f, 0.14f, 0.11f), new Color(0.35f, 0.02f, 0f, 0f));
            }
            return s;
        }

        /// <summary>
        /// Tube mesh along an exact MenuCatenaryMath curve, preserving attachment endpoints.
        /// </summary>
        public static Surface BuildOverheadWireMesh(Vector3[] points, float radius = 0.018f, int sides = 5)
        {
            var s = new Surface();
            if (points == null || points.Length < 2) return s;

            for (int p = 0; p < points.Length; p++)
            {
                Vector3 fwd = p < points.Length - 1
                    ? (points[p + 1] - points[p]).normalized
                    : (points[p] - points[p - 1]).normalized;
                if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.forward;
                Vector3 right = Vector3.Cross(Mathf.Abs(fwd.y) < 0.9f ? Vector3.up : Vector3.forward, fwd).normalized;
                Vector3 up = Vector3.Cross(fwd, right);
                float t = p / (float)(points.Length - 1);
                float sway = Mathf.Sin(t * Mathf.PI) * 0.12f;

                for (int i = 0; i <= sides; i++)
                {
                    float a = (i % sides) * Tau / sides;
                    Vector3 offset = (right * Mathf.Cos(a) + up * Mathf.Sin(a)) * radius;
                    s.Add(points[p] + offset, new Vector2(i / (float)sides, t * 4f), new Color(0.15f, 0.0f, 0f, sway));
                }
            }

            int stride = sides + 1;
            for (int p = 0; p < points.Length - 1; p++)
            for (int i = 0; i < sides; i++)
            {
                int a = p * stride + i;
                s.Quad(a, a + stride, a + stride + 1, a + 1);
            }
            return s;
        }

        /// <summary>
        /// Soil mound settling sunk trolleybus wheels cleanly into the shoreline earth.
        /// </summary>
        public static Surface BuildWheelSoilMound(float radius = 0.72f, float height = 0.24f, int seed = 7)
        {
            var s = new Surface();
            const int rings = 4;
            const int segs = 12;
            for (int r = 0; r <= rings; r++)
            {
                float t = r / (float)rings;
                float rad = Mathf.Lerp(radius * 0.25f, radius, t);
                float y = Mathf.Cos(t * Mathf.PI * 0.5f) * height;
                for (int k = 0; k <= segs; k++)
                {
                    float a = (k % segs) * Tau / segs;
                    float n = 0.86f + 0.28f * Mathf.PerlinNoise(Mathf.Cos(a) + seed, Mathf.Sin(a) + t * 2f);
                    s.Add(new Vector3(Mathf.Cos(a) * rad * n, y, Mathf.Sin(a) * rad * n),
                        new Vector2(Mathf.Cos(a) * t, Mathf.Sin(a) * t),
                        new Color(0.55f, 0.35f, 0f, 0f));
                }
            }
            int stride = segs + 1;
            for (int r = 0; r < rings; r++)
            for (int k = 0; k < segs; k++)
            {
                int a = r * stride + k;
                s.Quad(a, a + stride, a + stride + 1, a + 1);
            }
            return s;
        }

        /// <summary>
        /// Small bounded lakeshore water mesh. Vertex color R = shoreline proximity (0 shore, 1 deep), G = ice noise.
        /// </summary>
        public static Surface BuildWaterPatch(float width = 88f, float depth = 95f, int segX = 24, int segZ = 24)
        {
            var s = new Surface();
            for (int z = 0; z <= segZ; z++)
            {
                float vz = z / (float)segZ;
                float pz = vz * depth;
                for (int x = 0; x <= segX; x++)
                {
                    float vx = x / (float)segX;
                    float px = (vx - 0.5f) * width;
                    float shoreT = Mathf.Clamp01(vz * 2.4f);
                    float iceNoise = Mathf.PerlinNoise(px * 0.14f + 4.2f, pz * 0.14f + 1.8f);
                    s.Add(new Vector3(px, 0f, pz), new Vector2(vx, vz), new Color(shoreT, iceNoise, 0f, 0f), Vector3.up);
                }
            }
            int stride = segX + 1;
            for (int z = 0; z < segZ; z++)
            for (int x = 0; x < segX; x++)
            {
                int a = z * stride + x;
                s.Quad(a, a + stride, a + stride + 1, a + 1);
            }
            return s;
        }

        /// <summary>
        /// Fullscreen far-plate quad drawn in clip space behind opaque geometry by MenuBakedPlate.shader.
        /// </summary>
        public static Mesh BuildBakedPlateQuad()
        {
            var mesh = new Mesh { name = "MenuBakedPlateQuad" };
            mesh.vertices = new[]
            {
                new Vector3(-1f, -1f, 0f),
                new Vector3(1f, -1f, 0f),
                new Vector3(1f, 1f, 0f),
                new Vector3(-1f, 1f, 0f)
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f)
            };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2000f);
            return mesh;
        }

        private static void AddLeafCard(Surface s, Vector3 center, Vector3 along, Vector3 side, float size, float sway, float shed)
        {
            Vector3 up = Vector3.Cross(along, side).normalized;
            Vector3 half = side * (size * 0.5f);
            Vector3 fwd = along * (size * 0.5f);
            Vector3 fold = up * (size * 0.14f);
            Color col = new(0.28f, 0.78f, shed, sway);
            int b = s.Vertices.Count;
            s.Add(center - fwd - half + fold, new Vector2(0f, 0f), col);
            s.Add(center - fwd, new Vector2(0.5f, 0f), col);
            s.Add(center - fwd + half + fold, new Vector2(1f, 0f), col);
            s.Add(center + fwd - half + fold, new Vector2(0f, 1f), col);
            s.Add(center + fwd, new Vector2(0.5f, 1f), col);
            s.Add(center + fwd + half + fold, new Vector2(1f, 1f), col);
            s.Quad(b, b + 3, b + 4, b + 1);
            s.Quad(b + 1, b + 4, b + 5, b + 2);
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
            Vector3[] c =
            {
                center + q * new Vector3(-h.x, -h.y, -h.z),
                center + q * new Vector3( h.x, -h.y, -h.z),
                center + q * new Vector3( h.x,  h.y, -h.z),
                center + q * new Vector3(-h.x,  h.y, -h.z),
                center + q * new Vector3(-h.x, -h.y,  h.z),
                center + q * new Vector3( h.x, -h.y,  h.z),
                center + q * new Vector3( h.x,  h.y,  h.z),
                center + q * new Vector3(-h.x,  h.y,  h.z)
            };
            int[][] faces =
            {
                new[] { 0, 3, 2, 1 },
                new[] { 5, 6, 7, 4 },
                new[] { 4, 7, 3, 0 },
                new[] { 1, 2, 6, 5 },
                new[] { 3, 7, 6, 2 },
                new[] { 4, 0, 1, 5 }
            };
            for (int f = 0; f < faces.Length; f++)
            {
                int b = s.Vertices.Count;
                s.Add(c[faces[f][0]], new Vector2(0f, 0f), color);
                s.Add(c[faces[f][1]], new Vector2(0f, 1f), color);
                s.Add(c[faces[f][2]], new Vector2(1f, 1f), color);
                s.Add(c[faces[f][3]], new Vector2(1f, 0f), color);
                s.Quad(b, b + 1, b + 2, b + 3);
            }
        }

        private static float Range(System.Random rng, float min, float max) =>
            min + (max - min) * (float)rng.NextDouble();
    }
}
#endif
