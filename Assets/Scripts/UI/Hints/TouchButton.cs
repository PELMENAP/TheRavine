using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

using TheRavine.Base;

// A button for what a touch player has no key for.
public static class TouchButton
{
    private const int CanvasSortingOrder = 50;
    // --ravine-surface-slot
    private static readonly Color ButtonColor = new(0.063f, 0.071f, 0.059f, 0.72f);
    // --ravine-ink-primary
    private static readonly Color InkColor = new(0.918f, 0.902f, 0.855f, 1f);

    public static bool IsTouchControl()
        => ServiceLocator.Services.TryGet(out GlobalSettingsController settings) && settings.GetCurrent().controlType == ControlType.Mobile;

    public static GameObject NewCanvas(Transform parent)
    {
        var canvasObject = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(parent, false);
        var canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = CanvasSortingOrder;
        var scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280f, 720f);
        return canvasObject;
    }

    public static void Add(GameObject canvas, string text, Vector2 anchor, Vector2 offset, Vector2 size, UnityAction onClick)
    {
        var buttonObject = new GameObject(text + "Button", typeof(RectTransform), typeof(Image), typeof(Button));
        buttonObject.transform.SetParent(canvas.transform, false);
        var rect = (RectTransform)buttonObject.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
        rect.sizeDelta = size;
        rect.anchoredPosition = offset;
        buttonObject.GetComponent<Image>().color = ButtonColor;
        buttonObject.GetComponent<Button>().onClick.AddListener(onClick);

        var labelObject = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        labelObject.transform.SetParent(buttonObject.transform, false);
        var labelRect = (RectTransform)labelObject.transform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = labelRect.offsetMax = Vector2.zero;
        var label = labelObject.GetComponent<TextMeshProUGUI>();
        label.text = text;
        label.alignment = TextAlignmentOptions.Center;
        label.fontSize = 14f;
        label.color = InkColor;
        label.raycastTarget = false;
    }
}
