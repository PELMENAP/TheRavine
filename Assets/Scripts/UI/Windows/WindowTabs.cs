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

    public static readonly WindowTab[] All =
    {
        new(HintAction.BodyReadings, UiElement.BodyWindow, "Body", BodyReasonsPanel.ToggleLocal),
        new(HintAction.Skills, UiElement.SkillsWindow, "Skills", SkillGraphPanel.ToggleLocal, static () => SkillGraphPanel.TryGetLocalGraph(out _)),
        new(HintAction.Board, UiElement.ColonyWindow, "Colony", ColonyBoardLauncher.ToggleLocal),
        new(HintAction.Market, UiElement.ExchangeWindow, "Exchange", MarketPanel.ToggleLocal, static () => MarketPanel.Exists),
        new(HintAction.Slot, UiElement.SlotWindow, "Slot machine", SlotLauncher.ToggleLocal, static () => SlotPanel.Exists),
        new(HintAction.Chronicle, UiElement.ChronicleWindow, "Chronicle", ChroniclePanel.ToggleLocal),
        new(HintAction.EventLog, UiElement.EventsWindow, "Events", EventLogPanel.ToggleLocal),
        new(HintAction.View, UiElement.Count, "View", ViewPanel.ToggleLocal),
    };
}
