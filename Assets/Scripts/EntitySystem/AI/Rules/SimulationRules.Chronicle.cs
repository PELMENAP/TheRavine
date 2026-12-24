using UnityEngine;

// What a line has to live through before its chronicle records it.
public sealed partial class SimulationRules
{
    [Header("Chronicle")]
    [SerializeField] private float chronicleWinterSeconds = 300f;
    [SerializeField] private float chronicleSickSeconds = 20f;
    [SerializeField, Range(0f, 1f)] private float chronicleDyingFraction = 0.2f;
    [SerializeField, Range(0f, 1f)] private float chronicleRecoveredFraction = 0.6f;
    [SerializeField] private float chronicleTrailDistance = 400f;
    [SerializeField] private int chronicleDeepGenerations = 4;

    public float ChronicleWinterSeconds => chronicleWinterSeconds;
    public float ChronicleSickSeconds => chronicleSickSeconds;
    public float ChronicleDyingFraction => chronicleDyingFraction;
    public float ChronicleRecoveredFraction => chronicleRecoveredFraction;
    public float ChronicleTrailDistance => chronicleTrailDistance;
    public int ChronicleDeepGenerations => chronicleDeepGenerations;

    private void ValidateChronicle()
    {
        chronicleWinterSeconds = Mathf.Max(chronicleWinterSeconds, 0f);
        chronicleSickSeconds = Mathf.Max(chronicleSickSeconds, 0f);
        chronicleDyingFraction = Mathf.Clamp01(chronicleDyingFraction);
        chronicleRecoveredFraction = Mathf.Clamp(chronicleRecoveredFraction, chronicleDyingFraction, 1f);
        chronicleTrailDistance = Mathf.Max(chronicleTrailDistance, 0f);
        chronicleDeepGenerations = Mathf.Max(chronicleDeepGenerations, 2);
    }
}
