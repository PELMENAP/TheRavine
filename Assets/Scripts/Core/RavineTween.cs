using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

// Numeric values match LitMotion.Ease so serialized fields (e.g. Menu.unity) stay intact.
public enum TweenEase
{
    Linear = 0,
    InQuad = 4,
    OutQuad = 5,
    InOutQuad = 6,
    OutCubic = 8,
    OutBack = 26,
}

public readonly struct TweenHandle
{
    internal readonly int Index;
    internal readonly int Version;

    internal TweenHandle(int index, int version)
    {
        Index = index;
        Version = version;
    }

    public bool IsActive() => RavineTween.IsActive(this);
    public void TryCancel() => RavineTween.TryCancel(this);
    public UniTask ToUniTask(CancellationToken cancellationToken = default) => RavineTween.ToUniTask(this, cancellationToken);
}

public struct TweenBuilder
{
    private readonly float _from;
    private readonly float _to;
    private readonly float _duration;
    private TweenEase _ease;
    private bool _ignoreTimeScale;
    private bool _immediateBind;
    private Action _onComplete;
    private GameObject _owner;
    private bool _hasOwner;

    internal TweenBuilder(float from, float to, float duration)
    {
        _from = from;
        _to = to;
        _duration = duration;
        _ease = TweenEase.Linear;
        _ignoreTimeScale = false;
        _immediateBind = false;
        _onComplete = null;
        _owner = null;
        _hasOwner = false;
    }

    public TweenBuilder WithEase(TweenEase ease)
    {
        _ease = ease;
        return this;
    }

    public TweenBuilder IgnoreTimeScale()
    {
        _ignoreTimeScale = true;
        return this;
    }

    public TweenBuilder WithImmediateBind()
    {
        _immediateBind = true;
        return this;
    }

    public TweenBuilder WithOnComplete(Action onComplete)
    {
        _onComplete = onComplete;
        return this;
    }

    public TweenBuilder WithOwner(GameObject owner)
    {
        _owner = owner;
        _hasOwner = true;
        return this;
    }

    public TweenHandle Bind<TState>(TState state, Action<float, TState> setter) where TState : class
    {
        return RavineTween.Start(
            _from, _to, _duration, _ease, _ignoreTimeScale, _immediateBind,
            _onComplete, _owner, _hasOwner, state, setter);
    }
}

public static class RavineTween
{
    private const int InitialCapacity = 64;

    private struct Slot
    {
        public int Version;
        public int ActivePos;
        public bool InUse;
        public float From;
        public float To;
        public float Duration;
        public float Elapsed;
        public TweenEase Ease;
        public bool IgnoreTimeScale;
        public bool HasOwner;
        public GameObject Owner;
        public object State;
        public Delegate Callback;
        public Action<float, object, Delegate> Apply;
        public Action OnComplete;
        public bool HasCancelToken;
        public CancellationToken CancelToken;
        public UniTaskCompletionSource Completion;
    }

    private static class Trampoline<TState> where TState : class
    {
        public static readonly Action<float, object, Delegate> Invoke =
            static (value, state, callback) => ((Action<float, TState>)callback)(value, (TState)state);
    }

    private sealed class RavineTweenRunner : MonoBehaviour
    {
        private void Update()
        {
            if (_activeCount == 0) return;
            Tick(Time.deltaTime, Time.unscaledDeltaTime);
        }

        private void OnDestroy()
        {
            if (_runner == this) _runner = null;
        }
    }

    private static Slot[] _slots;
    private static int[] _free;
    private static int[] _active;
    private static int _freeCount;
    private static int _activeCount;
    private static bool _ticking;
    private static bool _needsCompact;
    private static RavineTweenRunner _runner;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        _slots = null;
        _free = null;
        _active = null;
        _freeCount = 0;
        _activeCount = 0;
        _ticking = false;
        _needsCompact = false;
        _runner = null;
    }

    public static TweenBuilder Create(float from, float to, float duration) => new(from, to, duration);

    internal static TweenHandle Start<TState>(
        float from,
        float to,
        float duration,
        TweenEase ease,
        bool ignoreTimeScale,
        bool immediateBind,
        Action onComplete,
        GameObject owner,
        bool hasOwner,
        TState state,
        Action<float, TState> setter) where TState : class
    {
        if (setter == null) return default;
        if (hasOwner && owner == null) return default;

        if (duration <= 0f)
        {
            setter(to, state);
            onComplete?.Invoke();
            return default;
        }

        if (immediateBind)
        {
            setter(Mathf.LerpUnclamped(from, to, Evaluate(ease, 0f)), state);
            if (hasOwner && owner == null) return default;
        }

        if (!Application.isPlaying) return default;
        EnsureRunner();
        EnsureCapacity();

        int idx = _free[--_freeCount];
        ref Slot s = ref _slots[idx];
        int ver = s.Version == 0 ? 1 : s.Version;
        s.Version = ver;
        s.InUse = true;
        s.ActivePos = _activeCount;
        s.From = from;
        s.To = to;
        s.Duration = duration;
        s.Elapsed = 0f;
        s.Ease = ease;
        s.IgnoreTimeScale = ignoreTimeScale;
        s.HasOwner = hasOwner;
        s.Owner = owner;
        s.State = state;
        s.Callback = setter;
        s.Apply = Trampoline<TState>.Invoke;
        s.OnComplete = onComplete;
        s.HasCancelToken = false;
        s.CancelToken = default;
        s.Completion = null;

        _active[_activeCount++] = idx;
        return new TweenHandle(idx, ver);
    }

    internal static bool IsActive(TweenHandle handle)
    {
        if (_slots == null || handle.Version == 0 || (uint)handle.Index >= (uint)_slots.Length) return false;
        ref Slot s = ref _slots[handle.Index];
        return s.InUse && s.Version == handle.Version;
    }

    internal static void TryCancel(TweenHandle handle)
    {
        if (!IsActive(handle)) return;
        ref Slot s = ref _slots[handle.Index];
        UniTaskCompletionSource tcs = s.Completion;
        CancellationToken ct = s.CancelToken;
        ReleaseSlot(handle.Index);
        tcs?.TrySetCanceled(ct);
    }

    internal static UniTask ToUniTask(TweenHandle handle, CancellationToken ct)
    {
        if (!IsActive(handle)) return UniTask.CompletedTask;
        if (ct.IsCancellationRequested)
        {
            TryCancel(handle);
            return UniTask.FromCanceled(ct);
        }

        ref Slot s = ref _slots[handle.Index];
        if (s.Completion == null)
            s.Completion = new UniTaskCompletionSource();
        s.HasCancelToken = ct.CanBeCanceled;
        s.CancelToken = ct;
        return s.Completion.Task;
    }

    private static void Tick(float dt, float unscaledDt)
    {
        _ticking = true;
        int count = _activeCount;
        try
        {
            for (int i = 0; i < count; i++)
            {
                int idx = _active[i];
                ref Slot s = ref _slots[idx];
                if (!s.InUse) continue;

                if ((s.HasOwner && s.Owner == null) || (s.HasCancelToken && s.CancelToken.IsCancellationRequested))
                {
                    UniTaskCompletionSource canceledTcs = s.Completion;
                    CancellationToken ct = s.CancelToken;
                    ReleaseSlot(idx);
                    canceledTcs?.TrySetCanceled(ct);
                    continue;
                }

                float elapsed = s.Elapsed + (s.IgnoreTimeScale ? unscaledDt : dt);
                s.Elapsed = elapsed;
                float rawT = Mathf.Clamp01(elapsed / s.Duration);
                float value = Mathf.LerpUnclamped(s.From, s.To, Evaluate(s.Ease, rawT));

                int ver = s.Version;
                Action<float, object, Delegate> apply = s.Apply;
                object state = s.State;
                Delegate callback = s.Callback;
                apply(value, state, callback);

                if (rawT < 1f) continue;

                // Re-read slot in case apply cancelled or restarted.
                ref Slot after = ref _slots[idx];
                if (!after.InUse || after.Version != ver) continue;

                Action onComplete = after.OnComplete;
                UniTaskCompletionSource doneTcs = after.Completion;
                ReleaseSlot(idx);
                onComplete?.Invoke();
                doneTcs?.TrySetResult();
            }
        }
        finally
        {
            _ticking = false;
            if (_needsCompact) Compact();
        }
    }

    private static void ReleaseSlot(int idx)
    {
        ref Slot s = ref _slots[idx];
        s.InUse = false;
        int nextVer = s.Version + 1;
        s.Version = nextVer == 0 ? 1 : nextVer;
        s.Owner = null;
        s.HasOwner = false;
        s.State = null;
        s.Callback = null;
        s.Apply = null;
        s.OnComplete = null;
        s.HasCancelToken = false;
        s.CancelToken = default;
        s.Completion = null;

        if (_ticking)
        {
            _needsCompact = true;
            return;
        }

        int pos = s.ActivePos;
        int lastIdx = _active[--_activeCount];
        if (pos < _activeCount)
        {
            _active[pos] = lastIdx;
            _slots[lastIdx].ActivePos = pos;
        }
        _free[_freeCount++] = idx;
    }

    private static void Compact()
    {
        _needsCompact = false;
        int write = 0;
        for (int read = 0; read < _activeCount; read++)
        {
            int idx = _active[read];
            if (_slots[idx].InUse)
            {
                _active[write] = idx;
                _slots[idx].ActivePos = write;
                write++;
            }
            else
            {
                _free[_freeCount++] = idx;
            }
        }
        _activeCount = write;
    }

    private static void EnsureCapacity()
    {
        if (_slots == null)
        {
            _slots = new Slot[InitialCapacity];
            _free = new int[InitialCapacity];
            _active = new int[InitialCapacity];
            for (int i = 0; i < InitialCapacity; i++)
                _free[_freeCount++] = InitialCapacity - 1 - i;
            return;
        }

        if (_freeCount > 0) return;

        int oldLen = _slots.Length;
        int newLen = oldLen * 2;
        Array.Resize(ref _slots, newLen);
        Array.Resize(ref _free, newLen);
        Array.Resize(ref _active, newLen);
        for (int i = oldLen; i < newLen; i++)
            _free[_freeCount++] = newLen - 1 - (i - oldLen);
    }

    private static void EnsureRunner()
    {
        if (_runner != null) return;
        var go = new GameObject("RavineTweenRunner") { hideFlags = HideFlags.HideAndDontSave };
        UnityEngine.Object.DontDestroyOnLoad(go);
        _runner = go.AddComponent<RavineTweenRunner>();
    }

    private static float Evaluate(TweenEase ease, float t)
    {
        switch (ease)
        {
            case TweenEase.InQuad:
                return t * t;
            case TweenEase.OutQuad:
                return t * (2f - t);
            case TweenEase.InOutQuad:
                if (t < 0.5f) return 2f * t * t;
                float u = -2f * t + 2f;
                return 1f - u * u * 0.5f;
            case TweenEase.OutCubic:
            {
                float c = 1f - t;
                return 1f - c * c * c;
            }
            case TweenEase.OutBack:
            {
                const float c1 = 1.70158f;
                const float c3 = c1 + 1f;
                float b = t - 1f;
                return 1f + c3 * b * b * b + c1 * b * b;
            }
            default:
                return t;
        }
    }
}
