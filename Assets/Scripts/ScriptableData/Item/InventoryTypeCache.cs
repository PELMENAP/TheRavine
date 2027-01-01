using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Assemblies;

public static class InventoryTypeCache
{
    private static Dictionary<string, System.Type> _typeCache;
    private static bool _isInitialized;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    public static void Initialize()
    {
        if (_isInitialized) return;

        _typeCache = new Dictionary<string, System.Type>();
        
        var itemType = typeof(IInventoryItem);
        var assemblies = CurrentAssemblies.GetLoadedAssemblies();
        
        foreach (var assembly in assemblies)
        {
            foreach (var type in assembly.GetTypes())
            {
                if (itemType.IsAssignableFrom(type) && !type.IsAbstract && !type.IsInterface)
                    _typeCache[type.Name] = type;
            }
        }
        
        _isInitialized = true;
    }

    public static System.Type GetType(string typeName)
    {
        if (!_isInitialized) Initialize();
        
        return _typeCache.TryGetValue(typeName, out var type) ? type : null;
    }

    public static System.Type Resolve(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        return GetType(id) ?? typeof(TheRavine.Inventory.DefaultItem);
    }
}