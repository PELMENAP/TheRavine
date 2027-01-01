using TheRavine.Base;
using TheRavine.UI.Hints;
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
    Laws,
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
    public static string ToggleLabel => Loc.Get("hints.all_keys");

    public static KeyHint[] All => AllCache.Value;
    private static readonly Loc.Cache<KeyHint[]> AllCache = new(() => new KeyHint[] {
        new(HintAction.Move, HintGroup.Body, Loc.Get("hints.move"), "WASD", "Movement (WASD)", "InputAction.inputactions"),
        new(HintAction.Jump, HintGroup.Body, Loc.Get("hints.jump_hold_to_gain_speed"), Loc.Get("hints.space"), "Jump (Space)", "InputAction.inputactions"),
        new(HintAction.Sprint, HintGroup.Body, Loc.Get("hints.run"), Loc.Get("hints.left_ctrl"), null, nameof(PlayerController)),
        new(HintAction.PickUp, HintGroup.World, Loc.Get("hints.pick_up"), "F", "Pick Up (F)", "InputAction.inputactions"),
        new(HintAction.Place, HintGroup.World, Loc.Get("hints.place_or_take_at_crosshair"), Loc.Get("hints.rmb_hold_lmb"), null, nameof(PlayerController)),
        new(HintAction.Inventory, HintGroup.Windows, Loc.Get("hints.inventory"), "E", "InventoryEnter (E)", "InputAction.inputactions"),
        new(HintAction.BodyReadings, HintGroup.Windows, Loc.Get("hints.body_2"), "R", null, nameof(BodyReasonsLauncher)),
        new(HintAction.Skills, HintGroup.Windows, Loc.Get("hints.skills"), "I", null, nameof(SkillGraphLauncher)),
        new(HintAction.Court, HintGroup.Body, Loc.Get("hints.court"), "C", null, nameof(PlayerController)),
        new(HintAction.Deposit, HintGroup.Colony, Loc.Get("hints.give_nest_fuel_food_or_stone"), "H", null, nameof(PlayerController)),
        new(HintAction.Blueprint, HintGroup.World, Loc.Get("hints.place_blueprint"), "B", null, nameof(PlayerController)),
        new(HintAction.Mark, HintGroup.Colony, Loc.Get("hints.mark_fuel_or_food"), "T / Y", null, nameof(PlayerController)),
        new(HintAction.Rest, HintGroup.Body, Loc.Get("hints.rest_until_you_move"), "Z", null, nameof(PlayerController)),
        new(HintAction.Build, HintGroup.Colony, Loc.Get("hints.build_or_repair_in_colony"), "N", null, nameof(PlayerController)),
        new(HintAction.Board, HintGroup.Windows, Loc.Get("hints.colony_board_near_nest"), "J", null, nameof(ColonyBoardLauncher)),
        new(HintAction.EventLog, HintGroup.Windows, Loc.Get("hints.event_log"), "L", null, nameof(EventLogLauncher)),
        new(HintAction.Market, HintGroup.Windows, Loc.Get("hints.market"), "M", null, nameof(MarketLauncher)),
        new(HintAction.Eat, HintGroup.Body, Loc.Get("hints.eat"), "G", null, nameof(PlayerController)),
        new(HintAction.Chronicle, HintGroup.Windows, Loc.Get("hints.lineage_chronicle"), "K", null, nameof(ChronicleLauncher)),
        new(HintAction.Strike, HintGroup.Fight, Loc.Get("hints.strike_hold_until_peak"), Loc.Get("hints.lmb"), null, nameof(PlayerController)),
        new(HintAction.Lunge, HintGroup.Fight, Loc.Get("hints.dash_strike_hold_second_click"), Loc.Get("hints.lmb_twice"), null, nameof(PlayerController)),
        new(HintAction.Guard, HintGroup.Fight, Loc.Get("hints.block_half_the_damage"), Loc.Get("hints.shift_lmb"), null, nameof(PlayerController)),
        new(HintAction.Dodge, HintGroup.Fight, Loc.Get("hints.dodge_risk_more_damage"), Loc.Get("hints.q_lmb"), null, nameof(PlayerController)),
        new(HintAction.View, HintGroup.Windows, Loc.Get("hints.adjust_display"), "F2", null, nameof(ViewLauncher)),
        new(HintAction.Console, HintGroup.Windows, Loc.Get("hints.terminal"), Loc.Get("hints.console_key"), null, "Terminal"),
        new(HintAction.Slot, HintGroup.Windows, Loc.Get("hints.nearby_slot_machine"), "U", null, nameof(SlotLauncher)),
        new(HintAction.Laws, HintGroup.Windows, Loc.Get("laws.title"), LawsKey.Name, null, nameof(ControlHintsLauncher)),
    });

    public static readonly string[] PrefKeys = BuildPrefKeys();

    public static int Count => PrefKeys.Length;

    public static string GroupName(HintGroup group) => group switch
    {
        HintGroup.Body => Loc.Get("hints.body"),
        HintGroup.World => Loc.Get("hints.world"),
        HintGroup.Fight => Loc.Get("hints.combat"),
        HintGroup.Colony => Loc.Get("hints.colony"),
        HintGroup.Windows => Loc.Get("hints.windows"),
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
        var actions = (HintAction[])System.Enum.GetValues(typeof(HintAction));
        var keys = new string[actions.Length];
        for (int i = 0; i < keys.Length; i++) keys[i] = PrefPrefix + actions[i];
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
