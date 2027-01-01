using System;
using System.Collections.Generic;
using NUnit.Framework;
using TheRavine.Generator;
using TheRavine.Generator.EndlessGenerators;
using UnityEngine;

[Category("Core")]
public class ConstructionCoverageTests
{
    private sealed class World : ConstructionCoverage.IWorld, IDisposable
    {
        private readonly Dictionary<long, ChunkData> chunks = new();
        public long MissingKey = long.MinValue;
        public int Reads;

        public bool TryGetChunk(long key, out ChunkData chunk)
        {
            Reads++;
            chunk = null;
            return key != MissingKey && chunks.TryGetValue(key, out chunk);
        }

        public bool TryGetBox(long key, in ObjectInstInfo info, out ConstructionCoverage.Box box)
        {
            int width = info.SecondaryCount > 0 ? 2 : 1;
            int depth = info.SecondaryCount > 1 ? 2 : 1;
            var size = new Vector3(width, info.Levels, depth);
            Vector3 center = info.Position + new Vector3((width - 1) * 0.5f, size.y * 0.5f, (depth - 1) * 0.5f);
            box = new ConstructionCoverage.Box((int)info.Position.x, (int)info.Position.z, width, depth, new Bounds(center, size));
            return info.PrefabID == 1;
        }

        public ConstructionCoverage.Box Add(int x, int z, int level, float gap = 0f, int prefab = 1, int width = 1, int height = 1, int depth = 1, ushort appearanceId = 0)
        {
            long key = MapGenerator.CellToChunkBuild(x, z);
            if (!chunks.TryGetValue(key, out ChunkData chunk)) chunks.Add(key, chunk = new ChunkData());
            Span<int> extra = stackalloc int[ObjectInstInfo.MaxSecondary];
            int count = 0;
            for (int dz = 0; dz < depth; dz++)
            for (int dx = 0; dx < width; dx++)
                if (dx != 0 || dz != 0) extra[count++] = MapGenerator.CellToLocalIdxBuild(x + dx, z + dz);

            var info = new ObjectInstInfo(new Vector3(x, level + gap, z), prefab, 1) { AppearanceId = appearanceId };
            int index = MapGenerator.CellToLocalIdxBuild(x, z);
            Assert.IsTrue(chunk.TryAddObject(index, in info, extra[..count], height, level));
            Assert.IsTrue(chunk.TryGetObject(index, level, out info));
            TryGetBox(key, in info, out var box);
            return box;
        }

        public void Remove(int x, int z, int level)
            => Assert.IsTrue(chunks[MapGenerator.CellToChunkBuild(x, z)].RemoveObject(MapGenerator.CellToLocalIdxBuild(x, z), level));

        public void Dispose()
        {
            foreach (var chunk in chunks.Values) chunk.Dispose();
        }
    }

    [Test]
    public void StackCentreNeedsAllSixOpaqueContactsAcrossAChunkSeam()
    {
        using var world = new World();
        int x = MapGenerator.BuildSide - 1;
        for (int z = -1; z <= 1; z++)
        for (int dx = -1; dx <= 1; dx++)
        for (int y = 0; y < 3; y++)
            if (dx != 0 || z != 0 || y != 1) world.Add(x + dx, z, y);
        var centre = world.Add(x, 0, 1);
        Assert.IsTrue(ConstructionCoverage.IsEnclosed(world, in centre));

        foreach (var face in new[] { (x - 1, 0, 1), (x + 1, 0, 1), (x, 0, 0), (x, 0, 2), (x, -1, 1), (x, 1, 1) })
        {
            world.Remove(face.Item1, face.Item2, face.Item3);
            Assert.IsFalse(ConstructionCoverage.IsEnclosed(world, in centre));
            world.Add(face.Item1, face.Item2, face.Item3);
            Assert.IsTrue(ConstructionCoverage.IsEnclosed(world, in centre));
        }

        world.MissingKey = MapGenerator.CellToChunkBuild(x + 1, 0);
        Assert.IsFalse(ConstructionCoverage.IsEnclosed(world, in centre));
        world.MissingKey = long.MinValue;
        Assert.IsTrue(ConstructionCoverage.IsEnclosed(world, in centre));
        world.Remove(x + 1, 0, 1);
        world.Add(x + 1, 0, 1, gap: 0.1f);
        Assert.IsFalse(ConstructionCoverage.IsEnclosed(world, in centre));
        world.Remove(x + 1, 0, 1);
        world.Add(x + 1, 0, 1, prefab: 2);
        Assert.IsFalse(ConstructionCoverage.IsEnclosed(world, in centre));
    }

    [Test]
    public void DifferentAppearancesShareNoInternalFaceAcrossAChunkSeam()
    {
        using var world = new World();
        int x = MapGenerator.BuildSide - 1;
        var left = world.Add(x, 0, 0, appearanceId: 2);
        var right = world.Add(x + 1, 0, 0, appearanceId: 3);
        var faces = new List<ConstructionCoverage.Surface>();
        ConstructionCoverage.CollectFaces(world, in left, faces);
        ConstructionCoverage.CollectFaces(world, in right, faces);
        Assert.AreEqual(10, faces.Count);
        Assert.IsFalse(faces.Exists(f => f.Plane == x + 0.5f && f.Face is ConstructionCoverage.Face.West or ConstructionCoverage.Face.East));

        world.MissingKey = MapGenerator.CellToChunkBuild(x + 1, 0);
        faces.Clear();
        ConstructionCoverage.CollectFaces(world, in left, faces);
        Assert.AreEqual(6, faces.Count);
        world.MissingKey = long.MinValue;
        faces.Clear();
        ConstructionCoverage.CollectFaces(world, in left, faces);
        Assert.AreEqual(5, faces.Count);
        world.Remove(x + 1, 0, 0);
        faces.Clear();
        ConstructionCoverage.CollectFaces(world, in left, faces);
        Assert.AreEqual(6, faces.Count);
    }

    [Test]
    public void WallAndStairsEmitOnlyTheirExposedFaces()
    {
        using var world = new World();
        var boxes = new List<ConstructionCoverage.Box>();
        var faces = new List<ConstructionCoverage.Surface>();
        for (int x = 0; x < 3; x++)
        for (int y = 0; y < 2; y++)
            boxes.Add(world.Add(x, 0, y));
        foreach (var box in boxes) ConstructionCoverage.CollectFaces(world, in box, faces);
        Assert.AreEqual(22, faces.Count);

        using var stairs = new World();
        boxes.Clear();
        faces.Clear();
        boxes.Add(stairs.Add(0, 0, 0));
        boxes.Add(stairs.Add(1, 0, 0));
        boxes.Add(stairs.Add(1, 0, 1));
        foreach (var box in boxes) ConstructionCoverage.CollectFaces(stairs, in box, faces);
        Assert.AreEqual(14, faces.Count);
    }

    [Test]
    public void MixedSizesClipPartialCoverageWithoutStretchingTheTexture()
    {
        using var world = new World();
        var large = world.Add(0, 0, 0, width: 2, height: 2, depth: 2);
        world.Add(2, 0, 0, gap: 0.25f, width: 2);
        var faces = new List<ConstructionCoverage.Surface>();
        ConstructionCoverage.CollectFaces(world, in large, faces);
        var builder = new ConstructionMeshBuilder();
        Assert.IsTrue(ConstructionAppearanceCatalog.TryFind(ConstructionAppearanceCatalog.Forms.Large, 2, out var appearance));
        float area = 0f;
        foreach (var face in faces)
        {
            if (face.Face != ConstructionCoverage.Face.East) continue;
            area += face.Area.width * face.Area.height;
            builder.Add(in face, large.Bounds, in appearance, Vector3.zero);
        }
        Assert.AreEqual(3f, area);
        Assert.AreEqual(3, builder.FaceCount);
        var mesh = new Mesh();
        try
        {
            builder.Publish(mesh);
            Assert.AreEqual(1, mesh.subMeshCount);
            Assert.AreEqual(18, (int)mesh.GetIndexCount(0));
            var uv = new List<Vector3>();
            mesh.GetUVs(0, uv);
            Assert.IsTrue(uv.Exists(t => t.y == 0.125f && t.z == appearance.side.layer));
            Assert.IsTrue(uv.Exists(t => t.y == 0.625f && t.z == appearance.side.layer));
        }
        finally { UnityEngine.Object.DestroyImmediate(mesh); }
    }

    [Test]
    public void MergingKeepsFourRepeatsAndLeavesDifferentTintOrPhaseSeparate()
    {
        Assert.IsTrue(ConstructionAppearanceCatalog.TryFind(ConstructionAppearanceCatalog.Forms.Unit, 2, out var brick));
        Assert.IsTrue(ConstructionAppearanceCatalog.TryFind(ConstructionAppearanceCatalog.Forms.Unit, 3, out var blue));
        var sources = new List<ConstructionFaceMerger.Face>();
        for (int i = 0; i < 4; i++) sources.Add(MergeFace(i, i, in brick));
        ConstructionFaceMerger.Merge(sources, repeat: true);
        Assert.AreEqual(1, sources.Count);

        var builder = new ConstructionMeshBuilder();
        var row = sources[0];
        builder.Add(in row.Surface, row.Original, in row.Appearance, Vector3.zero);
        var mesh = new Mesh();
        try
        {
            builder.Publish(mesh);
            var uv = new List<Vector3>();
            mesh.GetUVs(0, uv);
            Assert.AreEqual(0f, uv[0].x);
            Assert.AreEqual(4f, uv[1].x);
        }
        finally { UnityEngine.Object.DestroyImmediate(mesh); }

        sources.Clear();
        sources.Add(MergeFace(0, 0, in brick));
        sources.Add(MergeFace(1, 1, in blue));
        sources.Add(MergeFace(2, 1.5f, in blue));
        var turned = blue;
        turned.side.quarterTurns = 1;
        sources.Add(MergeFace(3, 2.5f, in turned));
        ConstructionFaceMerger.Merge(sources, repeat: true);
        Assert.AreEqual(4, sources.Count);

        sources.Clear();
        sources.Add(MergeFace(0, 0, in brick));
        sources.Add(MergeFace(1, 1, in brick));
        ConstructionFaceMerger.Merge(sources, repeat: false);
        Assert.AreEqual(2, sources.Count);
    }

    private static ConstructionFaceMerger.Face MergeFace(int x, float originalX, in ConstructionAppearanceCatalog.Appearance appearance)
    {
        var original = new Bounds(new Vector3(originalX + 0.5f, 0.5f, 0f), Vector3.one);
        var face = new ConstructionCoverage.Surface(ConstructionCoverage.Face.South, -0.5f, new Rect(x, 0f, 1f, 1f));
        return new ConstructionFaceMerger.Face(in face, original, in appearance);
    }

    [Test]
    public void ThinWallAndCameraChangesLeaveGeometricStateIndependent()
    {
        using var world = new World();
        for (int x = 0; x < 3; x++)
        for (int y = 0; y < 3; y++)
        {
            var box = world.Add(x, 0, y);
            Assert.IsFalse(ConstructionCoverage.IsEnclosed(world, in box));
        }

        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        try
        {
            var mesh = go.GetComponent<MeshRenderer>();
            var visibility = new NearObjectVisibility();
            visibility.HideConstruction(mesh);
            int reads = world.Reads;
            visibility.Apply(default, false, null, 0f, true);
            visibility.Apply(default, false, null, 1f, false);
            Assert.AreEqual(reads, world.Reads);
            Assert.IsTrue(mesh.forceRenderingOff);
            visibility.ClearConstruction();
            Assert.IsFalse(mesh.forceRenderingOff);
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }
}
