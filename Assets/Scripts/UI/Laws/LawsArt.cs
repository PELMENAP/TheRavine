using UnityEngine;
using UnityEngine.UIElements;

namespace TheRavine.UI.Laws
{
    internal static class LawsArt
    {
        public static void Tree(MeshGenerationContext ctx)
        {
            var r = ctx.visualElement.contentRect;
            var pen = ctx.painter2D;
            pen.strokeColor = ctx.visualElement.resolvedStyle.color;
            pen.lineWidth = 2;
            Vector2 Point(int x, int y) => new(r.x + r.width * x / 16, r.y + r.height * y / 16);
            pen.BeginPath();
            pen.MoveTo(Point(8, 13));
            pen.LineTo(Point(8, 4));
            pen.LineTo(Point(6, 2));
            pen.LineTo(Point(8, 0));
            pen.LineTo(Point(10, 2));
            pen.LineTo(Point(8, 4));
            for (int side = -1; side <= 1; side += 2)
            {
                pen.MoveTo(Point(8, 11));
                pen.LineTo(Point(8 + 4 * side, 15));
                pen.LineTo(Point(8 + 7 * side, 15));
                pen.MoveTo(Point(8, 10));
                pen.LineTo(Point(8 + 7 * side, 3));
                pen.MoveTo(Point(8 + 4 * side, 6));
                pen.LineTo(Point(8 + 4 * side, 2));
                pen.MoveTo(Point(8 + 2 * side, 8));
                pen.LineTo(Point(8 + 7 * side, 8));
                pen.MoveTo(Point(8, 13));
                pen.LineTo(Point(8 + 2 * side, 15));
            }
            pen.Stroke();
        }

        public static void Bar(MeshGenerationContext ctx, float fill)
        {
            var rect = ctx.visualElement.contentRect;
            var mid = rect.center;
            var p = ctx.painter2D;
            var color = ctx.visualElement.resolvedStyle.color;
            p.strokeColor = new Color(color.r, color.g, color.b, 0.35f);
            p.lineWidth = 1;
            p.BeginPath();
            p.MoveTo(new Vector2(rect.xMin, mid.y));
            p.LineTo(new Vector2(rect.xMax, mid.y));
            p.Stroke();
            p.strokeColor = color;
            p.lineWidth = 2;
            p.BeginPath();
            p.MoveTo(mid - Vector2.up * 7);
            p.LineTo(mid + Vector2.up * 7);
            if (fill != 0)
            {
                float length = Mathf.Clamp(Mathf.Abs(fill) * rect.width * 0.5f, 1, rect.width * 0.5f);
                var end = mid + Vector2.right * (Mathf.Sign(fill) * length);
                var fork = end - Vector2.right * (Mathf.Sign(fill) * Mathf.Min(5, length));
                p.MoveTo(mid);
                p.LineTo(end);
                p.LineTo(fork + Vector2.up * 4);
                p.MoveTo(end);
                p.LineTo(fork - Vector2.up * 4);
            }
            p.Stroke();
        }
    }
}
