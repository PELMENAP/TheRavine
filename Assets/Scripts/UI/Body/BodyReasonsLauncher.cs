using UnityEngine;
using UnityEngine.InputSystem;

public sealed class BodyReasonsLauncher : MonoBehaviour
{
    private const string KeyBinding = "<Keyboard>/r";

    private InputAction _key;

    public static void Ensure()
    {
        if (FindFirstObjectByType<BodyReasonsLauncher>() != null) return;

        var root = new GameObject("BodyReasonsLauncher");
        DontDestroyOnLoad(root);
        root.AddComponent<BodyReasonsLauncher>();
    }

    private void Awake()
    {
        _key = new InputAction("BodyReasons", InputActionType.Button, KeyBinding);
        _key.performed += OnKey;
        _key.Enable();
    }

    private void OnDestroy()
    {
        if (_key == null) return;
        _key.performed -= OnKey;
        _key.Dispose();
    }

    private static void OnKey(InputAction.CallbackContext context) => BodyReasonsPanel.ToggleLocal();
}
