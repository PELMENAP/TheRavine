using UnityEngine;
using UnityEngine.InputSystem;

// The key of the event log. Nothing runs here until the key is pressed.
public sealed class EventLogLauncher : MonoBehaviour
{
    private const string KeyBinding = "<Keyboard>/l";

    private InputAction _key;

    public static void Ensure()
    {
        if (FindAnyObjectByType<EventLogLauncher>() != null) return;

        var root = new GameObject("EventLogLauncher");
        DontDestroyOnLoad(root);
        root.AddComponent<EventLogLauncher>();
    }

    private void Awake()
    {
        _key = new InputAction("EventLog", InputActionType.Button, KeyBinding);
        _key.performed += OnKey;
        _key.Enable();
    }

    private void OnDestroy()
    {
        if (_key == null) return;
        _key.performed -= OnKey;
        _key.Dispose();
    }

    private static void OnKey(InputAction.CallbackContext context) => EventLogPanel.ToggleLocal();
}
