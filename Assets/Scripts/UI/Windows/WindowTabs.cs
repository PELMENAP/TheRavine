using System;

// The windows of the player, in the order of their tabs. A window reached by its key leads to all the others.
public readonly struct WindowTab
{
    public readonly HintAction Action;
    public readonly string Name;
    public readonly Action Toggle;
    // Null when the window exists in every world.
    public readonly Func<bool> Exists;

    public WindowTab(HintAction action, string name, Action toggle, Func<bool> exists = null)
    {
        Action = action;
        Name = name;
        Toggle = toggle;
        Exists = exists;
    }

    public static readonly WindowTab[] All =
    {
        new(HintAction.BodyReadings, "Body", BodyReasonsPanel.ToggleLocal),
        new(HintAction.Skills, "Skills", SkillGraphPanel.ToggleLocal, static () => SkillGraphPanel.TryGetLocalGraph(out _)),
        new(HintAction.Board, "Colony", ColonyBoardLauncher.ToggleLocal),
        new(HintAction.Market, "Exchange", MarketPanel.ToggleLocal, static () => MarketPanel.Exists),
        new(HintAction.Chronicle, "Chronicle", ChroniclePanel.ToggleLocal),
        new(HintAction.EventLog, "Events", EventLogPanel.ToggleLocal),
    };
}
