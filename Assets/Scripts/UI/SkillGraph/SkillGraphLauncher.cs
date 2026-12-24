using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

using TheRavine.Base;

// The key of the skills. A touch player has no keys, so only there one button leads to the windows.
public sealed class SkillGraphLauncher : MonoBehaviour
{
    private const string KeyBinding = "<Keyboard>/i";
    private const int CanvasSortingOrder = 50;
    private const float CheckInterval = 0.5f;
    private static readonly Vector2 ButtonSize = new(88f, 40f);
    private static readonly Vector2 ButtonOffset = new(-16f, -16f);
    // --ravine-surface-slot
    private static readonly Color ButtonColor = new(0.063f, 0.071f, 0.059f, 0.72f);
    // --ravine-ink-primary
    private static readonly Color InkColor = new(0.918f, 0.902f, 0.855f, 1f);

    private InputAction _key;
    private GameObject _button;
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
        bool wanted = IsTouchControl() && !WindowPanel.AnyOpen && SkillGraphPanel.TryGetLocalGraph(out _);
        if (wanted && _button == null) _button = BuildButton();
        if (_button != null && _button.activeSelf != wanted) _button.SetActive(wanted);
    }

    private void OnDestroy()
    {
        if (_key == null) return;
        _key.performed -= OnKey;
        _key.Dispose();
    }

    private static bool IsTouchControl()
        => ServiceLocator.Services.TryGet(out GlobalSettingsController settings) && settings.GetCurrent().controlType == ControlType.Mobile;

    private static void OnKey(InputAction.CallbackContext context) => SkillGraphPanel.ToggleLocal();

    private GameObject BuildButton()
    {
        var canvasObject = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        var canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = CanvasSortingOrder;
        var scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280f, 720f);

        var buttonObject = new GameObject("WindowsButton", typeof(RectTransform), typeof(Image), typeof(Button));
        buttonObject.transform.SetParent(canvasObject.transform, false);
        var rect = (RectTransform)buttonObject.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 1f);
        rect.sizeDelta = ButtonSize;
        rect.anchoredPosition = ButtonOffset;
        buttonObject.GetComponent<Image>().color = ButtonColor;
        buttonObject.GetComponent<Button>().onClick.AddListener(BodyReasonsPanel.ToggleLocal);

        var labelObject = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        labelObject.transform.SetParent(buttonObject.transform, false);
        var labelRect = (RectTransform)labelObject.transform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = labelRect.offsetMax = Vector2.zero;
        var label = labelObject.GetComponent<TextMeshProUGUI>();
        label.text = "Body";
        label.alignment = TextAlignmentOptions.Center;
        label.fontSize = 14f;
        label.color = InkColor;
        label.raycastTarget = false;
        return canvasObject;
    }
}
