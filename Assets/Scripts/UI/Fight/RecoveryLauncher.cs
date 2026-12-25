using UnityEngine;

using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.Events;

// Shows the recovery of the strike, the block and the dodge of the local player.
public sealed class RecoveryLauncher : MonoBehaviour
{
    private RecoveryPanel _panel;
    private PlayerEntity _player;
    private EventBus _bus;

    public static void Ensure()
    {
        if (FindAnyObjectByType<RecoveryLauncher>() != null) return;

        var root = new GameObject("RecoveryLauncher");
        DontDestroyOnLoad(root);
        root.AddComponent<RecoveryLauncher>();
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
        _bus = player.GetEntityComponent<EventBusComponent>()?.EventBus;
        _bus?.Subscribe<FightResultEvent>(OnFight);
        _bus?.Subscribe<BodyChangedEvent>(OnBodyChanged);
        _panel = RecoveryPanel.Create();
        _panel.Open();
    }

    private void OnPlayerUnregistered(AEntity unregistered)
    {
        if (ReferenceEquals(_player, unregistered)) Unbind();
    }

    private void Unbind()
    {
        _bus?.Unsubscribe<FightResultEvent>(OnFight);
        _bus?.Unsubscribe<BodyChangedEvent>(OnBodyChanged);
        _bus = null;
        if (_panel != null) _panel.Close();
        _panel = null;
        _player = null;
    }

    private void OnFight(AEntity sender, FightResultEvent e)
    {
        if (_panel != null) _panel.Begin((FightAct)e.Act, e.Ready, (FightResult)e.Result == FightResult.Recovering);
    }

    private void OnBodyChanged(AEntity sender, BodyChangedEvent e)
    {
        if (_panel != null) _panel.Clear();
    }
}
