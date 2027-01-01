using System;
using System.Collections.Generic;
using UnityEngine;

namespace TheRavine.Generator.EndlessGenerators
{
    internal static class ConstructionFaceMerger
    {
        internal readonly struct Face
        {
            public readonly ConstructionCoverage.Surface Surface;
            public readonly Bounds Original;
            public readonly ConstructionAppearanceCatalog.Appearance Appearance;

            public Face(in ConstructionCoverage.Surface surface, Bounds original, in ConstructionAppearanceCatalog.Appearance appearance)
            {
                Surface = surface;
                Original = original;
                Appearance = appearance;
            }
        }

        private static readonly Comparison<Face> ByRow = (a, b) => Compare(in a, in b, true);
        private static readonly Comparison<Face> ByColumn = (a, b) => Compare(in a, in b, false);

        public static void Merge(List<Face> faces, bool repeat)
        {
            if (faces.Count < 2) return;
            MergeRuns(faces, repeat, true, ByRow);
            MergeRuns(faces, repeat, false, ByColumn);
        }

        private static int Compare(in Face a, in Face b, bool alongU)
        {
            int order = ((int)a.Surface.Face).CompareTo((int)b.Surface.Face);
            if (order != 0) return order;
            order = a.Surface.Plane.CompareTo(b.Surface.Plane);
            if (order != 0) return order;

            Rect l = a.Surface.Area, r = b.Surface.Area;
            order = (alongU ? l.yMin : l.xMin).CompareTo(alongU ? r.yMin : r.xMin);
            if (order != 0) return order;
            order = (alongU ? l.yMax : l.xMax).CompareTo(alongU ? r.yMax : r.xMax);
            return order != 0 ? order : (alongU ? l.xMin : l.yMin).CompareTo(alongU ? r.xMin : r.yMin);
        }

        private static void MergeRuns(List<Face> faces, bool repeat, bool alongU, Comparison<Face> compare)
        {
            faces.Sort(compare);
            int write = 0;
            Face previous = faces[0];
            for (int i = 1; i < faces.Count; i++)
            {
                Face current = faces[i];
                if (TryJoin(in previous, in current, repeat, alongU, out Face joined)) previous = joined;
                else
                {
                    faces[write++] = previous;
                    previous = current;
                }
            }
            faces[write++] = previous;
            faces.RemoveRange(write, faces.Count - write);
        }

        private static bool TryJoin(in Face a, in Face b, bool repeat, bool alongU, out Face joined)
        {
            joined = default;
            if (a.Surface.Face != b.Surface.Face || a.Surface.Plane != b.Surface.Plane) return false;
            Rect l = a.Surface.Area, r = b.Surface.Area;
            if (alongU ? l.yMin != r.yMin || l.yMax != r.yMax || l.xMax != r.xMin
                : l.xMin != r.xMin || l.xMax != r.xMax || l.yMax != r.yMin) return false;

            int face = (int)a.Surface.Face;
            var sa = a.Appearance.Face(face);
            var sb = b.Appearance.Face(face);
            Color32 ta = a.Appearance.tint, tb = b.Appearance.tint;
            if (sa.layer != sb.layer || sa.quarterTurns != sb.quarterTurns || ta.r != tb.r || ta.g != tb.g || ta.b != tb.b || ta.a != tb.a)
                return false;

            bool xFace = face < 2;
            bool yFace = face == 2 || face == 3;
            Vector3 am = a.Original.min, bm = b.Original.min;
            Vector3 az = a.Original.size, bz = b.Original.size;
            float u = xFace ? az.z : az.x, v = yFace ? az.z : az.y;
            if (u != (xFace ? bz.z : bz.x) || v != (yFace ? bz.z : bz.y)) return false;

            float du = ((xFace ? bm.z : bm.x) - (xFace ? am.z : am.x)) / u;
            float dv = ((yFace ? bm.z : bm.y) - (yFace ? am.z : am.y)) / v;
            if (du != 0f || dv != 0f)
                if (!repeat || du != Mathf.Round(du) || dv != Mathf.Round(dv)) return false;

            Rect area = Rect.MinMaxRect(l.xMin, l.yMin, alongU ? r.xMax : l.xMax, alongU ? l.yMax : r.yMax);
            var surface = new ConstructionCoverage.Surface(a.Surface.Face, a.Surface.Plane, area);
            joined = new Face(in surface, a.Original, in a.Appearance);
            return true;
        }
    }
}
