using UnityEngine;
using UnityEngine.InputSystem;

// The key of the market panel. Nothing runs here until the key is pressed.
public sealed class MarketLauncher : MonoBehaviour
{
    private const string KeyBinding = "<Keyboard>/m";

    private InputAction _key;

    public static void Ensure()
    {
        if (FindAnyObjectByType<MarketLauncher>() != null) return;

        var root = new GameObject("MarketLauncher");
        DontDestroyOnLoad(root);
        root.AddComponent<MarketLauncher>();
    }

    private void Awake()
    {
        _key = new InputAction("Market", InputActionType.Button, KeyBinding);
        _key.performed += OnKey;
        _key.Enable();
    }

    private void OnDestroy()
    {
        if (_key == null) return;
        _key.performed -= OnKey;
        _key.Dispose();
    }

    private static void OnKey(InputAction.CallbackContext context) => MarketPanel.ToggleLocal();
}
