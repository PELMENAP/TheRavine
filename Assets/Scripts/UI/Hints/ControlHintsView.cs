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
    Eat,
    Chronicle,
}

public readonly struct KeyHint
{
    public readonly HintAction Action;
    public readonly string Label;
    public readonly string Keys;
    public readonly string MapAction;
    public readonly string Source;

    public KeyHint(HintAction action, string label, string keys, string mapAction, string source)
    {
        Action = action;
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
    public const string ToggleKeys = "F1";

    public static readonly KeyHint[] All =
    {
        new(HintAction.Move, "Move", "WASD", "Movement (WASD)", "InputAction.inputactions"),
        new(HintAction.Jump, "Jump, hold to charge", "Space", "Jump (Space)", "InputAction.inputactions"),
        new(HintAction.Sprint, "Sprint", "Left Ctrl", null, nameof(PlayerController)),
        new(HintAction.PickUp, "Pick up", "F", "Pick Up (F)", "InputAction.inputactions"),
        new(HintAction.Place, "Place or pick up at aim", "RMB hold + LMB", null, nameof(PlayerController)),
        new(HintAction.Inventory, "Inventory", "E", "InventoryEnter (E)", "InputAction.inputactions"),
        new(HintAction.BodyReadings, "Body readings", "R", null, nameof(BodyReasonsLauncher)),
        new(HintAction.Skills, "Skill graph", "I", null, nameof(SkillGraphLauncher)),
        new(HintAction.Court, "Court", "C", null, nameof(PlayerController)),
        new(HintAction.Deposit, "Give nest fuel, food or stone", "H", null, nameof(PlayerController)),
        new(HintAction.Blueprint, "Place blueprint", "B", null, nameof(PlayerController)),
        new(HintAction.Mark, "Mark fuel or food task", "T / Y", null, nameof(PlayerController)),
        new(HintAction.Rest, "Rest to heal, move to stop", "Z", null, nameof(PlayerController)),
        new(HintAction.Build, "Build or mend a colony building", "N", null, nameof(PlayerController)),
        new(HintAction.Board, "Read the board at your nest", "J", null, nameof(ColonyBoardLauncher)),
        new(HintAction.EventLog, "Event log", "L", null, nameof(EventLogLauncher)),
        new(HintAction.Eat, "Eat what is at hand, or hunt", "G", null, nameof(PlayerController)),
        new(HintAction.Chronicle, "Chronicle of your line", "K", null, nameof(ChronicleLauncher)),
    };

    public static readonly string[] PrefKeys = BuildPrefKeys();

    public static int Count => All.Length;

    public static int AllMask => (1 << All.Length) - 1;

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
    private int _installDone;
    private int _sessionDone;

    public bool Visible { get; private set; } = true;

    public ControlHintsState(IHintStore store)
    {
        _store = store;
        for (int i = 0; i < KeyHints.Count; i++)
            if (store != null && store.IsDone(KeyHints.PrefKeys[i])) _installDone |= 1 << i;
    }

    public void Toggle() => Visible = !Visible;

    public bool IsDone(HintAction action) => ((_installDone | _sessionDone) & (1 << (int)action)) != 0;

    public bool Mark(HintAction action)
    {
        int bit = 1 << (int)action;
        bool changed = (_sessionDone & bit) == 0;
        _sessionDone |= bit;
        if ((_installDone & bit) == 0)
        {
            _installDone |= bit;
            _store?.SetDone(KeyHints.PrefKeys[(int)action]);
        }
        return changed;
    }

    public int VisibleMask(double elapsedSeconds, double firstWindowSeconds)
    {
        if (!Visible) return 0;
        return ControlHintsView.InFirstWindow(elapsedSeconds, firstWindowSeconds)
            ? KeyHints.AllMask & ~_sessionDone
            : KeyHints.AllMask & ~_installDone;
    }
}

public static class ControlHintsView
{
    public const int MaxKeys = 16;
    public const int MaxLabel = 32;

    public static bool InFirstWindow(double elapsedSeconds, double firstWindowSeconds) => elapsedSeconds < firstWindowSeconds;

    public static string KeyText(in KeyHint hint, string resolved)
    {
        string text = string.IsNullOrWhiteSpace(resolved) ? hint.Keys : resolved;
        return text.Length <= MaxKeys ? text : text.Substring(0, MaxKeys);
    }

    public static string LabelText(in KeyHint hint) => hint.Label.Length <= MaxLabel ? hint.Label : hint.Label.Substring(0, MaxLabel);
}
