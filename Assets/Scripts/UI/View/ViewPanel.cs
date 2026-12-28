using System;
using UnityEngine.UIElements;

using TheRavine.Base;

// What the player sees: each window, each indicator and each kind of music is switched on its own, an indicator also has a size, a strength and, for a recovery, a place.
// The window itself is always there, so nothing switched off is lost.
public sealed class ViewPanel : WindowPanel
{
    private readonly Row[] _rows = new Row[UiElementState.Count];
    private int _revision = -1;

    protected override HintAction Tab => HintAction.View;
    protected override string SheetName => "View";
    protected override int RefreshMs => 250;

    public static event Action Opened;

    public static void ToggleLocal() => Toggle<ViewPanel>();

    protected override void OnOpened() => Opened?.Invoke();

    protected override void Build(VisualElement body)
    {
        VisualElement windows = Box("view-windows", body);
        ScrollView indicators = Scroll("view-indicators", body);
        for (var group = ViewGroup.Windows; group < ViewGroup.Count; group++)
            BuildGroup(group, group == ViewGroup.Windows ? windows : indicators.contentContainer);
        windows.Add(PressKey("view.reset_all", () => Change(UiElements.State.Reset)));
        Loc.Watch(body, () =>
        {
            _revision = -1;
            SetNote(Loc.Get("view.hidden_elements_can_be_restored_at"));
        });
    }

    protected override void Refresh()
    {
        UiElementState state = UiElements.State;
        if (_revision == state.Revision) return;
        _revision = state.Revision;
        for (int i = 0; i < _rows.Length; i++) _rows[i].Apply(state);
    }

    private void BuildGroup(ViewGroup group, VisualElement parent)
    {
        parent.Add(LocalText(() => ViewText.GroupName(group), "section-title"));
        VisualElement list = Box("view-group", parent);
        for (int i = 0; i < _rows.Length; i++)
        {
            var element = (UiElement)i;
            if (ViewText.GroupOf(element) == group) _rows[i] = NewRow(element, list, group != ViewGroup.Windows);
        }
    }

    private Row NewRow(UiElement element, VisualElement list, bool indicator)
    {
        VisualElement root = Box("view-row", list);
        root.Add(LocalText(() => ViewText.Name(element), "view-row__name"));
        var row = new Row(element) { Shown = Choice(root, element, static look => look.Toggled()) };
        if (!indicator) return row;

        if (ViewText.HasSize(element)) row.Size = Choice(root, element, static look => look.NextSize());
        row.Fade = Choice(root, element, static look => look.NextFade());
        if (ViewText.HasPlace(element)) row.Place = Choice(root, element, static look => look.NextPlace());
        return row;
    }

    private Button Choice(VisualElement root, UiElement element, Func<UiLook, UiLook> next)
    {
        Button button = Press(string.Empty, () => Change(() => UiElements.State.Choose(element, next(UiElements.State.Look(element)))));
        button.AddToClassList("view-row__choice");
        root.Add(button);
        return button;
    }

    private void Change(Action change)
    {
        change();
        Refresh();
    }

    private sealed class Row
    {
        private readonly UiElement _element;
        public Button Shown;
        public Button Size;
        public Button Fade;
        public Button Place;

        public Row(UiElement element) => _element = element;

        public void Apply(UiElementState state)
        {
            UiLook look = state.Look(_element);
            bool available = state.IsAvailable(_element);
            bool on = state.IsOn(_element);
            Set(Shown, ViewText.Shown(available, in look), available);
            Shown.EnableInClassList(SelectedClass, on);
            Set(Size, ViewText.Size(in look), on);
            Set(Fade, ViewText.Fade(in look), on);
            Set(Place, ViewText.Place(look.Place), on);
        }

        private static void Set(Button button, string text, bool enabled)
        {
            if (button == null) return;
            if (button.text != text) button.text = text;
            button.SetEnabled(enabled);
        }
    }
}
