using System;
using System.Collections.Generic;
using TheRavine.Extensions;
using UnityEngine;

namespace TheRavine.Generator.EndlessGenerators
{
    internal static class ConstructionCoverage
    {
        internal enum Face { West, East, Bottom, Top, South, North }

        internal readonly struct Box
        {
            public readonly int X, Z, Width, Depth;
            public readonly Bounds Bounds;

            public Box(int x, int z, int width, int depth, Bounds bounds)
            {
                X = x;
                Z = z;
                Width = width;
                Depth = depth;
                Bounds = bounds;
            }
        }

        internal readonly struct Surface
        {
            public readonly Face Face;
            public readonly float Plane;
            public readonly Rect Area;

            public Surface(Face face, float plane, Rect area)
            {
                Face = face;
                Plane = plane;
                Area = area;
            }
        }

        internal interface IWorld
        {
            bool TryGetChunk(long key, out ChunkData chunk);
            bool TryGetBox(long key, in ObjectInstInfo info, out Box box);
        }

        public static bool IsEnclosed(IWorld world, in Box box)
            => !VisitFaces(world, in box, null);

        public static void CollectFaces(IWorld world, in Box box, List<Surface> surfaces)
            => VisitFaces(world, in box, surfaces);

        private static bool VisitFaces(IWorld world, in Box box, List<Surface> surfaces)
        {
            Vector3 min = box.Bounds.min;
            Vector3 max = box.Bounds.max;
            bool exposed = false;
            Span<Vector2> open = stackalloc Vector2[ObjectInfo.MaxLevels + 1];

            for (int faceIndex = 0; faceIndex <= (int)Face.North; faceIndex++)
            {
                Face face = (Face)faceIndex;
                bool acrossZ = face == Face.West || face == Face.East;
                bool horizontal = face == Face.Bottom || face == Face.Top;
                bool positive = (faceIndex & 1) != 0;
                float plane = acrossZ ? (positive ? max.x : min.x)
                    : horizontal ? (positive ? max.y : min.y) : positive ? max.z : min.z;
                int uCount = acrossZ ? box.Depth : box.Width;
                int vCount = horizontal ? box.Depth : 1;
                float uStart = acrossZ ? min.z : min.x;
                int firstSurface = surfaces?.Count ?? 0;
                bool wholeFace = true;

                for (int v = 0; v < vCount; v++)
                for (int u = 0; u < uCount; u++)
                {
                    int x = acrossZ ? box.X + (positive ? box.Width : -1) : box.X + u;
                    int z = acrossZ ? box.Z + u : horizontal ? box.Z + v : box.Z + (positive ? box.Depth : -1);
                    float uMin = uStart + u * MapGenerator.BuildScale;
                    float uMax = uMin + MapGenerator.BuildScale;
                    float vMin = horizontal ? min.z + v * MapGenerator.BuildScale : min.y;
                    float vMax = horizontal ? vMin + MapGenerator.BuildScale : max.y;

                    int count = 1;
                    open[0] = new Vector2(vMin, vMax);
                    FindCoverage(world, face, x, z, plane, uMin, uMax, open, ref count);
                    wholeFace &= count == 1 && open[0].x == vMin && open[0].y == vMax;
                    if (count == 0) continue;
                    if (surfaces == null) return true;
                    exposed = true;
                    for (int i = 0; i < count; i++)
                        surfaces.Add(new Surface(face, plane, Rect.MinMaxRect(uMin, open[i].x, uMax, open[i].y)));
                }

                if (wholeFace && surfaces != null && uCount * vCount > 1)
                {
                    surfaces.RemoveRange(firstSurface, surfaces.Count - firstSurface);
                    surfaces.Add(new Surface(face, plane,
                        Rect.MinMaxRect(uStart, horizontal ? min.z : min.y, acrossZ ? max.z : max.x, horizontal ? max.z : max.y)));
                }
            }

            return exposed;
        }

        private static void FindCoverage(IWorld world, Face face, int x, int z, float plane, float uMin, float uMax,
            Span<Vector2> open, ref int count)
        {
            long key = MapGenerator.CellToChunkBuild(x, z);
            if (!world.TryGetChunk(key, out ChunkData chunk)) return;

            int cell = MapGenerator.CellToLocalIdxBuild(x, z);
            int upper = chunk.UpperCount[cell];
            for (int level = 0; count > 0 && level < ObjectInfo.MaxLevels && (level == 0 || upper > 0);)
            {
                if (!chunk.TryGetObject(cell, level, out ObjectInstInfo obj))
                {
                    level++;
                    continue;
                }

                int next = obj.BaseLevel + obj.Levels;
                upper -= next - Math.Max(level, 1);
                level = next;
                if (!world.TryGetBox(key, in obj, out Box neighbour)) continue;

                Vector3 min = neighbour.Bounds.min;
                Vector3 max = neighbour.Bounds.max;
                switch (face)
                {
                    case Face.West:
                    case Face.East:
                        if ((face == Face.West ? max.x : min.x) == plane && min.z <= uMin && max.z >= uMax)
                            Subtract(open, ref count, min.y, max.y);
                        break;
                    case Face.Bottom:
                    case Face.Top:
                        if ((face == Face.Bottom ? max.y : min.y) == plane && min.x <= uMin && max.x >= uMax)
                            Subtract(open, ref count, min.z, max.z);
                        break;
                    default:
                        if ((face == Face.South ? max.z : min.z) == plane && min.x <= uMin && max.x >= uMax)
                            Subtract(open, ref count, min.y, max.y);
                        break;
                }
            }
        }

        private static void Subtract(Span<Vector2> open, ref int count, float lo, float hi)
        {
            for (int i = count - 1; i >= 0; i--)
            {
                Vector2 span = open[i];
                if (lo >= span.y || hi <= span.x) continue;
                if (lo <= span.x && hi >= span.y)
                    open[i] = open[--count];
                else if (lo <= span.x)
                    open[i].x = hi;
                else if (hi >= span.y)
                    open[i].y = lo;
                else
                {
                    open[i].y = lo;
                    open[count++] = new Vector2(hi, span.y);
                }
            }
        }
    }
}
