using System.Collections.Generic;
using UnityEngine.InputSystem;
using R3;
using System;

public class ActionMapController : IDisposable
{
    private readonly InputActionAsset _actionAsset;
    private readonly Dictionary<string, InputActionMap> _actionMaps;
    private readonly ReactiveProperty<string> _currentMapName;
    
    public ReadOnlyReactiveProperty<string> CurrentMapName { get; }
    public InputActionMap CurrentMap => _actionMaps.GetValueOrDefault(_currentMapName.Value);
    public IReadOnlyDictionary<string, InputActionMap> AvailableMaps => _actionMaps;

    private const string gamePlay = "Gameplay", inventory = "Inventory", pause = "Pause";
    
    private RavineLogger logger;

    public ActionMapController(InputActionAsset actionAsset, RavineLogger logger)
    {
        this.logger = logger;
        _actionAsset = actionAsset;
        _actionMaps = new Dictionary<string, InputActionMap>();
        foreach (var map in _actionAsset.actionMaps)
            _actionMaps[map.name] = map;
        _currentMapName = new ReactiveProperty<string>(string.Empty);
        CurrentMapName = _currentMapName.ToReadOnlyReactiveProperty();
    }

    public void SwitchToInventory() => SwitchTo(inventory);
    public void SwitchToGameplay() => SwitchTo(gamePlay);
    public void SwitchToPause() => SwitchTo(pause);

    public void EnableUI()
    {
        if (!_actionMaps.TryGetValue("UI", out var targetMap))
        {
            logger.LogWarning($"UI not found in asset");
            return;
        }

        targetMap.Enable();
    }

    public void DisableUI()
    {
        if (!_actionMaps.TryGetValue("UI", out var targetMap))
        {
            logger.LogWarning($"UI not found in asset");
            return;
        }

        targetMap.Disable();
    }

    public bool SwitchTo(string mapName)
    {
        if (!_actionMaps.TryGetValue(mapName, out var targetMap))
        {
            logger.LogWarning($"ActionMap '{mapName}' not found in asset");
            return false;
        }

        CurrentMap?.Disable();
        targetMap.Enable();
        _currentMapName.Value = mapName;

        return true;
    }

    public void DisableAll()
    {
        foreach (var map in _actionMaps.Values)
        {
            map.Disable();
        }
        _currentMapName.Value = string.Empty;
    }

    public bool IsActive(string mapName) => _currentMapName.Value == mapName;
    public bool IsGameplayActive => _currentMapName.Value == gamePlay;

    public bool IsGamePlayActive() => _currentMapName.Value == gamePlay;

    public InputAction GetAction(string actionName)
    {
        return CurrentMap?.FindAction(actionName);
    }

    public InputAction GetActionFrom(string mapName, string actionName)
    {
        return _actionMaps.TryGetValue(mapName, out var map) 
            ? map.FindAction(actionName) 
            : null;
    }

    public Observable<string> OnMapChanged() => _currentMapName.Where(name => !string.IsNullOrEmpty(name));

    public void Dispose()
    {
        DisableAll();
        _currentMapName?.Dispose();
    }
}