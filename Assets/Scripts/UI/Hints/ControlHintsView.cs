using TheRavine.Base;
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
    public const string ToggleLabel = "все клавиши";

    public static readonly KeyHint[] All =
    {
        new(HintAction.Move, HintGroup.Body, "Движение", "WASD", "Movement (WASD)", "InputAction.inputactions"),
        new(HintAction.Jump, HintGroup.Body, "Прыжок, удерживать для разгона", "Space", "Jump (Space)", "InputAction.inputactions"),
        new(HintAction.Sprint, HintGroup.Body, "Бег", "Left Ctrl", null, nameof(PlayerController)),
        new(HintAction.PickUp, HintGroup.World, "Подобрать", "F", "Pick Up (F)", "InputAction.inputactions"),
        new(HintAction.Place, HintGroup.World, "Поставить или взять под прицелом", "RMB hold + LMB", null, nameof(PlayerController)),
        new(HintAction.Inventory, HintGroup.Windows, "Инвентарь", "E", "InventoryEnter (E)", "InputAction.inputactions"),
        new(HintAction.BodyReadings, HintGroup.Windows, "Тело", "R", null, nameof(BodyReasonsLauncher)),
        new(HintAction.Skills, HintGroup.Windows, "Навыки", "I", null, nameof(SkillGraphLauncher)),
        new(HintAction.Court, HintGroup.Body, "Ухаживать", "C", null, nameof(PlayerController)),
        new(HintAction.Deposit, HintGroup.Colony, "Дать гнезду топливо, еду, камень", "H", null, nameof(PlayerController)),
        new(HintAction.Blueprint, HintGroup.World, "Разместить чертёж", "B", null, nameof(PlayerController)),
        new(HintAction.Mark, HintGroup.Colony, "Отметить топливо или еду", "T / Y", null, nameof(PlayerController)),
        new(HintAction.Rest, HintGroup.Body, "Отдых до начала движения", "Z", null, nameof(PlayerController)),
        new(HintAction.Build, HintGroup.Colony, "Строить или чинить в колонии", "N", null, nameof(PlayerController)),
        new(HintAction.Board, HintGroup.Windows, "Доска колонии у гнезда", "J", null, nameof(ColonyBoardLauncher)),
        new(HintAction.EventLog, HintGroup.Windows, "Журнал событий", "L", null, nameof(EventLogLauncher)),
        new(HintAction.Market, HintGroup.Windows, "Биржа", "M", null, nameof(MarketLauncher)),
        new(HintAction.Eat, HintGroup.Body, "Съесть из руки, рядом, охота", "G", null, nameof(PlayerController)),
        new(HintAction.Chronicle, HintGroup.Windows, "Летопись рода", "K", null, nameof(ChronicleLauncher)),
        new(HintAction.Strike, HintGroup.Fight, "Удар, удерживать до пика", "LMB", null, nameof(PlayerController)),
        new(HintAction.Lunge, HintGroup.Fight, "Рывок с ударом, зажать второй", "LMB twice", null, nameof(PlayerController)),
        new(HintAction.Guard, HintGroup.Fight, "Блок половины урона", "Shift + LMB", null, nameof(PlayerController)),
        new(HintAction.Dodge, HintGroup.Fight, "Уворот с риском усилить урон", "Q + LMB", null, nameof(PlayerController)),
        new(HintAction.View, HintGroup.Windows, "Настроить вид экрана", "F2", null, nameof(ViewLauncher)),
        new(HintAction.Console, HintGroup.Windows, "Терминал", "` (Ё)", null, "Terminal"),
        new(HintAction.Slot, HintGroup.Windows, "Игровой автомат рядом", "U", null, nameof(SlotLauncher)),
    };

    public static readonly string[] PrefKeys = BuildPrefKeys();

    public static int Count => All.Length;

    public static string GroupName(HintGroup group) => group switch
    {
        HintGroup.Body => "ТЕЛО",
        HintGroup.World => "МИР",
        HintGroup.Fight => "БОЙ",
        HintGroup.Colony => "КОЛОНИЯ",
        HintGroup.Windows => "ОКНА",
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

public sealed class ControlHintsState
{
    private readonly IIntStore _store;
    private int _done;

    // The list is closed until it is asked for.
    public bool Visible { get; private set; }
    // Whether the key of the list itself was ever used in this install.
    public bool ToggleKnown { get; private set; }

    public ControlHintsState(IIntStore store)
    {
        _store = store;
        for (int i = 0; i < KeyHints.Count; i++)
            if (store != null && store.Load(KeyHints.PrefKeys[i], 0) != 0) _done |= 1 << i;
        ToggleKnown = store != null && store.Load(KeyHints.TogglePref, 0) != 0;
    }

    public void Toggle()
    {
        Visible = !Visible;
        if (ToggleKnown) return;
        ToggleKnown = true;
        _store?.Save(KeyHints.TogglePref, 1);
    }

    public bool IsDone(HintAction action) => (_done & (1 << (int)action)) != 0;

    public bool Mark(HintAction action)
    {
        if (IsDone(action)) return false;
        _done |= 1 << (int)action;
        _store?.Save(KeyHints.PrefKeys[(int)action], 1);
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
