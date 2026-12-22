using UnityEngine;
using UnityEngine.UI;

namespace TheRavine.Extensions
{
    // Draws the strokes of one gesture sample inside its rect.
    public class GesturePreview : MaskableGraphic
    {
        private const float Thickness = 2f;

        private Point[] _points;

        public void Show(Gesture gesture)
        {
            _points = gesture.Points;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (_points == null || _points.Length < 2) return;

            Vector2 min = new(_points[0].X, _points[0].Y), max = min;
            foreach (Point point in _points)
            {
                Vector2 p = new(point.X, point.Y);
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }

            Rect rect = rectTransform.rect;
            float scale = (Mathf.Min(rect.width, rect.height) - Thickness) / Mathf.Max(max.x - min.x, max.y - min.y, 1e-3f);
            Vector2 middle = (min + max) * 0.5f;

            for (int i = 1; i < _points.Length; i++)
            {
                if (_points[i].StrokeID != _points[i - 1].StrokeID) continue;
                AddSegment(vh, Place(_points[i - 1], middle, scale, rect.center), Place(_points[i], middle, scale, rect.center));
            }
        }

        // Gesture points grow downwards, a rect grows upwards.
        private static Vector2 Place(Point point, Vector2 middle, float scale, Vector2 center) =>
            center + new Vector2(point.X - middle.x, middle.y - point.Y) * scale;

        private void AddSegment(VertexHelper vh, Vector2 from, Vector2 to)
        {
            Vector2 along = to - from;
            if (along.sqrMagnitude < 1e-6f) return;

            along = along.normalized * (Thickness * 0.5f);
            Vector2 side = new(-along.y, along.x);
            from -= along;
            to += along;

            int first = vh.currentVertCount;
            vh.AddVert(from - side, color, Vector2.zero);
            vh.AddVert(from + side, color, Vector2.zero);
            vh.AddVert(to + side, color, Vector2.zero);
            vh.AddVert(to - side, color, Vector2.zero);
            vh.AddTriangle(first, first + 1, first + 2);
            vh.AddTriangle(first, first + 2, first + 3);
        }
    }
}
