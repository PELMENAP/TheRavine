using UnityEngine;

using TheRavine.Base;
using TheRavine.EntityControl;

// Block and dodge of a touch player; the tap and the double tap strike by themselves.
public sealed class FightButtonsLauncher : MonoBehaviour
{
    private const float CheckInterval = 0.5f;
    private static readonly Vector2 Anchor = new(1f, 0.5f);
    private static readonly Vector2 ButtonSize = new(88f, 48f);
    private static readonly Vector2 GuardOffset = new(-16f, 32f);
    private static readonly Vector2 DodgeOffset = new(-16f, -24f);

    public static event System.Action PauseRequested;
    public static event System.Action InventoryRequested;
    private UiLayer _buttons;
    private float _nextCheck;

    public static void Ensure()
    {
        if (FindAnyObjectByType<FightButtonsLauncher>() != null) return;

        var root = new GameObject("FightButtonsLauncher");
        DontDestroyOnLoad(root);
        root.AddComponent<FightButtonsLauncher>();
    }

    private void Update()
    {
        if (Time.unscaledTime < _nextCheck) return;
        _nextCheck = Time.unscaledTime + CheckInterval;
        bool wanted = TouchButton.IsTouchControl() && TouchButton.Gameplay() && !WindowPanel.AnyOpen && TryGetLocal(out PlayerEntity player)
            && player.ControlMode == PlayerControlMode.Active;
        if (wanted && _buttons == null) Build();
        if (_buttons != null) UiKit.Show(_buttons.Root, wanted);
    }

    private void OnDestroy() => _buttons?.Dispose();

    private void Build()
    {
        _buttons = TouchButton.NewLayer(transform);
        TouchButton.Add(_buttons, "hints.pause", new Vector2(0, 1), new Vector2(16, -16), ButtonSize, () => PauseRequested?.Invoke());
        TouchButton.Add(_buttons, "hints.bag", new Vector2(0, 1), new Vector2(16, -72), ButtonSize, () => InventoryRequested?.Invoke());
        TouchButton.Add(_buttons, "fight.block", Anchor, GuardOffset, ButtonSize, () => Fight(FightAct.Guard));
        TouchButton.Add(_buttons, "fight.dodge", Anchor, DodgeOffset, ButtonSize, () => Fight(FightAct.Dodge));
    }

    private static void Fight(FightAct act)
    {
        if (TryGetLocal(out PlayerEntity player)) player.RequestFight(act);
    }

    private static bool TryGetLocal(out PlayerEntity local)
    {
        local = null;
        if (!WorldAuthority.TryGetLocalClientId(out ulong localId)) return false;
        var players = ServiceLocator.Players.GetAllPlayers();
        for (int i = 0; i < players.Count; i++)
        {
            if (players[i] is not PlayerEntity player || player.IsDisposed || player.ClientId != localId) continue;
            local = player;
            return true;
        }
        return false;
    }
}
