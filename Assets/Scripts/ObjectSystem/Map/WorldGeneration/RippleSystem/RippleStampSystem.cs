using System;
using TheRavine.Generator;
using UnityEngine;

public readonly struct SplashEvent
{
    public readonly Vector3 Position;
    public readonly float Radius;
    public readonly float Energy;

    public SplashEvent(Vector3 position, float radius, float energy)
    {
        Position = position;
        Radius = radius;
        Energy = energy;
    }
}

// GPU layout of one stamp, read by the ripple compute shader: 16 bytes.
public struct RippleStampData
{
    public Vector2 center;
    public float invRadius;
    public float strength;
}

// Splashes wait here between FixedUpdate and the next 30 Hz ripple step. A stamp keeps its world position because the
// uploaded centre is only the wrapped coordinate: the same wrapped value belongs to every window shifted by a whole
// window size. The window can move before the step runs, so each stamp is validated against the window at drain time.
public sealed class RippleStampQueue
{
    private struct Pending
    {
        public Vector2 World;
        public RippleStampData Data;
    }

    private readonly Pending[] _items;
    private int _count;

    public RippleStampQueue(int capacity) => _items = new Pending[capacity];

    public int Count => _count;

    public void Clear() => _count = 0;

    // A full queue replaces its weakest entry only for a stronger stamp.
    public void Add(Vector2 world, in RippleStampData data)
    {
        if (_count < _items.Length)
        {
            _items[_count++] = new Pending { World = world, Data = data };
            return;
        }

        int weakest = 0;
        float weakestAbs = Mathf.Abs(_items[0].Data.strength);
        for (int i = 1; i < _count; i++)
        {
            float a = Mathf.Abs(_items[i].Data.strength);
            if (a < weakestAbs)
            {
                weakestAbs = a;
                weakest = i;
            }
        }

        if (Mathf.Abs(data.strength) > weakestAbs)
            _items[weakest] = new Pending { World = world, Data = data };
    }

    // Copies the stamps that lie inside the window into the destination and empties the queue. Returns how many were copied.
    public int Drain(Vector2 windowCenter, float halfLimit, RippleStampData[] destination)
    {
        int written = 0;
        for (int i = 0; i < _count && written < destination.Length; i++)
            if (InWindow(_items[i].World, windowCenter, halfLimit))
                destination[written++] = _items[i].Data;
        _count = 0;
        return written;
    }

    public static bool InWindow(Vector2 world, Vector2 center, float halfLimit) =>
        Mathf.Abs(world.x - center.x) <= halfLimit && Mathf.Abs(world.y - center.y) <= halfLimit;

    // Wrapped window coordinate in [0, 1): the texture repeats every window size, negative world coordinates included.
    public static Vector2 WrapUv(float worldX, float worldZ, float invSize)
    {
        float u = worldX * invSize;
        float v = worldZ * invSize;
        return new Vector2(u - Mathf.Floor(u), v - Mathf.Floor(v));
    }
}

public class RippleStampSystem : MonoBehaviour
{
    public static RippleStampSystem Instance { get; private set; }
    public static event Action<SplashEvent> OnSplash;

    private const int MaxStamps = 128;
    private const float MinRadiusTexels = 3f;

    [SerializeField, Min(16f)] private float windowSize = 96f;

    private static readonly int RippleWindowId = Shader.PropertyToID("RippleWindow");

    private ComputeBuffer _stampBuffer;
    private readonly RippleStampData[] _stampArray = new RippleStampData[MaxStamps];
    private readonly RippleStampQueue _pending = new(MaxStamps);

    private Vector2 _windowCenter;
    private bool _hasWindow;
    private float _windowHalfLimit;
    private float _waterSizeInv;
    private float _minRadiusMeters;

    public float WindowSize => windowSize;
    public float WaterSizeInv => _waterSizeInv;

    private void Awake()
    {
        Instance = this;
        RecalculateMetrics(RippleEffect.TextureSize);
    }

    private void OnEnable()
    {
        _stampBuffer ??= new ComputeBuffer(MaxStamps, 16);
    }

    private void OnDisable()
    {
        _stampBuffer?.Release();
        _stampBuffer = null;
        InvalidateWindow();
    }

    // The window and every queued stamp belong to a texture that no longer exists or is about to be reset.
    public void InvalidateWindow()
    {
        _hasWindow = false;
        _pending.Clear();
    }

    public void RecalculateMetrics(int textureSize)
    {
        windowSize = Mathf.Clamp(windowSize, 16f, MapGenerator.RippleWindowLimit);
        _waterSizeInv = 1f / windowSize;
        float texelSize = windowSize / textureSize;
        _minRadiusMeters = texelSize * MinRadiusTexels;
        _windowHalfLimit = windowSize * 0.5f - 8f * texelSize;
    }

    public void SetSnappedWindowCenter(float snappedWorldX, float snappedWorldZ)
    {
        _windowCenter = new Vector2(snappedWorldX, snappedWorldZ);
        _hasWindow = true;
        Shader.SetGlobalVector(
            RippleWindowId,
            new Vector4(snappedWorldX * _waterSizeInv, snappedWorldZ * _waterSizeInv, _waterSizeInv, 0f));
    }

    [Obsolete("Window center is managed by RippleEffect via SetSnappedWindowCenter.")]
    public void SetWaterPosition(float waterX, float waterZ) { }

    public void Stamp(Vector3 worldPos, float radius, float strength)
    {
        if (Mathf.Abs(strength) < 1e-4f) return;

        OnSplash?.Invoke(new SplashEvent(worldPos, radius, Mathf.Abs(strength)));

        if (!_hasWindow) return;
        var world = new Vector2(worldPos.x, worldPos.z);
        if (!RippleStampQueue.InWindow(world, _windowCenter, _windowHalfLimit)) return;

        float safeRadius = Mathf.Max(radius, _minRadiusMeters);
        var data = new RippleStampData
        {
            center = RippleStampQueue.WrapUv(worldPos.x, worldPos.z, _waterSizeInv),
            invRadius = windowSize / safeRadius,
            strength = strength
        };
        _pending.Add(world, in data);
    }

    // Called after the window was shifted for this step: stamps queued for the old window and now outside it are dropped.
    public int UploadStamps(out ComputeBuffer buffer)
    {
        buffer = _stampBuffer;
        if (buffer == null) return 0;

        int count = _pending.Drain(_windowCenter, _windowHalfLimit, _stampArray);
        if (count > 0)
            buffer.SetData(_stampArray, 0, 0, count);

        return count;
    }
}
