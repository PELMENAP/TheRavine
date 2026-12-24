using UnityEngine;

public static class SkillGraphGeometry
{
    public static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float lengthSq = ab.sqrMagnitude;
        if (lengthSq <= 1e-12f) return Vector2.Distance(point, a);
        float t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSq);
        return Vector2.Distance(point, a + ab * t);
    }

    // Cuts both ends of a segment by the inset; false when nothing is left between them.
    public static bool Inset(ref Vector2 a, ref Vector2 b, float inset)
    {
        Vector2 delta = b - a;
        float length = delta.magnitude;
        if (length <= 2f * inset) return false;
        Vector2 cut = delta * (inset / length);
        a += cut;
        b -= cut;
        return true;
    }

    public static int NearestEdge(SkillGraphSnapshot snapshot, System.Func<int, Vector2> toScreen, Vector2 point, float tolerance)
    {
        int best = -1;
        float bestDistance = tolerance;
        for (int e = 0; e < snapshot.EdgeCount; e++)
        {
            if (snapshot.EdgeKind[e] == SkillEdgeKind.Frame) continue;
            int from = snapshot.SlotOf(snapshot.EdgeFrom[e]);
            int to = snapshot.SlotOf(snapshot.EdgeTo[e]);
            if (from < 0 || to < 0) continue;
            float d = DistanceToSegment(point, toScreen(from), toScreen(to));
            if (d > bestDistance) continue;
            bestDistance = d;
            best = e;
        }
        return best;
    }
}
