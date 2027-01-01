using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace TheRavine.Extensions
{
    // Saved samples are normalized by PDollar. Live samples retain screen pixels.
    public sealed class GesturePreview : VisualElement
    {
        private IReadOnlyList<Point> points;
        private bool live;

        public GesturePreview()
        {
            generateVisualContent += Draw;
        }

        public void Show(IReadOnlyList<Point> source, bool recording = false)
        {
            points = source;
            live = recording;
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext context)
        {
            if (points == null || points.Count < 2) return;
            Vector2 min = new(points[0].X, points[0].Y), max = min;
            if (!live)
            {
                for (int i = 1; i < points.Count; i++)
                {
                    Vector2 p = new(points[i].X, points[i].Y);
                    min = Vector2.Min(min, p);
                    max = Vector2.Max(max, p);
                }
            }
            float scale = (Mathf.Min(contentRect.width, contentRect.height) - 4f) /
                          Mathf.Max(max.x - min.x, max.y - min.y, 0.001f);
            var pen = context.painter2D;
            pen.strokeColor = resolvedStyle.color;
            pen.lineWidth = 2f;
            pen.BeginPath();
            for (int i = 0; i < points.Count; i++)
            {
                Point p = points[i];
                Vector2 at = live
                    ? this.WorldToLocal(RuntimePanelUtils.ScreenToPanel(panel, new Vector2(p.X, Screen.height + p.Y)))
                    : contentRect.center + (new Vector2(p.X, p.Y) - (min + max) * 0.5f) * scale;
                if (i == 0 || p.StrokeID != points[i - 1].StrokeID) pen.MoveTo(at);
                else pen.LineTo(at);
            }
            pen.Stroke();
        }
    }
}
