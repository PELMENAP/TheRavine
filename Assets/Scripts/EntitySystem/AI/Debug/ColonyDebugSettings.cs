using UnityEngine;
using Unity.Mathematics;

[CreateAssetMenu(fileName = "ColonyDebugSettings", menuName = "Gameplay/Colony Debug Settings")]
public sealed class ColonyDebugSettings : ScriptableObject
{
    [Header("Simulation logs")]
    [SerializeField] private bool simulationLogEnabled;
    [SerializeField, Min(1f)] private float simulationLogIntervalSeconds = 10f;
    [SerializeField] private bool behaviourDescriptorsEnabled;
    [SerializeField] private bool lifeLogEnabled;
    [SerializeField] private bool colonySpeechTableEnabled;
    [SerializeField] private bool brainDistanceEnabled;
    [SerializeField, Range(2, ColonyRegistry.MaxColonies)] private int brainDistanceMaxColonies = 32;
    [SerializeField, Range(0, BehaviourMotifLog.Slots)] private int motifTopK;
    [SerializeField] private bool perfColumnsEnabled;

    [Header("Colony canvas")]
    [SerializeField] private bool canvasExportEnabled;
    [SerializeField, Range(0f, 0.999f)] private float canvasDecay = 0.9f;
    [SerializeField, Min(0f)] private float canvasTerritorySpan;

    [Header("World debug views (Editor)")]
    [SerializeField] private bool showNestViews;

    public bool SimulationLogEnabled
    {
        get => simulationLogEnabled;
#if UNITY_EDITOR
        internal set => simulationLogEnabled = value;
#endif
    }
    public float SimulationLogIntervalSeconds => simulationLogIntervalSeconds;
    public bool BehaviourDescriptorsEnabled => behaviourDescriptorsEnabled;
    public bool LifeLogEnabled => lifeLogEnabled;
    public bool ColonySpeechTableEnabled => colonySpeechTableEnabled;
    public bool BrainDistanceEnabled => brainDistanceEnabled;
    public int BrainDistanceMaxColonies => brainDistanceMaxColonies;
    public int MotifTopK => motifTopK;
    public bool PerfColumnsEnabled => perfColumnsEnabled;
    public bool CanvasExportEnabled => canvasExportEnabled;
    public float CanvasDecay => canvasDecay;
    public float CanvasTerritorySpan => canvasTerritorySpan;
    public bool ShowNestViews => showNestViews;

    private static ColonyDebugSettings _default;
    private static ColonyDebugSettings _active;

    public static ColonyDebugSettings Active
    {
        get
        {
            if (_active != null) return _active;
            if (_default == null)
            {
                _default = CreateInstance<ColonyDebugSettings>();
                _default.hideFlags = HideFlags.HideAndDontSave;
            }
            return _default;
        }
    }

    public static void Bind(ColonyDebugSettings settings)
    {
        if (settings != null) settings.ValidateValues();
        _active = settings;
    }

    public static void Release() => _active = null;

    public string FlagsLabel()
    {
        return perfColumnsEnabled ? "perf_columns=1" : "perf_columns=0";
    }

    private void OnValidate() => ValidateValues();

    private void ValidateValues()
    {
        if (!(simulationLogIntervalSeconds >= 1f)) simulationLogIntervalSeconds = 1f;
        brainDistanceMaxColonies = math.clamp(brainDistanceMaxColonies, 2, ColonyRegistry.MaxColonies);
        motifTopK = math.clamp(motifTopK, 0, BehaviourMotifLog.Slots);
        canvasDecay = math.clamp(canvasDecay, 0f, 0.999f);
        if (!(canvasTerritorySpan >= 0f)) canvasTerritorySpan = 0f;
    }
}
