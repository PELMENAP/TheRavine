using UnityEngine;

namespace TheRavine.Base
{
    /// <summary>
    /// Deterministic sagging overhead cable math that keeps both attachment endpoints exact.
    /// </summary>
    public static class MenuCatenaryMath
    {
        /// <summary>
        /// Evaluates a parabolic approximation of a hanging catenary between start and end with peak sag at t = 0.5.
        /// Guarantees start at t = 0 and end at t = 1.
        /// </summary>
        public static Vector3 Evaluate(Vector3 start, Vector3 end, float sag, float t)
        {
            float clamped = Mathf.Clamp01(t);
            Vector3 p = Vector3.Lerp(start, end, clamped);
            float droop = 4f * sag * clamped * (1f - clamped);
            p.y -= droop;
            return p;
        }

        /// <summary>
        /// Evaluates a broken wire hanging down from an overhead insulator anchor and resting on groundY.
        /// Guarantees anchor at t = 0 and resting ground touch at t = 1.
        /// </summary>
        public static Vector3 EvaluateBroken(Vector3 anchor, Vector3 groundEnd, float curveOut, float t)
        {
            float clamped = Mathf.Clamp01(t);
            if (clamped <= 0f) return anchor;
            if (clamped >= 1f) return groundEnd;
            float xzCurve = Mathf.Pow(clamped, 1.45f);
            float yCurve = Mathf.Pow(clamped, 2.0f);
            Vector3 dirXZ = new(groundEnd.x - anchor.x, 0f, groundEnd.z - anchor.z);
            float len = dirXZ.magnitude;
            Vector3 side = len > 1e-4f ? new Vector3(-dirXZ.z / len, 0f, dirXZ.x / len) : Vector3.right;
            float sway = Mathf.Sin(clamped * Mathf.PI) * curveOut;

            return new Vector3(
                Mathf.Lerp(anchor.x, groundEnd.x, xzCurve) + side.x * sway,
                Mathf.Lerp(anchor.y, groundEnd.y, yCurve),
                Mathf.Lerp(anchor.z, groundEnd.z, xzCurve) + side.z * sway);
        }

        public static void SampleLine(Vector3 start, Vector3 end, float sag, Vector3[] destination)
        {
            if (destination == null || destination.Length < 2) return;
            int last = destination.Length - 1;
            for (int i = 0; i <= last; i++)
                destination[i] = Evaluate(start, end, sag, i / (float)last);
        }

        public static void SampleBroken(Vector3 anchor, Vector3 groundEnd, float curveOut, Vector3[] destination)
        {
            if (destination == null || destination.Length < 2) return;
            int last = destination.Length - 1;
            for (int i = 0; i <= last; i++)
                destination[i] = EvaluateBroken(anchor, groundEnd, curveOut, i / (float)last);
        }
    }
}
