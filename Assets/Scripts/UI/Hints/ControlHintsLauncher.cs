using UnityEngine;
using UnityEngine.InputSystem;

using TheRavine.Base;
using TheRavine.UI.Hints;
using TheRavine.EntityControl;
using TheRavine.Events;
using TheRavine.Inventory;

public sealed class ControlHintsLauncher : MonoBehaviour
{
    private const string ToggleBinding = "<Keyboard>/f1";
    private const float BindRetrySeconds = 0.5f;

    private InputAction _laws;
    private InputAction _toggle;

    private ControlHintsState _state;
    private ControlHintsPanel _panel;
    private PlayerEntity _player;
    private PlayerEntity _candidate;
    private EventBus _bus;
    private readonly InputAction[] _mapActions = new InputAction[KeyHints.Count];
    private readonly string[] _keyTexts = new string[KeyHints.Count];

    public static void Ensure()
    {
        if (FindAnyObjectByType<ControlHintsLauncher>() != null) return;

        var root = new GameObject("ControlHintsLauncher");
        DontDestroyOnLoad(root);
        root.AddComponent<ControlHintsLauncher>();
    }

    // For a key whose owner is in an assembly above this one.
    public static void MarkUsed(HintAction action)
    {
        var launcher = FindAnyObjectByType<ControlHintsLauncher>();
        if (launcher != null) launcher._state.Mark(action);
    }

    private void Awake()
    {
        _state = new ControlHintsState(PlayerPrefsIntStore.Instance);
        _toggle = new InputAction("ControlHints", InputActionType.Button, ToggleBinding);
        _toggle.performed += OnToggle;
        _toggle.Enable();
        BindLaws();
        LawsKey.Changed += BindLaws;

        BodyReasonsPanel.Opened += OnBodyReadingsOpened;
        SkillGraphPanel.Opened += OnSkillsOpened;
        ColonyBoardPanel.Opened += OnBoardOpened;
        EventLogPanel.Opened += OnLogOpened;
        MarketPanel.Opened += OnMarketOpened;
        SlotPanel.Opened += OnSlotOpened;
        ChroniclePanel.Opened += OnChronicleOpened;
        ViewPanel.Opened += OnViewOpened;
        ServiceLocator.Players.PlayerRegistered += OnPlayerRegistered;
        ServiceLocator.Players.PlayerUnregistered += OnPlayerUnregistered;

        var players = ServiceLocator.Players.GetAllPlayers();
        for (int i = 0; i < players.Count; i++) OnPlayerRegistered(players[i]);
    }

    private void OnDestroy()
    {
        LawsKey.Changed -= BindLaws;
        _laws?.Dispose();
        CancelInvoke();
        Unbind();
        BodyReasonsPanel.Opened -= OnBodyReadingsOpened;
        SkillGraphPanel.Opened -= OnSkillsOpened;
        ColonyBoardPanel.Opened -= OnBoardOpened;
        EventLogPanel.Opened -= OnLogOpened;
        MarketPanel.Opened -= OnMarketOpened;
        SlotPanel.Opened -= OnSlotOpened;
        ChroniclePanel.Opened -= OnChronicleOpened;
        ViewPanel.Opened -= OnViewOpened;
        ServiceLocator.Players.PlayerRegistered -= OnPlayerRegistered;
        ServiceLocator.Players.PlayerUnregistered -= OnPlayerUnregistered;
        if (_toggle == null) return;
        _toggle.performed -= OnToggle;
        _toggle.Dispose();
    }

    private void BindLaws()
    {
        _laws?.Dispose();
        _laws = new InputAction("Laws", InputActionType.Button, "<Keyboard>/" + LawsKey.Name.ToLowerInvariant());
        _laws.performed += OnLaws;
        _laws.Enable();
        _panel?.SetKeyTexts(_keyTexts);
    }

    private static void OnLaws(InputAction.CallbackContext context) => TheRavine.UI.Laws.LawsPanel.ToggleLocal();

    private void OnToggle(InputAction.CallbackContext context)
    {
        _state.Toggle();
        _panel?.Apply();
    }

    private void OnBodyReadingsOpened() => _state.Mark(HintAction.BodyReadings);

    private void OnSkillsOpened() => _state.Mark(HintAction.Skills);

    private void OnBoardOpened() => _state.Mark(HintAction.Board);

    private void OnLogOpened() => _state.Mark(HintAction.EventLog);

    private void OnMarketOpened() => _state.Mark(HintAction.Market);

    private void OnSlotOpened() => _state.Mark(HintAction.Slot);

    private void OnChronicleOpened() => _state.Mark(HintAction.Chronicle);

    private void OnViewOpened() => _state.Mark(HintAction.View);

    private void OnPlayerRegistered(AEntity registered)
    {
        if (_player != null || registered is not PlayerEntity player || player.IsDisposed) return;
        if (!WorldAuthority.TryGetLocalClientId(out ulong localId) || player.GetEntityComponent<MainComponent>()?.GetClientID() != localId) return;

        _candidate = player;
        TryBind();
    }

    private void OnPlayerUnregistered(AEntity unregistered)
    {
        if (ReferenceEquals(_candidate, unregistered)) _candidate = null;
        if (ReferenceEquals(_player, unregistered)) Unbind();
    }

    private void TryBind()
    {
        if (_player != null || _candidate == null) return;
        if (_candidate.IsDisposed)
        {
            _candidate = null;
            return;
        }

        EventBus bus = _candidate.GetEntityComponent<EventBusComponent>()?.EventBus;
        if (bus == null)
        {
            Invoke(nameof(TryBind), BindRetrySeconds);
            return;
        }

        _player = _candidate;
        _bus = bus;
        _bus.Subscribe<PlaceEvent>(OnPlace);
        _bus.Subscribe<PickUpEvent>(OnPickUp);
        _bus.Subscribe<DepositResultEvent>(OnDeposit);
        _bus.Subscribe<ForageResultEvent>(OnForage);
        _bus.Subscribe<FightResultEvent>(OnFight);
        _bus.Subscribe<PlaceBlueprintResultEvent>(OnBlueprint);
        _bus.Subscribe<MarkResultEvent>(OnMark);
        _bus.Subscribe<BuildResultEvent>(OnBuild);
        _bus.Subscribe<RestResultEvent>(OnRest);
        _bus.Subscribe<CourtResultEvent>(OnCourt);
        BindMapActions();

        _panel = ControlHintsPanel.Create();
        _panel.Open(_state, _player, _keyTexts);
    }

    private void Unbind()
    {
        if (_bus != null)
        {
            _bus.Unsubscribe<PlaceEvent>(OnPlace);
            _bus.Unsubscribe<PickUpEvent>(OnPickUp);
            _bus.Unsubscribe<DepositResultEvent>(OnDeposit);
            _bus.Unsubscribe<ForageResultEvent>(OnForage);
            _bus.Unsubscribe<FightResultEvent>(OnFight);
            _bus.Unsubscribe<PlaceBlueprintResultEvent>(OnBlueprint);
            _bus.Unsubscribe<MarkResultEvent>(OnMark);
            _bus.Unsubscribe<BuildResultEvent>(OnBuild);
            _bus.Unsubscribe<RestResultEvent>(OnRest);
            _bus.Unsubscribe<CourtResultEvent>(OnCourt);
            _bus = null;
        }
        UnbindMapActions();
        if (_panel != null) _panel.Close();
        _panel = null;
        _player = null;
    }

    private void BindMapActions()
    {
        ServiceLocator.Services.TryGet(out ActionMapController input);
        for (int i = 0; i < KeyHints.Count; i++)
        {
            ref readonly KeyHint hint = ref KeyHints.All[i];
            _keyTexts[i] = null;
            if (!hint.FromMap || input == null) continue;

            InputAction action = input.GetActionFrom(KeyHints.GameplayMap, hint.MapAction);
            if (action == null) continue;

            action.performed += OnMapAction;
            _mapActions[i] = action;
            _keyTexts[i] = action.GetBindingDisplayString(0, InputBinding.DisplayStringOptions.DontIncludeInteractions);
        }
    }

    private void UnbindMapActions()
    {
        for (int i = 0; i < _mapActions.Length; i++)
        {
            if (_mapActions[i] == null) continue;
            _mapActions[i].performed -= OnMapAction;
            _mapActions[i] = null;
        }
    }

    private void OnMapAction(InputAction.CallbackContext context)
    {
        if (KeyHints.TryFromMapAction(context.action.name, out HintAction action)) _state.Mark(action);
    }

    private void OnPlace(AEntity sender, PlaceEvent e) => _state.Mark(HintAction.Place);

    private void OnPickUp(AEntity sender, PickUpEvent e) => _state.Mark(HintAction.PickUp);

    private void OnDeposit(AEntity sender, DepositResultEvent e)
    {
        if (e.Result == (byte)FuelDepositResult.Ok) _state.Mark(HintAction.Deposit);
    }

    private void OnForage(AEntity sender, ForageResultEvent e)
    {
        if (PlayerForaging.Fed((ForageResult)e.Result)) _state.Mark(HintAction.Eat);
    }

    private void OnFight(AEntity sender, FightResultEvent e)
    {
        if (e.Result > (byte)FightResult.Escaped) return;
        _state.Mark((FightAct)e.Act switch
        {
            FightAct.Lunge => HintAction.Lunge,
            FightAct.Guard => HintAction.Guard,
            FightAct.Dodge => HintAction.Dodge,
            _ => HintAction.Strike,
        });
    }

    private void OnBlueprint(AEntity sender, PlaceBlueprintResultEvent e)
    {
        if (e.Placed > 0) _state.Mark(HintAction.Blueprint);
    }

    private void OnMark(AEntity sender, MarkResultEvent e)
    {
        if (e.Ok) _state.Mark(HintAction.Mark);
    }

    private void OnBuild(AEntity sender, BuildResultEvent e)
    {
        if (HudText.BuildIsQuiet(e.Result)) _state.Mark(HintAction.Build);
    }

    private void OnRest(AEntity sender, RestResultEvent e)
    {
        if (e.Result == (byte)RestResult.Started) _state.Mark(HintAction.Rest);
    }

    private void OnCourt(AEntity sender, CourtResultEvent e)
    {
        if (e.Result == (byte)CourtResult.Queued) _state.Mark(HintAction.Court);
    }
}
