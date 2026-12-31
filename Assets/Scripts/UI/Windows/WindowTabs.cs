using System;

using TheRavine.Base;

// The windows of the player, in the order of their tabs. A window reached by its key leads to all the others.
public readonly struct WindowTab
{
    public readonly HintAction Action;
    // UiElement.Count for a window that is always there.
    public readonly UiElement Element;
    public readonly string Name;
    public readonly Action Toggle;
    // Null when the window exists in every world.
    public readonly Func<bool> Exists;

    public WindowTab(HintAction action, UiElement element, string name, Action toggle, Func<bool> exists = null)
    {
        Action = action;
        Element = element;
        Name = name;
        Toggle = toggle;
        Exists = exists;
    }

    public bool IsOn => Element == UiElement.Count || UiElements.State.IsOn(Element);

    // Whether the player can open the window of this key; true for a key without a window.
    public static bool IsOnFor(HintAction action)
    {
        foreach (WindowTab tab in All)
            if (tab.Action == action) return tab.IsOn;
        return true;
    }

    public static WindowTab[] All => AllCache.Value;
    private static readonly Loc.Cache<WindowTab[]> AllCache = new(() => new WindowTab[] {
        new(HintAction.BodyReadings, UiElement.BodyWindow, Loc.Get("hints.body_2"), BodyReasonsPanel.ToggleLocal),
        new(HintAction.Skills, UiElement.SkillsWindow, Loc.Get("hints.skills"), SkillGraphPanel.ToggleLocal, static () => SkillGraphPanel.TryGetLocalGraph(out _)),
        new(HintAction.Board, UiElement.ColonyWindow, Loc.Get("body.colony"), ColonyBoardLauncher.ToggleLocal),
        new(HintAction.Laws, UiElement.LawsWindow, Loc.Get("laws.title"), TheRavine.UI.Laws.LawsPanel.ToggleLocal),
        new(HintAction.Market, UiElement.ExchangeWindow, Loc.Get("hints.market"), MarketPanel.ToggleLocal, static () => MarketPanel.Exists),
        new(HintAction.Slot, UiElement.SlotWindow, Loc.Get("view.slot_machine"), SlotLauncher.ToggleLocal, static () => SlotPanel.Exists),
        new(HintAction.Chronicle, UiElement.ChronicleWindow, Loc.Get("view.chronicle"), ChroniclePanel.ToggleLocal),
        new(HintAction.EventLog, UiElement.EventsWindow, Loc.Get("view.events"), EventLogPanel.ToggleLocal),
    });
}
