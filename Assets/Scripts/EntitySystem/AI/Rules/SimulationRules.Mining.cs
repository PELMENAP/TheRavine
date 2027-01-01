using UnityEngine;

// Breaking a rock off the ground: one time for every body, divided by the speed of the tool (ObjectInfo.MineSpeed).
public sealed partial class SimulationRules
{
    [Header("Mining")]
    [Tooltip("Seconds of simulation one block takes with a tool of speed 1.")]
    [SerializeField, Min(0.1f)] private float mineSeconds = 5f;

    public float MineSeconds => mineSeconds;

    private void ValidateMining() => mineSeconds = Mathf.Max(mineSeconds, 0.1f);
}
