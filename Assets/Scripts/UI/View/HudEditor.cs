using System;
using UnityEngine;
using UnityEngine.UIElements;
using TheRavine.Base;
using TheRavine.UI.Hints;

public sealed class HudEditor : VisualElement
{
    private readonly UiElementState draft = new(null);
    private readonly Button[] items = new Button[UiElementState.Count];
    private readonly Label[] itemBadges = new Label[UiElementState.Count];
    private readonly VisualElement inspector;
    private readonly Button[] profiles = new Button[4];
    private UiElement selected = UiElement.HealthLine;
    private int lawsKey = LawsKey.Index;
    private int profile = 3;
    private readonly UiLook[] custom = new UiLook[UiElementState.Count];
    private int customTiming = Timing;
    private bool customReduced = Reduced;
    private int timing = Timing;
    private bool reduced = Reduced;
    public static int Timing => Mathf.Clamp(PlayerPrefs.GetInt("ravine.chargeDetail", 2), 0, 2);
    public static bool Reduced => PlayerPrefs.GetInt("ravine.reducedMotion", 0) != 0;

    public static void Open(VisualElement parent)
    {
        if (parent.Q<HudEditor>() != null) return;
        var sheet = Resources.Load<StyleSheet>("UI/View");
        HudEditor editor = null;
        void Close()
        {
            editor.RemoveFromHierarchy();
            foreach (var child in parent.Children()) child.SetEnabled(true);
            parent.Q<Button>("edit-hud")?.Focus();
        }
        foreach (var child in parent.Children()) child.SetEnabled(false);
        editor = new HudEditor(Close);
        editor.styleSheets.Add(sheet);
        editor.AddToClassList("hud-overlay");
        parent.Add(editor);
        editor.Q<Button>().Focus();
    }

    public Action Cancel { get; }

    public HudEditor(Action close)
    {
        Cancel = close;
        AddToClassList("hud-editor");
        var top = UiKit.Box(this, "ui-row");
        top.AddToClassList("hud-profiles");
        string[] names = { "hud.minimal", "hud.standard", "hud.detailed", "hud.custom" };
        for (int i = 0; i < names.Length; i++)
        {
            int value = i;
            var btn = UiKit.Press(top, "", () => Profile(value));
            var mark = UiKit.Box(btn, "hud-profile__mark");
            mark.pickingMode = PickingMode.Ignore;
            var label = UiKit.TextKey(btn, names[i], "hud-profile__label");
            label.pickingMode = PickingMode.Ignore;
            profiles[i] = btn;
        }
        profiles[0].name = "hud-first";
        var body = UiKit.Box(this, "hud-body");
        var list = UiKit.Scroll(body);
        list.AddToClassList("hud-list");
        var right = UiKit.Scroll(body);
        right.AddToClassList("hud-inspector-scroll");
        list.style.flexBasis = right.style.flexBasis = 0;
        list.style.flexGrow = 3;
        right.style.flexGrow = 2;
        body.RegisterCallback<GeometryChangedEvent>(e =>
            body.style.flexDirection = e.newRect.width < 540 ? FlexDirection.Column : FlexDirection.Row);
        for (var group = ViewGroup.Windows; group < ViewGroup.Count; group++)
        {
            UiKit.Text(list, ViewText.GroupName(group), "section-title");
            for (int i = 0; i < items.Length; i++)
            {
                var element = (UiElement)i;
                if (ViewText.GroupOf(element) != group) continue;
                var row = UiKit.Press(list, "", () => Select(element));
                row.AddToClassList("hud-item");
                var state = UiKit.Box(row, "hud-item__state");
                state.pickingMode = PickingMode.Ignore;
                UiKit.Emblem(row, "hud-glyph", ctx => HudElementGlyphs.Draw(ctx, element));
                var label = UiKit.Text(row, ViewText.Name(element), "hud-item__label");
                label.pickingMode = PickingMode.Ignore;
                var badge = UiKit.Text(row, "", "hud-item__badge");
                badge.pickingMode = PickingMode.Ignore;
                items[i] = row;
                itemBadges[i] = badge;
            }
        }
        inspector = UiKit.Box(right, "hud-inspector");
        var footer = UiKit.Box(this, "ui-row");
        footer.AddToClassList("hud-actions");
        UiKit.PressKey(footer, "view.reset_all", () => { lawsKey = 0; Profile(1); timing = 2; reduced = false; Render(); });
        UiKit.PressKey(footer, "menu.cancel", close);
        var apply = UiKit.Press(footer, "", () =>
        {
            for (var e = (UiElement)0; e < UiElement.Count; e++)
                if (UiElements.State.IsAvailable(e)) UiElements.State.Choose(e, draft.Look(e));
            LawsKey.Apply(lawsKey);
            PlayerPrefs.SetInt("ravine.chargeDetail", timing);
            PlayerPrefs.SetInt("ravine.reducedMotion", reduced ? 1 : 0);
            PlayerPrefs.Save();
            close();
        });
        UiKit.MarkAction(apply);
        UiKit.TextKey(apply, "hud.apply", "hud-apply-label");
        for (int i = 0; i < items.Length; i++) custom[i] = UiElements.State.Look((UiElement)i);
        Profile(3);
    }

    private void Select(UiElement element)
    {
        selected = element;
        Render();
        inspector.parent.GetFirstAncestorOfType<ScrollView>()?.ScrollTo(inspector);
    }

    private void Profile(int value)
    {
        profile = value;
        timing = value == 3 ? customTiming : value;
        if (value == 3) reduced = customReduced;
        for (var e = (UiElement)0; e < UiElement.Count; e++)
        {
            var look = custom[(int)e];
            if (value != 3 && UiElements.State.IsAvailable(e))
            {
                look = UiElementState.Default(e);
                if (value == 0 && ViewText.GroupOf(e) is not (ViewGroup.Windows or ViewGroup.Sound))
                    look = new UiLook(e is UiElement.HealthLine or UiElement.EnergyLine or UiElement.BodyCue or UiElement.StrikeCharge or UiElement.JumpCharge, 0, 0, look.Place);
                if (value == 2 && ViewText.HasPlace(e)) look = new UiLook(true, 1, 0, UiPlace.Both);
            }
            draft.Choose(e, look);
        }
        Render();
    }

    private void Render()
    {
        for (int i = 0; i < profiles.Length; i++) profiles[i].EnableInClassList("button--selected", profile == i);
        inspector.Clear();
        for (var e = (UiElement)0; e < UiElement.Count; e++)
        {
            var look = draft.Look(e);
            bool available = UiElements.State.IsAvailable(e);
            bool on = available && look.Shown;
            Button row = items[(int)e];
            row.EnableInClassList("hud-item--on", on);
            row.EnableInClassList("button--selected", e == selected);
            string badge = !available ? Loc.Get("body.none")
                : !look.Shown ? Loc.Get("settings.off")
                : ViewText.HasPlace(e) ? ViewText.Place(look.Place)
                : string.Empty;
            UiKit.Set(itemBadges[(int)e], badge);
            UiKit.Show(itemBadges[(int)e], badge.Length > 0);
        }
        var header = UiKit.Box(inspector, "hud-inspector__header");
        UiKit.Emblem(header, "hud-glyph", ctx => HudElementGlyphs.Draw(ctx, selected));
        UiKit.Text(header, ViewText.Name(selected), "section-title");
        UiKit.Text(inspector, ViewText.GroupName(ViewText.GroupOf(selected)), "hud-inspector__group");
        UiLook current = draft.Look(selected);
        bool unlocked = UiElements.State.IsAvailable(selected);
        void Choice(string label, Action change, bool enabled)
        {
            var button = UiKit.Press(inspector, label, () =>
            {
                profile = 3;
                change();
                customTiming = timing;
                customReduced = reduced;
                for (int i = 0; i < items.Length; i++) custom[i] = draft.Look((UiElement)i);
                Render();
            });
            button.SetEnabled(enabled);
        }
        Choice(ViewText.Shown(unlocked, current), () => draft.Choose(selected, current.Toggled()), unlocked);
        bool active = current.Shown && unlocked;
        if (ViewText.GroupOf(selected) != ViewGroup.Windows)
        {
            if (ViewText.HasSize(selected)) Choice(ViewText.Size(current), () => draft.Choose(selected, current.NextSize()), active);
            Choice(ViewText.Fade(current), () => draft.Choose(selected, current.NextFade()), active);
            if (ViewText.HasPlace(selected)) Choice(ViewText.Place(current.Place), () => draft.Choose(selected, current.NextPlace()), active);
        }
        if (selected == UiElement.LawsWindow)
            Choice(Loc.Format("laws.key", LawsKey.Keys[lawsKey]), () => lawsKey = (lawsKey + 1) % LawsKey.Keys.Length, active);
        if (selected is UiElement.StrikeCharge or UiElement.JumpCharge)
            Choice(Loc.Get(timing == 0 ? "hud.minimal" : timing == 1 ? "hud.standard" : "hud.detailed"), () => timing = (timing + 1) % 3, active);
        Choice(Loc.Get("hud.motion") + " · " + Loc.Get(reduced ? "settings.on" : "settings.off"), () => reduced = !reduced, true);
    }
}
