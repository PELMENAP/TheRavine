using System;
using System.Collections.Generic;

public interface IReadOnlyValue<T>
{
    T CurrentValue { get; }
    T Value { get; }
    event Action<T> Changed;
}

// Shared by the model and Core. Only the owner writes or disposes the value.
public sealed class ObservableValue<T> : IReadOnlyValue<T>, IDisposable
{
    private T _value;
    private bool _disposed;
    private Action<T> _changed;

    public ObservableValue(T value = default) => _value = value;
    public T CurrentValue { get { lock (this) return _value; } }
    public T Value
    {
        get => CurrentValue;
        set
        {
            Action<T> listeners;
            lock (this)
            {
                if (_disposed || EqualityComparer<T>.Default.Equals(_value, value)) return;
                _value = value;
                listeners = _changed;
            }
            listeners?.Invoke(value);
        }
    }

    public event Action<T> Changed
    {
        add { lock (this) if (!_disposed) _changed += value; }
        remove { lock (this) _changed -= value; }
    }

    public void Dispose()
    {
        lock (this)
        {
            _disposed = true;
            _changed = null;
        }
    }
}
