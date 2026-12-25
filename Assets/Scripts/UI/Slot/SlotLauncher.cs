using UnityEngine;
using UnityEngine.InputSystem;

using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.Inventory;

// The key of the slot machine window. It opens beside a machine and says so elsewhere; nothing runs here until the key is pressed.
public sealed class SlotLauncher : MonoBehaviour
{
    private const string KeyBinding = "<Keyboard>/u";
    private const float MessageSeconds = 2f;

    private InputAction _key;
    private HudMessage _message;

    public static void Ensure()
    {
        if (FindAnyObjectByType<SlotLauncher>() != null) return;

        var root = new GameObject("SlotLauncher");
        DontDestroyOnLoad(root);
        root.AddComponent<SlotLauncher>();
    }

    private void Awake()
    {
        _key = new InputAction("SlotMachine", InputActionType.Button, KeyBinding);
        _key.performed += OnKey;
        _key.Enable();
        ServiceLocator.Players.PlayerUnregistered += OnPlayerUnregistered;
    }

    private void OnDestroy()
    {
        ServiceLocator.Players.PlayerUnregistered -= OnPlayerUnregistered;
        DropMessage();
        if (_key == null) return;
        _key.performed -= OnKey;
        _key.Dispose();
    }

    private static void OnKey(InputAction.CallbackContext context) => ToggleLocal();

    public static void ToggleLocal()
    {
        var launcher = FindAnyObjectByType<SlotLauncher>();
        if (launcher != null) launcher.Toggle();
    }

    private void Toggle()
    {
        if (!WindowTab.IsOnFor(HintAction.Slot) || !SlotPanel.HasPlayer) return;
        var open = FindAnyObjectByType<SlotPanel>();
        if ((open == null || !open.IsOpen) && !SlotPanel.Exists)
        {
            if (!WindowPanel.AnyOpen && (!ServiceLocator.Services.TryGet(out ActionMapController input) || !input.IsGameplayActive)) return;
            _message ??= new HudMessage();
            _message.Show(SlotView.Refusal(SlotPanel.IsNear ? CasinoResult.Closed : CasinoResult.NoMachine), MessageSeconds);
            UISoundSystem.Instance?.PlayDeny();
            return;
        }
        SlotPanel.ToggleLocal();
    }

    // The message lives in the scene of the player and goes with it.
    private void OnPlayerUnregistered(AEntity unregistered) => DropMessage();

    private void DropMessage()
    {
        _message?.Dispose();
        _message = null;
    }
}
