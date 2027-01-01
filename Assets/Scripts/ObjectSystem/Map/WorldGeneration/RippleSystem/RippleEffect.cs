using TheRavine.Generator;
using UnityEngine;

[RequireComponent(typeof(Renderer))]
public class RippleEffect : MonoBehaviour
{
    public const int TextureSize = 512;
    private const int TextureMask = TextureSize - 1;
    private const float FixedStep = 1f / 30f;
    private const int MaxStepsPerFrame = 2;

    [SerializeField] private ComputeShader simCompute;
    [SerializeField, Min(0.1f)] private float waveSpeedMetersPerSec = 3.2f;
    [SerializeField, Range(0.90f, 0.998f)] private float damping = 0.985f;

    private static readonly int RippleTexId = Shader.PropertyToID("RippleTex");
    private static readonly int StampsId = Shader.PropertyToID("Stamps");
    private static readonly int StampCountId = Shader.PropertyToID("StampCount");
    private static readonly int StateInId = Shader.PropertyToID("StateIn");
    private static readonly int StateOutId = Shader.PropertyToID("StateOut");
    private static readonly int ClearTargetId = Shader.PropertyToID("ClearTarget");
    private static readonly int TexSizeId = Shader.PropertyToID("TexSize");
    private static readonly int TexMaskId = Shader.PropertyToID("TexMask");
    private static readonly int CenterTexelId = Shader.PropertyToID("CenterTexel");
    private static readonly int WaveC2Id = Shader.PropertyToID("WaveC2");
    private static readonly int DampingId = Shader.PropertyToID("Damping");
    private static readonly int ClearXStartId = Shader.PropertyToID("ClearXStart");
    private static readonly int ClearXCountId = Shader.PropertyToID("ClearXCount");
    private static readonly int ClearZStartId = Shader.PropertyToID("ClearZStart");
    private static readonly int ClearZCountId = Shader.PropertyToID("ClearZCount");

    private RenderTexture _stateA;
    private RenderTexture _stateB;
    private Renderer _renderer;
    private MaterialPropertyBlock _mpb;

    private int _kernelClearAll;
    private int _kernelClearStrip;
    private int _kernelStepAndStamp;
    private int _groups;

    private static readonly Unity.Profiling.ProfilerMarker RippleStepMarker = new("Spatial.RippleStep");
    private readonly int[] _center = new int[2];
    private int _remaining;
    private float _texelSize;
    private float _accumulator;

    // The damped recurrence has complex roots of magnitude sqrt(damping).
    // Allow >11 decay constants after the last clamped impulse, including the slowest mode.
    public static int SettlingSteps(float factor) => factor >= 1f ? int.MaxValue :
        Mathf.Max(1, Mathf.CeilToInt(-24f / Mathf.Log(Mathf.Max(factor, 0.0001f))));

    public static int RemainingSteps(int remaining, bool dry, int stamps, float factor)
        => dry ? 0 : stamps > 0 ? SettlingSteps(factor) : Mathf.Max(0, remaining - 1);

    private void Sleep()
    {
        if (_remaining > 0) ClearTexture(_stateA);
        _remaining = 0;
    }
    private int _centerTx;
    private int _centerTz;
    private bool _centerInitialized;
    private MapGenerator _map;
    private Vector3 _lastFollow;
    private bool _hasFollow;

    private void Awake()
    {
        if (!RippleStampSystem.GpuAvailable || simCompute == null)
        {
            enabled = false;
            return;
        }
        _renderer = GetComponent<Renderer>();
        _mpb = new MaterialPropertyBlock();

        _kernelClearAll = simCompute.FindKernel("ClearAll");
        _kernelClearStrip = simCompute.FindKernel("ClearStrip");
        _kernelStepAndStamp = simCompute.FindKernel("StepAndStamp");
        _groups = TextureSize / 8;
    }

    private void OnEnable()
    {
        if (!RippleStampSystem.GpuAvailable || simCompute == null)
        {
            enabled = false;
            return;
        }

        _stateA = CreateStateRT("RippleStateA");
        _stateB = CreateStateRT("RippleStateB");

        simCompute.SetInts(TexSizeId, TextureSize, TextureSize);
        simCompute.SetInts(TexMaskId, TextureMask, TextureMask);

        ClearTexture(_stateA);
        ClearTexture(_stateB);

        _remaining = 0;
        _centerInitialized = false;
        _hasFollow = false;
        _accumulator = 0f;
        RippleStampSystem.Instance?.InvalidateWindow();
        ApplyRippleTexture(_stateA);
    }

    private void OnDisable()
    {
        DestroyRT(ref _stateA);
        DestroyRT(ref _stateB);
        RippleStampSystem.Instance?.InvalidateWindow();
    }

    private static void DestroyRT(ref RenderTexture rt)
    {
        if (rt == null) return;
        rt.Release();
        if (Application.isPlaying)
            Destroy(rt);
        else
            DestroyImmediate(rt);
        rt = null;
    }

    private void LateUpdate()
    {
        var stampSystem = RippleStampSystem.Instance;
        if (stampSystem == null || simCompute == null) return;

        _accumulator = Mathf.Min(_accumulator + Time.deltaTime, FixedStep * MaxStepsPerFrame);
        if (_accumulator < FixedStep) return;

        stampSystem.RecalculateMetrics(TextureSize);
        float texelSize = stampSystem.WindowSize / TextureSize;

        float courant = (waveSpeedMetersPerSec * FixedStep) / texelSize;
        float waveC2 = Mathf.Min(courant * courant, 0.45f);

        Vector3 targetPos = ResolveFollowPosition();
        int newCenterTx = Mathf.RoundToInt(targetPos.x / texelSize);
        int newCenterTz = Mathf.RoundToInt(targetPos.z / texelSize);

        bool resized = _centerInitialized && texelSize != _texelSize;
        _texelSize = texelSize;
        bool dry = (_remaining > 0 || stampSystem.HasPending) && _map != null &&
            _map.RippleAreaDry(newCenterTx * texelSize, newCenterTz * texelSize, stampSystem.WindowSize);
        if (dry || resized) Sleep();
        if (resized) _centerInitialized = false;
        UpdateWindowAndClearStrip(stampSystem, newCenterTx, newCenterTz, texelSize);
        stampSystem.EnsureWindow(_centerTx * texelSize, _centerTz * texelSize);

        if (dry || resized) stampSystem.DiscardPending();
        int pendingStamps = stampSystem.UploadStamps(out ComputeBuffer stampBuf);
        if (stampBuf == null)
        {
            _accumulator = 0f;
            return;
        }

        int steps = 0;
        while (_accumulator >= FixedStep && steps < MaxStepsPerFrame)
        {
            _accumulator -= FixedStep;
            steps++;

            int stampCount = steps == 1 ? pendingStamps : 0;

            int remaining = RemainingSteps(_remaining, dry, stampCount, damping);
            if (remaining == 0)
            {
                Sleep();
                _accumulator %= FixedStep;
                break;
            }
            _remaining = remaining;

            simCompute.SetBuffer(_kernelStepAndStamp, StampsId, stampBuf);
            simCompute.SetInt(StampCountId, stampCount);
            simCompute.SetTexture(_kernelStepAndStamp, StateInId, _stateA);
            simCompute.SetTexture(_kernelStepAndStamp, StateOutId, _stateB);
            _center[0] = _centerTx & TextureMask;
            _center[1] = _centerTz & TextureMask;
            simCompute.SetInts(CenterTexelId, _center);
            simCompute.SetFloat(WaveC2Id, waveC2);
            simCompute.SetFloat(DampingId, damping);

            using var profileRippleStep = RippleStepMarker.Auto();
            simCompute.Dispatch(_kernelStepAndStamp, _groups, _groups, 1);

            (_stateA, _stateB) = (_stateB, _stateA);
        }

        if (_remaining > 0 || steps > 1) ApplyRippleTexture(_stateA);
    }
    // The window follows the point MapGenerator uses for its window and central water block.
    // While that player is missing it keeps its last position: it never jumps to another player.
    private Vector3 ResolveFollowPosition()
    {
        if (_map == null) ServiceLocator.Services.TryGet(out _map);
        if (_map != null && _map.TryGetViewerPosition(out Vector3 viewer))
        {
            _lastFollow = viewer;
            _hasFollow = true;
            return viewer;
        }
        if (_hasFollow) return _lastFollow;
        var cam = Camera.main;
        return cam != null ? cam.transform.position : transform.position;
    }

    private void UpdateWindowAndClearStrip(RippleStampSystem stampSystem, int newTx, int newTz, float texelSize)
    {
        if (!_centerInitialized)
        {
            _centerTx = newTx;
            _centerTz = newTz;
            _centerInitialized = true;
            stampSystem.SetSnappedWindowCenter(_centerTx * texelSize, _centerTz * texelSize);
            return;
        }

        int dx = newTx - _centerTx;
        int dz = newTz - _centerTz;
        if (dx == 0 && dz == 0) return;

        if (_remaining == 0 || dx <= -TextureSize || dx >= TextureSize || dz <= -TextureSize || dz >= TextureSize)
        {
            Sleep();
        }
        else
        {
            const int half = TextureSize / 2;
            int xStart = 0, xCount = 0;
            int zStart = 0, zCount = 0;

            if (dx > 0)
            {
                xStart = (_centerTx + half) & TextureMask;
                xCount = dx;
            }
            else if (dx < 0)
            {
                xStart = (newTx - half) & TextureMask;
                xCount = -dx;
            }

            if (dz > 0)
            {
                zStart = (_centerTz + half) & TextureMask;
                zCount = dz;
            }
            else if (dz < 0)
            {
                zStart = (newTz - half) & TextureMask;
                zCount = -dz;
            }

            simCompute.SetInt(ClearXStartId, xStart);
            simCompute.SetInt(ClearXCountId, xCount);
            simCompute.SetInt(ClearZStartId, zStart);
            simCompute.SetInt(ClearZCountId, zCount);
            simCompute.SetTexture(_kernelClearStrip, ClearTargetId, _stateA);
            simCompute.Dispatch(_kernelClearStrip, _groups, (xCount + zCount + 7) / 8, 1);
        }

        _centerTx = newTx;
        _centerTz = newTz;
        stampSystem.SetSnappedWindowCenter(_centerTx * texelSize, _centerTz * texelSize);
    }

    private void ClearTexture(RenderTexture rt)
    {
        simCompute.SetTexture(_kernelClearAll, ClearTargetId, rt);
        simCompute.Dispatch(_kernelClearAll, _groups, _groups, 1);
    }

    private void ApplyRippleTexture(RenderTexture rt)
    {
        _renderer.GetPropertyBlock(_mpb);
        _mpb.SetTexture(RippleTexId, rt);
        _renderer.SetPropertyBlock(_mpb);
    }

    private static RenderTexture CreateStateRT(string rtName)
    {
        var rt = new RenderTexture(TextureSize, TextureSize, 0, RenderTextureFormat.ARGBHalf)
        {
            name = rtName,
            enableRandomWrite = true,
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear
        };
        rt.Create();
        return rt;
    }
}