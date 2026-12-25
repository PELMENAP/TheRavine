using UnityEngine;

using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.Events;

// Shows the held blow of the local player and the recovery of its strike, block and dodge.
public sealed class RecoveryLauncher : MonoBehaviour
{
    private RecoveryPanel _panel;
    private ChargePanel _charge;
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
        _bus?.Subscribe<StrikeChargeEvent>(OnCharge);
        _panel = RecoveryPanel.Create();
        _panel.Open();
        _charge = ChargePanel.Create();
        _charge.Open(_player);
    }

    private void OnPlayerUnregistered(AEntity unregistered)
    {
        if (ReferenceEquals(_player, unregistered)) Unbind();
    }

    private void Unbind()
    {
        _bus?.Unsubscribe<FightResultEvent>(OnFight);
        _bus?.Unsubscribe<BodyChangedEvent>(OnBodyChanged);
        _bus?.Unsubscribe<StrikeChargeEvent>(OnCharge);
        _bus = null;
        if (_panel != null) _panel.Close();
        _panel = null;
        if (_charge != null) _charge.Close();
        _charge = null;
        _player = null;
    }

    private void OnFight(AEntity sender, FightResultEvent e)
    {
        if (_panel != null) _panel.Begin((FightAct)e.Act, e.Ready, (FightResult)e.Result == FightResult.Recovering);
    }

    private void OnCharge(AEntity sender, StrikeChargeEvent e)
    {
        if (_charge == null) return;
        if (e.Active) _charge.Begin();
        else _charge.End(e.Held);
    }

    private void OnBodyChanged(AEntity sender, BodyChangedEvent e)
    {
        if (_panel != null) _panel.Clear();
    }
}
