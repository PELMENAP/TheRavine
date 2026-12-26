using System;
using System.Collections.Generic;
using UnityEngine;

public class ServiceContainer
{
    internal static ServiceContainer Shared { get; } = new ServiceContainer();

    // Only the locator publishes Value. Independent containers share the index, never the service.
    private static int _slotCount;
    private static class Slot<T> where T : class
    {
        public static T Value;
        public static readonly int Index = System.Threading.Interlocked.Increment(ref _slotCount) - 1;
    }

    private struct Registration
    {
        public Type Type;
        public object Service;
        public bool DisposeOnClear;
        public bool Application;
        public Action Reset;
    }

    private Registration[] _services = Array.Empty<Registration>();
    private readonly List<int> _registrationOrder = new();
    private readonly List<IDisposable> _clearBuffer = new();

    public bool Register<T>(T service, bool disposeOnClear = true, bool application = false) where T : class
    {
        if (service == null || TryGet<T>(out _)) return false;
        Store(service, disposeOnClear, application);
        return true;
    }

    public T Replace<T>(T service) where T : class
    {
        if (service == null) return null;
        bool application = TryGet<T>(out var previous) && _services[Slot<T>.Index].Application;
        Store(service, true, application);
        return previous;
    }

    private void Store<T>(T service, bool disposeOnClear, bool application) where T : class
    {
        int index = Slot<T>.Index;
        if (index >= _services.Length)
            Array.Resize(ref _services, Math.Max(index + 1, Math.Max(4, _services.Length * 2)));

        ref var entry = ref _services[index];
        if (entry.Service == null) _registrationOrder.Add(index);
        entry.Type = typeof(T);
        entry.Service = service;
        entry.DisposeOnClear = disposeOnClear;
        entry.Application = application;
        if (this == Shared)
        {
            Slot<T>.Value = service;
            entry.Reset = () => Slot<T>.Value = null;
        }
    }

    public bool Unregister<T>(T service) where T : class
    {
        if (service == null || !TryGet<T>(out var current) || !ReferenceEquals(current, service))
            return false;
        _registrationOrder.Remove(Slot<T>.Index);
        _services[Slot<T>.Index] = default;
        if (this == Shared) Slot<T>.Value = null;
        return true;
    }

    public bool TryGet<T>(out T service) where T : class
    {
        if (this == Shared)
            service = Slot<T>.Value;
        else
        {
            int index = Slot<T>.Index;
            service = index < _services.Length ? (T)_services[index].Service : null;
        }
        return service != null;
    }

    public T Get<T>() where T : class
    {
        if (TryGet<T>(out var service))
            return service;
        throw new InvalidOperationException($"Сервис {typeof(T).Name} не зарегистрирован");
    }

    public void ClearSession() => Clear(includeApplication: false);
    public void Clear() => Clear(includeApplication: true);

    private void Clear(bool includeApplication)
    {
        int kept = 0;
        for (int i = 0; i < _registrationOrder.Count; i++)
        {
            int index = _registrationOrder[i];
            ref var entry = ref _services[index];
            if (entry.Application && !includeApplication)
            {
                _registrationOrder[kept++] = index;
                continue;
            }
            if (entry.DisposeOnClear && entry.Service is IDisposable disposable && entry.Service is not UnityEngine.Object &&
                (includeApplication || !HasApplicationOwner(disposable)) && !QueuedForDisposal(disposable))
                _clearBuffer.Add(disposable);
            entry.Reset?.Invoke();
            entry = default;
        }
        _registrationOrder.RemoveRange(kept, _registrationOrder.Count - kept);

        for (int i = 0; i < _clearBuffer.Count; i++)
        {
            var service = _clearBuffer[i];
            try
            {
                service.Dispose();
            }
            catch (Exception ex)
            {
                Debug.LogError($"ServiceContainer: {service.GetType().Name}.Dispose failed: {ex}");
            }
        }
        _clearBuffer.Clear();
    }

    private bool HasApplicationOwner(object service)
    {
        foreach (var registration in _services)
            if (registration.Application && ReferenceEquals(registration.Service, service)) return true;
        return false;
    }

    private bool QueuedForDisposal(IDisposable service)
    {
        for (int i = 0; i < _clearBuffer.Count; i++)
            if (ReferenceEquals(_clearBuffer[i], service)) return true;
        return false;
    }

    public List<string> GetRegisteredServices()
    {
        List<string> services = new List<string>();
        foreach (int index in _registrationOrder)
        {
            ref var entry = ref _services[index];
            services.Add($"  • {entry.Type.Name} -> {entry.Service.GetType().Name}");
        }
        return services;
    }
}