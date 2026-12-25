using UnityEngine;
using UnityEngine.InputSystem;

// The key of the view window. Nothing runs here until the key is pressed.
public sealed class ViewLauncher : MonoBehaviour
{
    private const string KeyBinding = "<Keyboard>/f2";

    private InputAction _key;

    public static void Ensure()
    {
        if (FindAnyObjectByType<ViewLauncher>() != null) return;

        var root = new GameObject("ViewLauncher");
        DontDestroyOnLoad(root);
        root.AddComponent<ViewLauncher>();
    }

    private void Awake()
    {
        _key = new InputAction("View", InputActionType.Button, KeyBinding);
        _key.performed += OnKey;
        _key.Enable();
    }

    private void OnDestroy()
    {
        if (_key == null) return;
        _key.performed -= OnKey;
        _key.Dispose();
    }

    private static void OnKey(InputAction.CallbackContext context) => ViewPanel.ToggleLocal();
}
