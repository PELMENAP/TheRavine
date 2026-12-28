using System;
using UnityEngine;
using UnityEngine.UIElements;
using TheRavine.Base;

public static class TouchButton
{
    public static bool IsTouchControl() =>
        ServiceLocator.Services.TryGet(out GlobalSettingsController settings) &&
        settings.GetCurrent().controlType == ControlType.Mobile;

    public static bool Gameplay() =>
        ServiceLocator.Services.TryGet(out ActionMapController actions) && actions.IsGameplayActive;

    public static UiLayer NewLayer(Transform parent) => new("Overlay", 50, parent);

    public static void Add(UiLayer layer, string text, Vector2 anchor, Vector2 offset, Vector2 size, Action onClick)
    {
        var button = UiKit.PressKey(layer.Root, text, onClick);
        button.AddToClassList("hud-touch");
        button.style.left = Length.Percent(100 * anchor.x);
        button.style.top = Length.Percent(100 * (1 - anchor.y));
        button.style.translate = new Translate(offset.x - anchor.x * size.x, -offset.y - (1 - anchor.y) * size.y);
        button.style.width = size.x;
        button.style.height = size.y;
    }
}
