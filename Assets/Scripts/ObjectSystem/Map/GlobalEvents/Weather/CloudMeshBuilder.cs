using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace TheRavine.Generator
{
    [StructLayout(LayoutKind.Sequential)]
    public struct CloudVertex
    {
        public float3 Position;
        public float Depth;
        public float3 Normal;
        public float Pad;
    }

    // Archetype surfaces share the topology of their LOD: indices are local to one surface.
    // A mesh spans at most 1 across, is centred in xz and stands with its base at y = 0.
    public sealed class CloudMeshes : IDisposable
    {
        public NativeArray<CloudVertex> Vertices;
        public NativeArray<uint> Indices;
        public NativeArray<float2> Shapes;
        public int3 VertexStart;
        public int3 VertexCount;
        public int3 IndexStart;
        public int3 IndexCount;

        public float Height(int archetype) => Shapes[archetype].x;
        public float BaseRadius(int archetype) => Shapes[archetype].y;

        public NativeArray<CloudVertex> Surface(int lod, int archetype)
            => Vertices.GetSubArray(VertexStart[lod] + archetype * VertexCount[lod], VertexCount[lod]);

        public NativeArray<uint> Topology(int lod) => Indices.GetSubArray(IndexStart[lod], IndexCount[lod]);

        public void Dispose()
        {
            if (Vertices.IsCreated) Vertices.Dispose();
            if (Indices.IsCreated) Indices.Dispose();
            if (Shapes.IsCreated) Shapes.Dispose();
        }
    }

    public static class CloudMeshBuilder
    {
        public const int FairCount = 3;
        public const int WispCount = 2;
        public const int StormCount = 2;
        public const int ArchetypeCount = FairCount + WispCount + StormCount;
        public const int FirstWisp = FairCount;
        public const int FirstStorm = FairCount + WispCount;
        public const int LodCount = 3;

        private const float BaseBand = 0.12f;

        // Height over the smaller side of the footprint for fair clouds and wisps, over the larger side for storms.
        private static readonly float[] Aspect = { 0.4f, 0.44f, 0.36f, 0.48f, 0.45f, 0.8f, 0.72f };

        public static CloudMeshes Build()
        {
            Stopwatch watch = Stopwatch.StartNew();

            var directions = new List<float3>[LodCount];
            var triangles = new List<int3>[LodCount];
            var meshes = new CloudMeshes();
            int vertices = 0, indices = 0;
            for (int lod = 0; lod < LodCount; lod++)
            {
                IcoSphere(LodCount - lod, out directions[lod], out triangles[lod]);
                meshes.VertexStart[lod] = vertices;
                meshes.VertexCount[lod] = directions[lod].Count;
                meshes.IndexCount[lod] = triangles[lod].Count * 3;
                vertices += directions[lod].Count * ArchetypeCount;
                indices += triangles[lod].Count * 3;
            }

            // The coarsest LOD comes first: an indexed draw of a command buffer cannot start elsewhere.
            meshes.IndexStart = new int3(meshes.IndexCount.z + meshes.IndexCount.y, meshes.IndexCount.z, 0);
            meshes.Indices = new NativeArray<uint>(indices, Allocator.Persistent);
            meshes.Vertices = new NativeArray<CloudVertex>(vertices, Allocator.Persistent);
            meshes.Shapes = new NativeArray<float2>(ArchetypeCount, Allocator.Persistent);

            var rayDirection = new NativeArray<float3>(vertices, Allocator.TempJob);
            var rayArchetype = new NativeArray<int>(vertices, Allocator.TempJob);
            for (int lod = 0; lod < LodCount; lod++)
            {
                int at = meshes.IndexStart[lod];
                foreach (int3 t in triangles[lod])
                {
                    meshes.Indices[at++] = (uint)t.x;
                    meshes.Indices[at++] = (uint)t.y;
                    meshes.Indices[at++] = (uint)t.z;
                }

                for (int a = 0; a < ArchetypeCount; a++)
                for (int v = 0; v < meshes.VertexCount[lod]; v++)
                {
                    int i = meshes.VertexStart[lod] + a * meshes.VertexCount[lod] + v;
                    rayDirection[i] = directions[lod][v];
                    rayArchetype[i] = a;
                }
            }

            var spheres = new List<float4>();
            var ranges = new NativeArray<int2>(ArchetypeCount, Allocator.TempJob);
            var origins = new NativeArray<float>(ArchetypeCount, Allocator.TempJob);
            for (int a = 0; a < ArchetypeCount; a++)
            {
                int first = spheres.Count;
                origins[a] = Compose(a, spheres);
                ranges[a] = new int2(first, spheres.Count);
            }
            var sphereArray = new NativeArray<float4>(spheres.Count, Allocator.TempJob);
            for (int i = 0; i < spheres.Count; i++) sphereArray[i] = spheres[i];

            new SurfaceJob
            {
                Direction = rayDirection,
                Archetype = rayArchetype,
                Spheres = sphereArray,
                Ranges = ranges,
                Origins = origins,
                Vertices = meshes.Vertices
            }.Schedule(vertices, 32).Complete();

            for (int a = 0; a < ArchetypeCount; a++) Normalise(meshes, a);

            rayDirection.Dispose();
            rayArchetype.Dispose();
            sphereArray.Dispose();
            ranges.Dispose();
            origins.Dispose();

            watch.Stop();
            RavineLog.Info($"[CloudMeshBuilder] {ArchetypeCount} archetypes, {LodCount} LODs built in {watch.Elapsed.TotalMilliseconds:F1} ms");
            return meshes;
        }

        // Every LOD is fitted to the same box, so a change of LOD keeps the size of the cloud.
        private static void Normalise(CloudMeshes meshes, int archetype)
        {
            Bounds(meshes.Surface(0, archetype), out float3 min0, out float3 max0);
            float3 size0 = max0 - min0;
            float wide = math.max(size0.x, size0.z);
            float side = archetype < FirstStorm ? math.min(size0.x, size0.z) : wide;
            float3 target = new float3(size0.x, Aspect[archetype] * side, size0.z) / wide;

            float baseRadius = 0f;
            for (int lod = 0; lod < LodCount; lod++)
            {
                NativeArray<CloudVertex> surface = meshes.Surface(lod, archetype);
                Bounds(surface, out float3 min, out float3 max);
                float3 scale = target / (max - min);
                float3 origin = new float3((min.x + max.x) * 0.5f, min.y, (min.z + max.z) * 0.5f);

                for (int i = 0; i < surface.Length; i++)
                {
                    CloudVertex v = surface[i];
                    v.Position = (v.Position - origin) * scale;
                    v.Normal = math.normalizesafe(v.Normal / scale, math.up());
                    float low = 1f - math.smoothstep(0f, 0.6f, v.Position.y / target.y);
                    v.Depth = math.saturate(math.max(v.Depth, 0.7f * low));
                    surface[i] = v;
                    if (lod == 0 && v.Position.y < BaseBand * target.y)
                        baseRadius = math.max(baseRadius, math.length(v.Position.xz));
                }
            }
            meshes.Shapes[archetype] = new float2(target.y, baseRadius);
        }

        private static void Bounds(NativeArray<CloudVertex> surface, out float3 min, out float3 max)
        {
            min = new float3(float.MaxValue);
            max = new float3(float.MinValue);
            for (int i = 0; i < surface.Length; i++)
            {
                min = math.min(min, surface[i].Position);
                max = math.max(max, surface[i].Position);
            }
        }

        // Spheres above the base plane y = 0, xyz centre and w radius. Returns the height the rays start from.
        private static float Compose(int archetype, List<float4> spheres)
        {
            var random = new Unity.Mathematics.Random(0x9E3779B9u + (uint)archetype * 7919u);
            if (archetype < FirstWisp)
            {
                spheres.Add(new float4(0f, 0.3f, 0f, 0.62f));
                Ring(spheres, ref random, 5, 0.48f, 0.66f, 0.34f, 0.44f, 0.65f);
                for (int i = 0; i < 4; i++)
                {
                    float2 at = Around(random.NextFloat(math.PI * 2f), random.NextFloat(0.05f, 0.42f));
                    spheres.Add(new float4(at.x, random.NextFloat(0.5f, 0.72f), at.y, random.NextFloat(0.24f, 0.36f)));
                }
                return 0.3f;
            }

            if (archetype < FirstStorm)
            {
                spheres.Add(new float4(0f, 0.22f, 0f, 0.42f));
                for (int i = 0; i < 5; i++)
                {
                    float x = math.lerp(-0.9f, 0.9f, i / 4f) + random.NextFloat(-0.08f, 0.08f);
                    float radius = random.NextFloat(0.26f, 0.36f);
                    spheres.Add(new float4(x, radius * 0.65f, random.NextFloat(-0.22f, 0.22f), radius));
                }
                for (int i = 0; i < 3; i++)
                    spheres.Add(new float4(random.NextFloat(-0.5f, 0.5f), random.NextFloat(0.34f, 0.46f), random.NextFloat(-0.15f, 0.15f), 0.18f));
                return 0.22f;
            }

            spheres.Add(new float4(0f, 0.35f, 0f, 0.6f));
            Ring(spheres, ref random, 6, 0.55f, 0.72f, 0.38f, 0.48f, 0.65f);
            spheres.Add(new float4(random.NextFloat(-0.08f, 0.08f), 0.8f, random.NextFloat(-0.08f, 0.08f), 0.74f));
            for (int i = 0; i < 3; i++)
            {
                float2 at = Around(i * (math.PI * 2f / 3f) + random.NextFloat(-0.4f, 0.4f), random.NextFloat(0.4f, 0.55f));
                spheres.Add(new float4(at.x, random.NextFloat(0.85f, 1.15f), at.y, random.NextFloat(0.4f, 0.48f)));
            }
            spheres.Add(new float4(random.NextFloat(-0.1f, 0.1f), 1.2f, random.NextFloat(-0.1f, 0.1f), 0.66f));
            spheres.Add(new float4(0f, 1.55f, 0f, 0.62f));
            for (int i = 0; i < 8; i++)
            {
                float2 at = Around(i * (math.PI * 0.25f) + random.NextFloat(-0.2f, 0.2f), random.NextFloat(0.9f, 1.12f));
                spheres.Add(new float4(at.x, random.NextFloat(1.52f, 1.66f), at.y, random.NextFloat(0.34f, 0.44f)));
            }
            for (int i = 0; i < 4; i++)
            {
                float2 at = Around(random.NextFloat(math.PI * 2f), random.NextFloat(0.1f, 0.6f));
                spheres.Add(new float4(at.x, random.NextFloat(1.78f, 1.98f), at.y, random.NextFloat(0.24f, 0.34f)));
            }
            return 1f;
        }

        private static void Ring(List<float4> spheres, ref Unity.Mathematics.Random random, int count,
            float near, float far, float small, float large, float lift)
        {
            for (int i = 0; i < count; i++)
            {
                float2 at = Around(i * (math.PI * 2f / count) + random.NextFloat(-0.3f, 0.3f), random.NextFloat(near, far));
                float radius = random.NextFloat(small, large);
                spheres.Add(new float4(at.x, radius * lift, at.y, radius));
            }
        }

        private static float2 Around(float angle, float distance)
            => new float2(math.cos(angle), math.sin(angle)) * distance;

        private static void IcoSphere(int subdivisions, out List<float3> vertices, out List<int3> triangles)
        {
            float phi = (1f + math.sqrt(5f)) * 0.5f;
            var points = new List<float3>
            {
                new(-1f, phi, 0f), new(1f, phi, 0f), new(-1f, -phi, 0f), new(1f, -phi, 0f),
                new(0f, -1f, phi), new(0f, 1f, phi), new(0f, -1f, -phi), new(0f, 1f, -phi),
                new(phi, 0f, -1f), new(phi, 0f, 1f), new(-phi, 0f, -1f), new(-phi, 0f, 1f)
            };
            for (int i = 0; i < points.Count; i++) points[i] = math.normalize(points[i]);

            var faces = new List<int3>
            {
                new(0, 11, 5), new(0, 5, 1), new(0, 1, 7), new(0, 7, 10), new(0, 10, 11),
                new(1, 5, 9), new(5, 11, 4), new(11, 10, 2), new(10, 7, 6), new(7, 1, 8),
                new(3, 9, 4), new(3, 4, 2), new(3, 2, 6), new(3, 6, 8), new(3, 8, 9),
                new(4, 9, 5), new(2, 4, 11), new(6, 2, 10), new(8, 6, 7), new(9, 8, 1)
            };

            var midpoints = new Dictionary<long, int>();
            for (int level = 0; level < subdivisions; level++)
            {
                midpoints.Clear();
                var next = new List<int3>(faces.Count * 4);
                foreach (int3 f in faces)
                {
                    int ab = Midpoint(points, midpoints, f.x, f.y);
                    int bc = Midpoint(points, midpoints, f.y, f.z);
                    int ca = Midpoint(points, midpoints, f.z, f.x);
                    next.Add(new int3(f.x, ab, ca));
                    next.Add(new int3(f.y, bc, ab));
                    next.Add(new int3(f.z, ca, bc));
                    next.Add(new int3(ab, bc, ca));
                }
                faces = next;
            }

            // cross(b - a, c - a) points outward, which Unity treats as the front face.
            for (int i = 0; i < faces.Count; i++)
            {
                int3 f = faces[i];
                float3 a = points[f.x], b = points[f.y], c = points[f.z];
                if (math.dot(math.cross(b - a, c - a), a + b + c) < 0f) faces[i] = f.xzy;
            }

            vertices = points;
            triangles = faces;
        }

        private static int Midpoint(List<float3> points, Dictionary<long, int> known, int a, int b)
        {
            long key = ((long)math.min(a, b) << 32) | (uint)math.max(a, b);
            if (known.TryGetValue(key, out int index)) return index;

            index = points.Count;
            points.Add(math.normalize(points[a] + points[b]));
            known.Add(key, index);
            return index;
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
        private struct SurfaceJob : IJobParallelFor
        {
            private const float Reach = 4f;
            private const float March = 0.04f;
            private const int Bisections = 12;
            private const float Blend = 0.22f;
            private const float Slope = 0.02f;
            private const float Probe = 0.16f;

            [ReadOnly] public NativeArray<float3> Direction;
            [ReadOnly] public NativeArray<int> Archetype;
            [ReadOnly] public NativeArray<float4> Spheres;
            [ReadOnly] public NativeArray<int2> Ranges;
            [ReadOnly] public NativeArray<float> Origins;
            public NativeArray<CloudVertex> Vertices;

            public void Execute(int index)
            {
                int archetype = Archetype[index];
                int2 range = Ranges[archetype];
                float3 origin = new float3(0f, Origins[archetype], 0f);
                float3 direction = Direction[index];

                // The outermost crossing along the ray: the surface stays closed and has no inner faces.
                float t = Reach;
                while (t > 0f && Field(origin + direction * t, range) >= 0f) t -= March;
                float inside = math.max(t, 0f);
                float outside = t + March;
                for (int i = 0; i < Bisections; i++)
                {
                    float middle = (inside + outside) * 0.5f;
                    if (Field(origin + direction * middle, range) < 0f) inside = middle;
                    else outside = middle;
                }

                float3 p = origin + direction * inside;
                float3 gradient = new float3(
                    Field(p + new float3(Slope, 0f, 0f), range) - Field(p - new float3(Slope, 0f, 0f), range),
                    Field(p + new float3(0f, Slope, 0f), range) - Field(p - new float3(0f, Slope, 0f), range),
                    Field(p + new float3(0f, 0f, Slope), range) - Field(p - new float3(0f, 0f, Slope), range));
                float3 normal = math.normalizesafe(gradient, direction);

                Vertices[index] = new CloudVertex
                {
                    Position = p,
                    Normal = normal,
                    Depth = 1f - math.saturate(Field(p + normal * Probe, range) / Probe)
                };
            }

            private float Field(float3 p, int2 range)
            {
                float distance = Reach;
                for (int i = range.x; i < range.y; i++)
                {
                    float4 sphere = Spheres[i];
                    float d = math.length(p - sphere.xyz) - sphere.w;
                    float h = math.max(Blend - math.abs(distance - d), 0f) / Blend;
                    distance = math.min(distance, d) - h * h * Blend * 0.25f;
                }
                return math.max(distance, -p.y);
            }
        }
    }
}
