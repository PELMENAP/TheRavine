using System;
using UnityEngine;
using UnityEngine.UIElements;

public class CraftPresenter : MonoBehaviour
{
    private Button craftButton;
    private VisualElement progress;
    private float share;
    public event Action<bool> ShownChanged;
    public bool Shown { get; private set; }

    public void Build(VisualElement parent, Action craft)
    {
        craftButton = UiKit.PressKey(parent, "menu.create", craft);
        UiKit.MarkAction(craftButton);
        progress = UiKit.Box(parent, "inventory-progress");
        progress.style.width = 0;
        share = 0;
        CraftPossible(false);
    }

    public void Show(bool shown)
    {
        Shown = shown;
        ShownChanged?.Invoke(shown);
    }

    public void CraftPossible(bool isActive) => craftButton?.SetEnabled(isActive);

    public bool FillProgressBar(float amount)
    {
        bool running = share < 1;
        share = running ? Mathf.Clamp01(share + amount) : 0;
        progress.style.width = Length.Percent(100 * share);
        return running;
    }
}
