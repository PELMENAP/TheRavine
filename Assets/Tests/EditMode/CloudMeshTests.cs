using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using TheRavine.Generator;

[Category("Core")]
public class CloudMeshTests
{
    private static readonly int[] TriangleBudget = { 1500, 400, 100 };
    private CloudMeshes _meshes;

    [OneTimeSetUp]
    public void Build() => _meshes = CloudMeshBuilder.Build();

    [OneTimeTearDown]
    public void Release() => _meshes.Dispose();

    [Test]
    public void EveryLodKeepsItsTriangleBudget()
    {
        for (int lod = 0; lod < CloudMeshBuilder.LodCount; lod++)
            Assert.LessOrEqual(_meshes.Topology(lod).Length / 3, TriangleBudget[lod]);
    }

    [Test]
    public void NormalsAreFiniteAndUnit()
    {
        for (int i = 0; i < _meshes.Vertices.Length; i++)
        {
            CloudVertex v = _meshes.Vertices[i];
            Assert.IsTrue(math.all(math.isfinite(v.Position)) && math.all(math.isfinite(v.Normal)));
            Assert.AreEqual(1f, math.length(v.Normal), 1e-3f);
            Assert.That(v.Depth, Is.InRange(0f, 1f));
        }
    }

    [Test]
    public void EveryEdgeIsSharedByTwoTriangles()
    {
        for (int lod = 0; lod < CloudMeshBuilder.LodCount; lod++)
        {
            NativeArray<uint> indices = _meshes.Topology(lod);
            var edges = new Dictionary<(uint, uint), int>();
            for (int t = 0; t < indices.Length; t += 3)
            for (int k = 0; k < 3; k++)
            {
                uint a = indices[t + k], b = indices[t + (k + 1) % 3];
                Assert.Less(a, (uint)_meshes.VertexCount[lod]);
                var key = a < b ? (a, b) : (b, a);
                edges.TryGetValue(key, out int used);
                edges[key] = used + 1;
            }
            foreach (int used in edges.Values) Assert.AreEqual(2, used);
        }
    }

    [Test]
    public void ShapesFollowTheContract()
    {
        for (int lod = 0; lod < CloudMeshBuilder.LodCount; lod++)
        for (int archetype = 0; archetype < CloudMeshBuilder.ArchetypeCount; archetype++)
        {
            NativeArray<CloudVertex> surface = _meshes.Surface(lod, archetype);
            float3 min = new float3(float.MaxValue), max = new float3(float.MinValue);
            for (int i = 0; i < surface.Length; i++)
            {
                min = math.min(min, surface[i].Position);
                max = math.max(max, surface[i].Position);
            }
            float3 size = max - min;
            string name = $"archetype {archetype}, LOD {lod}";
            Assert.AreEqual(0f, min.y, 1e-4f, name);
            Assert.LessOrEqual(math.max(size.x, size.z), 1.001f, name);

            float widest = 0f, widestHeight = 0f, atBase = 0f;
            for (int i = 0; i < surface.Length; i++)
            {
                float3 p = surface[i].Position;
                float reach = math.length(p.xz);
                if (p.y < size.y * 0.04f) atBase = math.max(atBase, reach);
                if (reach <= widest) continue;
                widest = reach;
                widestHeight = p.y;
            }
            Assert.Less(atBase, widest * 0.99f, name);

            if (archetype >= CloudMeshBuilder.FirstStorm)
                Assert.Greater(widestHeight, size.y * 0.5f, name);
            else
                Assert.LessOrEqual(size.y, math.min(size.x, size.z) * 0.5f, name);
        }
    }

    [Test]
    public void TheBaseIsNearlyFlat()
    {
        for (int archetype = 0; archetype < CloudMeshBuilder.ArchetypeCount; archetype++)
        {
            NativeArray<CloudVertex> surface = _meshes.Surface(0, archetype);
            float height = _meshes.Height(archetype);
            int flat = 0;
            for (int i = 0; i < surface.Length; i++)
                if (surface[i].Position.y < height * 0.02f && surface[i].Normal.y < -0.9f) flat++;
            Assert.Greater(flat, 8, $"archetype {archetype}");
            Assert.Greater(_meshes.BaseRadius(archetype), 0.1f, $"archetype {archetype}");
        }
    }
}
