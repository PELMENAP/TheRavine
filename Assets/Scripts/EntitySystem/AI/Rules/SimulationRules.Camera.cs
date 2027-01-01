using UnityEngine;

public sealed partial class SimulationRules
{
    [SerializeField] private float cameraScaleStep = 0.05f;
    [SerializeField] private float cameraScaleMin = 0f;
    [SerializeField] private float cameraScaleMax = 1f;

    [Header("Camera: free look")]
    [Tooltip("Поворот вокруг вертикали за drag на всю сторону квадрата управления, градусов.")]
    [SerializeField, Min(0f)] private float cameraYawDegreesPerSide = 180f;
    [Tooltip("Наклон за drag на всю сторону квадрата управления, градусов.")]
    [SerializeField, Min(0f)] private float cameraPitchDegreesPerSide = 60f;
    [SerializeField, Range(-89f, 89f)] private float cameraPitchMin = 15f;
    [SerializeField, Range(0f, 89f)] private float cameraPitchMax = 65f;
    [SerializeField, Range(0f, 89f)] private float cameraPitchInitial = 40f;
    [Tooltip("Смещение указателя в пикселях, после которого нажатие становится drag и подавляет клик.")]
    [SerializeField, Min(0f)] private float cameraDragThresholdPixels = 6f;
    [Tooltip("A press held still this long is a blow, and only the longer way below turns it into a drag.")]
    [SerializeField, Min(0f)] private float cameraHoldSeconds = 0.12f;
    [SerializeField, Min(0f)] private float cameraHeldDragThresholdPixels = 48f;

    [Tooltip("Инвертировать горизонталь drag: по умолчанию вправо — камера поворачивается влево.")]
    [SerializeField] private bool cameraInvertDragYaw = false;
    [Tooltip("Инвертировать вертикаль drag: по умолчанию вверх — камера наклоняется вниз.")]
    [SerializeField] private bool cameraInvertDragPitch = false;

    [Header("Camera: anchor")]
    [Tooltip("Высота точки, на которую смотрит камера, над позицией игрока, мировых единиц. 0 — в ноги.")]
    [SerializeField] private float cameraPivotHeight = 1.5f;

    [Header("Camera: distance")]
    [Tooltip("Расстояние от точки опоры до камеры: scale 0 — максимум, scale 1 — минимум.")]
    [SerializeField, Min(1f)] private float cameraDistanceMax = 46f;
    [SerializeField, Min(1f)] private float cameraDistanceMin = 14f;
    [Tooltip("Запас камеры над рельефом под ней, мировых единиц.")]
    [SerializeField, Min(0f)] private float cameraTerrainClearance = 2f;

    [Header("Camera: optics")]
    [SerializeField, Range(20f, 120f)] private float cameraFovMin = 35f;
    [SerializeField, Range(20f, 120f)] private float cameraFovMax = 85f;
    [SerializeField, Range(20f, 120f)] private float cameraFovInitial = 60f;
    [SerializeField, Min(0f)] private float cameraOpticsMaxDelta = 10f;

    public float CameraScaleStep => cameraScaleStep;
    public float CameraScaleMin => cameraScaleMin;
    public float CameraScaleMax => cameraScaleMax;
    public float CameraYawDegreesPerSide => cameraYawDegreesPerSide;
    public float CameraPitchDegreesPerSide => cameraPitchDegreesPerSide;
    public float CameraPitchMin => Mathf.Min(cameraPitchMin, cameraPitchMax);
    public float CameraPitchMax => Mathf.Max(cameraPitchMin, cameraPitchMax);
    public float CameraPitchInitial => Mathf.Clamp(cameraPitchInitial, CameraPitchMin, CameraPitchMax);
    public float CameraDragThresholdPixels => cameraDragThresholdPixels;
    public float CameraHoldSeconds => cameraHoldSeconds;
    public float CameraHeldDragThresholdPixels => Mathf.Max(cameraHeldDragThresholdPixels, cameraDragThresholdPixels);
    public bool CameraInvertDragYaw => cameraInvertDragYaw;
    public bool CameraInvertDragPitch => cameraInvertDragPitch;
    public float CameraPivotHeight => cameraPivotHeight;
    public float CameraDistanceMax => Mathf.Max(cameraDistanceMin, cameraDistanceMax);
    public float CameraDistanceMin => Mathf.Min(cameraDistanceMin, cameraDistanceMax);
    public float CameraTerrainClearance => cameraTerrainClearance;
    public float CameraFovMin => Mathf.Min(cameraFovMin, cameraFovMax);
    public float CameraFovMax => Mathf.Max(cameraFovMin, cameraFovMax);
    public float CameraFovInitial => Mathf.Clamp(cameraFovInitial, CameraFovMin, CameraFovMax);
    public float CameraOpticsMaxDelta => cameraOpticsMaxDelta;

    public static CameraInputs CameraSettings => new(Active);

    public readonly struct CameraInputs
    {
        private readonly SimulationRules rules;
        internal CameraInputs(SimulationRules rules) => this.rules = rules;
        public float CameraScaleStep => rules.CameraScaleStep;
        public float CameraScaleMin => rules.CameraScaleMin;
        public float CameraScaleMax => rules.CameraScaleMax;
        public float CameraYawDegreesPerSide => rules.CameraYawDegreesPerSide;
        public float CameraPitchDegreesPerSide => rules.CameraPitchDegreesPerSide;
        public float CameraPitchMin => rules.CameraPitchMin;
        public float CameraPitchMax => rules.CameraPitchMax;
        public float CameraPitchInitial => rules.CameraPitchInitial;
        public float CameraDragThresholdPixels => rules.CameraDragThresholdPixels;
        public float CameraHoldSeconds => rules.CameraHoldSeconds;
        public float CameraHeldDragThresholdPixels => rules.CameraHeldDragThresholdPixels;
        public bool CameraInvertDragYaw => rules.CameraInvertDragYaw;
        public bool CameraInvertDragPitch => rules.CameraInvertDragPitch;
        public float CameraPivotHeight => rules.CameraPivotHeight;
        public float CameraDistanceMax => rules.CameraDistanceMax;
        public float CameraDistanceMin => rules.CameraDistanceMin;
        public float CameraTerrainClearance => rules.CameraTerrainClearance;
        public float CameraFovMin => rules.CameraFovMin;
        public float CameraFovMax => rules.CameraFovMax;
        public float CameraFovInitial => rules.CameraFovInitial;
        public float CameraOpticsMaxDelta => rules.CameraOpticsMaxDelta;
        public float EffectiveFov(float delta) =>
            Mathf.Clamp(CameraFovInitial + Mathf.Clamp(delta, -CameraOpticsMaxDelta, CameraOpticsMaxDelta), CameraFovMin, CameraFovMax);
        public float EffectiveDistanceMax(float delta) =>
            Mathf.Clamp(CameraDistanceMax + Mathf.Clamp(delta, -CameraOpticsMaxDelta, CameraOpticsMaxDelta), CameraDistanceMin, CameraDistanceMax);
        public float Scroll(float scale, float direction) =>
            Mathf.Clamp(scale + direction * CameraScaleStep, CameraScaleMin, CameraScaleMax);
        public float Distance(float scale) => Mathf.Lerp(CameraDistanceMax, CameraDistanceMin, scale);
        public float Distance(float scale, float maxDelta) => Mathf.Lerp(EffectiveDistanceMax(maxDelta), CameraDistanceMin, scale);
    }
}
