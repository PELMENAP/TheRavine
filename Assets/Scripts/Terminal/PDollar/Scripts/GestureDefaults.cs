using UnityEngine;

namespace TheRavine.Extensions
{
    // In the same screen coordinates as the drawing pad, with Y increasing downwards.
    internal static class GestureDefaults
    {
        internal static Gesture[] Create()
        {
            var circle = new Point[33];
            var wave = new Point[33];
            for (int i = 0; i < circle.Length; i++)
            {
                float t = i / (float)(circle.Length - 1);
                float angle = t * 2f * Mathf.PI;
                circle[i] = new Point(Mathf.Cos(angle), Mathf.Sin(angle), 1);
                wave[i] = new Point(t, -0.22f * Mathf.Sin(angle), 1);
            }

            return new[]
            {
                new Gesture(circle, "circle"),
                new Gesture(new Point[] { new(-1, -1, 1), new(1, 1, 1), new(-1, 1, 2), new(1, -1, 2) }, "cross"),
                new Gesture(new Point[] { new(0, 0, 1), new(2, 0, 1), new(1, -1, 2), new(2, 0, 2), new(1, 1, 2) }, "arrow"),
                new Gesture(wave, "wave")
            };
        }
    }
}
