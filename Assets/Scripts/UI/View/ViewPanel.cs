using System;
using UnityEngine.UIElements;

using TheRavine.Base;

// What the player sees: each window, each indicator and each kind of music is switched on its own, an indicator also has a size, a strength and, for a recovery, a place.
// The window itself is always there, so nothing switched off is lost.
public sealed class ViewPanel : WindowPanel
{
    protected override HintAction Tab => HintAction.View;
    protected override string SheetName => "View";
    protected override int RefreshMs => 250;
    public static event Action Opened;
    public static void ToggleLocal() => Toggle<ViewPanel>();
    protected override void OnOpened() => Opened?.Invoke();
    protected override void Build(VisualElement body)
    {
        SetNote(Loc.Get("view.hidden_elements_can_be_restored_at"));
        body.Add(new HudEditor(Close));
    }
    protected override void Refresh() { }
}
