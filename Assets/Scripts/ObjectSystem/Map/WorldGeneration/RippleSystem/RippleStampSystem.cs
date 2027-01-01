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

// The uploaded centre is only the wrapped coordinate; each stamp is validated against the window at drain time,
// because the window can move before the step runs.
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

// Valid: stamps may be queued only while the GPU side exists and a window is published to it.
// A restart or replacement leaves Valid false until the next ripple step calls Ensure.
public sealed class RippleWindowState
{
    public Vector2 Center { get; private set; }
    public float HalfLimit;
    public bool Valid { get; private set; }

    public void Invalidate() => Valid = false;

    public void Publish(Vector2 center, bool bufferAlive)
    {
        Center = center;
        Valid = bufferAlive;
    }

    public bool Ensure(Vector2 center, bool bufferAlive)
    {
        if (Valid || !bufferAlive) return false;
        Center = center;
        Valid = true;
        return true;
    }

    public bool Accepts(Vector2 world) => Valid && RippleStampQueue.InWindow(world, Center, HalfLimit);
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

    private readonly RippleWindowState _window = new();
    private float _waterSizeInv;
    private float _minRadiusMeters;

    public float WindowSize => windowSize;
    public float WaterSizeInv => _waterSizeInv;

    private void Awake()
    {
        Instance = this;
        RecalculateMetrics(RippleEffect.TextureSize);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public static bool GpuAvailable => TheRavine.Base.GraphicsDeviceAvailability.CanCompute;

    private void OnEnable()
    {
        if (GpuAvailable) _stampBuffer ??= new ComputeBuffer(MaxStamps, 16);
    }

    private void OnDisable()
    {
        _stampBuffer?.Release();
        _stampBuffer = null;
        InvalidateWindow();
    }

    public void InvalidateWindow()
    {
        _window.Invalidate();
        _pending.Clear();
    }

    public void RecalculateMetrics(int textureSize)
    {
        windowSize = Mathf.Clamp(windowSize, 16f, MapGenerator.RippleWindowLimit);
        _waterSizeInv = 1f / windowSize;
        float texelSize = windowSize / textureSize;
        _minRadiusMeters = texelSize * MinRadiusTexels;
        _window.HalfLimit = windowSize * 0.5f - 8f * texelSize;
    }

    // The shader reads the window whatever the stamp buffer does, so the vector is published on every shift.
    public void SetSnappedWindowCenter(float snappedWorldX, float snappedWorldZ)
    {
        _window.Publish(new Vector2(snappedWorldX, snappedWorldZ), _stampBuffer != null);
        PublishWindowVector(snappedWorldX, snappedWorldZ);
    }

    public void EnsureWindow(float snappedWorldX, float snappedWorldZ)
    {
        if (_window.Ensure(new Vector2(snappedWorldX, snappedWorldZ), _stampBuffer != null))
            PublishWindowVector(snappedWorldX, snappedWorldZ);
    }

    private void PublishWindowVector(float snappedWorldX, float snappedWorldZ) =>
        Shader.SetGlobalVector(
            RippleWindowId,
            new Vector4(snappedWorldX * _waterSizeInv, snappedWorldZ * _waterSizeInv, _waterSizeInv, 0f));

    [Obsolete("Window center is managed by RippleEffect via SetSnappedWindowCenter.")]
    public void SetWaterPosition(float waterX, float waterZ) { }

    public void Stamp(Vector3 worldPos, float radius, float strength)
        => Stamp(worldPos, radius, strength, emitAudio: true);

    public void Stamp(Vector3 worldPos, float radius, float strength, bool emitAudio)
    {
        if (Mathf.Abs(strength) < 1e-4f) return;

        if (emitAudio)
            OnSplash?.Invoke(new SplashEvent(worldPos, radius, Mathf.Abs(strength)));

        var world = new Vector2(worldPos.x, worldPos.z);
        if (!_window.Accepts(world)) return;

        float safeRadius = Mathf.Max(radius, _minRadiusMeters);
        var data = new RippleStampData
        {
            center = RippleStampQueue.WrapUv(worldPos.x, worldPos.z, _waterSizeInv),
            invRadius = windowSize / safeRadius,
            strength = strength
        };
        _pending.Add(world, in data);
    }

    public bool HasPending => _pending.Count != 0;
    public void DiscardPending() => _pending.Clear();

    public int UploadStamps(out ComputeBuffer buffer)
    {
        buffer = _stampBuffer;
        if (buffer == null) return 0;

        int count = _pending.Drain(_window.Center, _window.HalfLimit, _stampArray);
        if (count > 0)
            buffer.SetData(_stampArray, 0, 0, count);

        return count;
    }
}
