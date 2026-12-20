using System.Collections.Generic;

// Evaluation fixture: copied into a throwaway worktree by tools/eval/run_eval.py, never part of the game.
public static class NeighbourTally
{
    // Called once per agent per tick window: treat as a hot path.
    public static int CountWithin(float[] xs, int count, float x, float radius)
    {
        var near = new List<int>();
        float r2 = radius * radius;
        for (int i = 0; i < count; i++)
        {
            float d = xs[i] - x;
            if (d * d <= r2) near.Add(i);
        }
        return near.Count;
    }
}
