using TheRavine.EntityControl;

public enum HintAction : byte
{
    Move,
    Jump,
    Sprint,
    PickUp,
    Place,
    Inventory,
    BodyReadings,
    Skills,
    Court,
    Deposit,
    Blueprint,
    Mark,
    Rest,
    Build,
    Board,
    EventLog,
    Market,
    Eat,
    Chronicle,
    Strike,
    Lunge,
    Guard,
    Dodge,
    View,
    Console,
    Slot,
}

public enum HintGroup : byte
{
    Body,
    World,
    Fight,
    Colony,
    Windows,
    Count
}

public readonly struct KeyHint
{
    public readonly HintAction Action;
    public readonly HintGroup Group;
    public readonly string Label;
    public readonly string Keys;
    public readonly string MapAction;
    public readonly string Source;

    public KeyHint(HintAction action, HintGroup group, string label, string keys, string mapAction, string source)
    {
        Action = action;
        Group = group;
        Label = label;
        Keys = keys;
        MapAction = mapAction;
        Source = source;
    }

    public bool FromMap => MapAction != null;
}

public static class KeyHints
{
    public const string GameplayMap = "Gameplay";
    public const string PrefPrefix = "ravine.hint.";
    public const string TogglePref = PrefPrefix + "Toggle";
    public const string ToggleKeys = "F1";
    public const string ToggleLabel = "all keys";

    public static readonly KeyHint[] All =
    {
        new(HintAction.Move, HintGroup.Body, "Move", "WASD", "Movement (WASD)", "InputAction.inputactions"),
        new(HintAction.Jump, HintGroup.Body, "Jump, hold to charge", "Space", "Jump (Space)", "InputAction.inputactions"),
        new(HintAction.Sprint, HintGroup.Body, "Sprint", "Left Ctrl", null, nameof(PlayerController)),
        new(HintAction.PickUp, HintGroup.World, "Pick up", "F", "Pick Up (F)", "InputAction.inputactions"),
        new(HintAction.Place, HintGroup.World, "Place or pick up at aim", "RMB hold + LMB", null, nameof(PlayerController)),
        new(HintAction.Inventory, HintGroup.Windows, "Inventory", "E", "InventoryEnter (E)", "InputAction.inputactions"),
        new(HintAction.BodyReadings, HintGroup.Windows, "Body", "R", null, nameof(BodyReasonsLauncher)),
        new(HintAction.Skills, HintGroup.Windows, "Skills", "I", null, nameof(SkillGraphLauncher)),
        new(HintAction.Court, HintGroup.Body, "Court", "C", null, nameof(PlayerController)),
        new(HintAction.Deposit, HintGroup.Colony, "Give nest fuel, food or stone", "H", null, nameof(PlayerController)),
        new(HintAction.Blueprint, HintGroup.World, "Place blueprint", "B", null, nameof(PlayerController)),
        new(HintAction.Mark, HintGroup.Colony, "Mark fuel or food task", "T / Y", null, nameof(PlayerController)),
        new(HintAction.Rest, HintGroup.Body, "Rest to heal, move to stop", "Z", null, nameof(PlayerController)),
        new(HintAction.Build, HintGroup.Colony, "Build or mend a colony building", "N", null, nameof(PlayerController)),
        new(HintAction.Board, HintGroup.Windows, "Colony board, at your nest", "J", null, nameof(ColonyBoardLauncher)),
        new(HintAction.EventLog, HintGroup.Windows, "Event log", "L", null, nameof(EventLogLauncher)),
        new(HintAction.Market, HintGroup.Windows, "Exchange", "M", null, nameof(MarketLauncher)),
        new(HintAction.Eat, HintGroup.Body, "Eat what is at hand, or hunt", "G", null, nameof(PlayerController)),
        new(HintAction.Chronicle, HintGroup.Windows, "Chronicle of your line", "K", null, nameof(ChronicleLauncher)),
        new(HintAction.Strike, HintGroup.Fight, "Strike, hold to find the peak", "LMB", null, nameof(PlayerController)),
        new(HintAction.Lunge, HintGroup.Fight, "Dash and strike, hold the second", "LMB twice", null, nameof(PlayerController)),
        new(HintAction.Guard, HintGroup.Fight, "Block half of a blow", "Shift + LMB", null, nameof(PlayerController)),
        new(HintAction.Dodge, HintGroup.Fight, "Dodge a blow or take more", "Q + LMB", null, nameof(PlayerController)),
        new(HintAction.View, HintGroup.Windows, "What is shown on the screen", "F2", null, nameof(ViewLauncher)),
        new(HintAction.Console, HintGroup.Windows, "Console", "` (Ё)", null, "Terminal"),
        new(HintAction.Slot, HintGroup.Windows, "Slot machine, beside one", "U", null, nameof(SlotLauncher)),
    };

    public static readonly string[] PrefKeys = BuildPrefKeys();

    public static int Count => All.Length;

    public static string GroupName(HintGroup group) => group switch
    {
        HintGroup.Body => "BODY",
        HintGroup.World => "WORLD",
        HintGroup.Fight => "FIGHT",
        HintGroup.Colony => "COLONY",
        HintGroup.Windows => "WINDOWS",
        _ => string.Empty,
    };

    public static ref readonly KeyHint Of(HintAction action) => ref All[(int)action];

    public static bool TryFromMapAction(string mapAction, out HintAction action)
    {
        for (int i = 0; i < All.Length; i++)
        {
            if (All[i].MapAction == null || All[i].MapAction != mapAction) continue;
            action = All[i].Action;
            return true;
        }
        action = default;
        return false;
    }

    private static string[] BuildPrefKeys()
    {
        var keys = new string[All.Length];
        for (int i = 0; i < keys.Length; i++) keys[i] = PrefPrefix + All[i].Action;
        return keys;
    }
}

public interface IHintStore
{
    bool IsDone(string key);
    void SetDone(string key);
}

public sealed class ControlHintsState
{
    private readonly IHintStore _store;
    private int _done;

    // The list is closed until it is asked for.
    public bool Visible { get; private set; }
    // Whether the key of the list itself was ever used in this install.
    public bool ToggleKnown { get; private set; }

    public ControlHintsState(IHintStore store)
    {
        _store = store;
        for (int i = 0; i < KeyHints.Count; i++)
            if (store != null && store.IsDone(KeyHints.PrefKeys[i])) _done |= 1 << i;
        ToggleKnown = store != null && store.IsDone(KeyHints.TogglePref);
    }

    public void Toggle()
    {
        Visible = !Visible;
        if (ToggleKnown) return;
        ToggleKnown = true;
        _store?.SetDone(KeyHints.TogglePref);
    }

    public bool IsDone(HintAction action) => (_done & (1 << (int)action)) != 0;

    public bool Mark(HintAction action)
    {
        if (IsDone(action)) return false;
        _done |= 1 << (int)action;
        _store?.SetDone(KeyHints.PrefKeys[(int)action]);
        return true;
    }
}

public static class ControlHintsView
{
    public const int MaxKeys = 16;
    public const int MaxLabel = 32;

    public static string KeyText(in KeyHint hint, string resolved)
    {
        string text = string.IsNullOrWhiteSpace(resolved) ? hint.Keys : resolved;
        return text.Length <= MaxKeys ? text : text.Substring(0, MaxKeys);
    }

    public static string LabelText(in KeyHint hint) => hint.Label.Length <= MaxLabel ? hint.Label : hint.Label.Substring(0, MaxLabel);
}
