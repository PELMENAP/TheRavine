using System;
using System.Collections.Generic;
using UnityEngine;

public class ServiceContainer
{
    private readonly Dictionary<Type, (object Service, bool DisposeOnClear)> _services = new();
    private readonly List<IDisposable> _clearBuffer = new();

    public bool Register<T>(T service, bool disposeOnClear = true) where T : class
    {
        if (service == null || _services.ContainsKey(typeof(T)))
            return false;
        _services[typeof(T)] = (service, disposeOnClear);
        return true;
    }

    public T Replace<T>(T service) where T : class
    {
        if (service == null) return null;
        _services.TryGetValue(typeof(T), out var previous);
        _services[typeof(T)] = (service, true);
        return previous.Service as T;
    }

    public bool Unregister<T>(T service) where T : class
    {
        if (service == null || !_services.TryGetValue(typeof(T), out var current) || !ReferenceEquals(current.Service, service))
            return false;
        return _services.Remove(typeof(T));
    }

    public bool TryGet<T>(out T service) where T : class
    {
        if (_services.TryGetValue(typeof(T), out var s) && s.Service is T casted)
        {
            service = casted;
            return true;
        }
        service = null;
        return false;
    }

    public T Get<T>() where T : class
    {
        if (TryGet<T>(out var service))
            return service;
        throw new InvalidOperationException($"Сервис {typeof(T).Name} не зарегистрирован");
    }

    public void Clear()
    {
        _clearBuffer.Clear();
        foreach (var entry in _services.Values)
            if (entry.DisposeOnClear && entry.Service is IDisposable disposable && entry.Service is not UnityEngine.Object)
                _clearBuffer.Add(disposable);
        _services.Clear();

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
    public List<string> GetRegisteredServices()
    {
        List<string> services = new List<string>();
        foreach (var kvp in _services)
        {
            services.Add($"  • {kvp.Key.Name} -> {kvp.Value.Service?.GetType().Name ?? "null"}");
        }
        return services;
    }
}