using UnityEngine;

using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.Events;

// Shows the held blow of the local player and the recovery of its strike, block and dodge.
public sealed class RecoveryLauncher : MonoBehaviour
{
    private RecoveryPanel _panel;
    private ChargePanel _charge;
    private ChargeReader _readCharge;
    private JumpChargeReader _readJumpCharge;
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
        _bus?.Subscribe<JumpChargeEvent>(OnJumpCharge);
        _bus?.Subscribe<BlowWaitsEvent>(OnBlowWaits);
        _panel = RecoveryPanel.Create();
        _panel.Open();
        _charge = ChargePanel.Create();
        _charge.Open();
        _readCharge = _player.TryReadCharge;
        _readJumpCharge = _player.TryReadJumpCharge;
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
        _bus?.Unsubscribe<JumpChargeEvent>(OnJumpCharge);
        _bus?.Unsubscribe<BlowWaitsEvent>(OnBlowWaits);
        _bus = null;
        if (_panel != null) _panel.Close();
        _panel = null;
        if (_charge != null) _charge.Close();
        _charge = null;
        _readCharge = null;
        _readJumpCharge = null;
        _player = null;
    }

    private void OnFight(AEntity sender, FightResultEvent e)
    {
        if (_panel != null) _panel.Begin((FightAct)e.Act, e.Ready, (FightResult)e.Result == FightResult.Recovering);
    }

    private void OnBlowWaits(AEntity sender, BlowWaitsEvent e)
    {
        if (_panel != null) _panel.Wait((FightAct)e.Act, e.Seconds);
    }

    private void OnCharge(AEntity sender, StrikeChargeEvent e)
    {
        if (_charge == null) return;
        if (e.Active) _charge.Begin(UiElement.StrikeCharge, _readCharge);
        else _charge.End(UiElement.StrikeCharge, e.Held);
    }

    private void OnJumpCharge(AEntity sender, JumpChargeEvent e)
    {
        if (_charge == null) return;
        if (e.Active) _charge.BeginJump(UiElement.JumpCharge, _readJumpCharge);
        else _charge.End(UiElement.JumpCharge, e.Held);
    }

    private void OnBodyChanged(AEntity sender, BodyChangedEvent e)
    {
        if (_panel != null) _panel.Clear();
        if (_charge != null)
        {
            _charge.End(UiElement.StrikeCharge, -1f);
            _charge.End(UiElement.JumpCharge, -1f);
        }
    }
}
