using UnityEngine;

using TheRavine.Base;
using TheRavine.EntityControl;

public sealed class ColonyNeedsLauncher : MonoBehaviour
{
    [SerializeField] private ColonyNeedsSettings settings = ColonyNeedsSettings.Default;

    private ColonyNeedsPanel _panel;
    private PlayerEntity _player;

    public static void Ensure()
    {
        if (FindAnyObjectByType<ColonyNeedsLauncher>() != null) return;

        var root = new GameObject("ColonyNeedsLauncher");
        DontDestroyOnLoad(root);
        root.AddComponent<ColonyNeedsLauncher>();
    }

    private void Awake()
    {
        ServiceLocator.Players.PlayerRegistered += OnPlayerRegistered;
        ServiceLocator.Players.PlayerUnregistered += OnPlayerUnregistered;

        var players = ServiceLocator.Players.GetAllPlayers();
        for (int i = 0; i < players.Count; i++) OnPlayerRegistered(players[i]);
    }

    private void OnDestroy()
    {
        Unbind();
        ServiceLocator.Players.PlayerRegistered -= OnPlayerRegistered;
        ServiceLocator.Players.PlayerUnregistered -= OnPlayerUnregistered;
    }

    private void OnPlayerRegistered(AEntity registered)
    {
        if (_player != null || registered is not PlayerEntity player || player.IsDisposed) return;
        if (!WorldAuthority.TryGetLocalClientId(out ulong localId) || player.GetEntityComponent<MainComponent>()?.GetClientID() != localId) return;

        _player = player;
        _panel = ColonyNeedsPanel.Create();
        _panel.Open(_player, in settings);
    }

    private void OnPlayerUnregistered(AEntity unregistered)
    {
        if (ReferenceEquals(_player, unregistered)) Unbind();
    }

    private void Unbind()
    {
        if (_panel != null) _panel.Close();
        _panel = null;
        _player = null;
    }
}
