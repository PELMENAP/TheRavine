using UnityEngine;
using UnityEngine.InputSystem;

// The key of the skills. A touch player has no keys, so only there one button leads to the windows.
public sealed class SkillGraphLauncher : MonoBehaviour
{
    private const string KeyBinding = "<Keyboard>/i";
    private const float CheckInterval = 0.5f;
    private static readonly Vector2 ButtonSize = new(88f, 40f);
    private static readonly Vector2 ButtonOffset = new(-16f, -16f);

    private InputAction _key;
    private UiLayer _button;
    private float _nextCheck;

    public static void Ensure()
    {
        if (FindAnyObjectByType<SkillGraphLauncher>() != null) return;

        var root = new GameObject("SkillGraphLauncher");
        DontDestroyOnLoad(root);
        root.AddComponent<SkillGraphLauncher>();
    }

    private void Awake()
    {
        _key = new InputAction("Skills", InputActionType.Button, KeyBinding);
        _key.performed += OnKey;
        _key.Enable();
    }

    private void Update()
    {
        if (Time.unscaledTime < _nextCheck) return;
        _nextCheck = Time.unscaledTime + CheckInterval;
        bool wanted = TouchButton.IsTouchControl() && TouchButton.Gameplay() && !WindowPanel.AnyOpen && SkillGraphPanel.TryGetLocalGraph(out _);
        if (wanted && _button == null) _button = BuildButton();
        if (_button != null) UiKit.Show(_button.Root, wanted);
    }

    private void OnDestroy()
    {
        _button?.Dispose();
        if (_key == null) return;
        _key.performed -= OnKey;
        _key.Dispose();
    }

    private static void OnKey(InputAction.CallbackContext context) => SkillGraphPanel.ToggleLocal();

    // Every window leads to the others; the view window is always there.
    private static void OpenWindows()
    {
        if (WindowTab.IsOnFor(HintAction.BodyReadings)) BodyReasonsPanel.ToggleLocal();
        else ViewPanel.ToggleLocal();
    }

    private UiLayer BuildButton()
    {
        UiLayer canvas = TouchButton.NewLayer(transform);
        TouchButton.Add(canvas, "skills.windows", Vector2.one, ButtonOffset, ButtonSize, OpenWindows);
        return canvas;
    }
}
