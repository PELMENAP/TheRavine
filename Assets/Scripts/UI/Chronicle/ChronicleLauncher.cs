using UnityEngine;
using UnityEngine.InputSystem;

// The key of the chronicle. Nothing runs here until the key is pressed.
public sealed class ChronicleLauncher : MonoBehaviour
{
    private const string KeyBinding = "<Keyboard>/k";

    private InputAction _key;

    public static void Ensure()
    {
        if (FindAnyObjectByType<ChronicleLauncher>() != null) return;

        var root = new GameObject("ChronicleLauncher");
        DontDestroyOnLoad(root);
        root.AddComponent<ChronicleLauncher>();
    }

    private void Awake()
    {
        _key = new InputAction("Chronicle", InputActionType.Button, KeyBinding);
        _key.performed += OnKey;
        _key.Enable();
    }

    private void OnDestroy()
    {
        if (_key == null) return;
        _key.performed -= OnKey;
        _key.Dispose();
    }

    private static void OnKey(InputAction.CallbackContext context) => ChroniclePanel.ToggleLocal();
}
