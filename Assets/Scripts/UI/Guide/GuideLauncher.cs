using UnityEngine;

using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.Events;
using TheRavine.Inventory;

// Owns the guide of the local player: its learned topics, the panel and the results that teach a topic.
public sealed class GuideLauncher : MonoBehaviour
{
    [SerializeField] private GuideSettings settings = GuideSettings.Default;

    private GuidePanel _panel;
    private PlayerEntity _player;
    private EventBus _bus;

    public GuideState State { get; private set; }

    public static void Ensure()
    {
        if (FindAnyObjectByType<GuideLauncher>() != null) return;

        var root = new GameObject("GuideLauncher");
        DontDestroyOnLoad(root);
        root.AddComponent<GuideLauncher>();
    }

    private void Awake()
    {
        State = new GuideState(PlayerPrefsIntStore.Instance);
        State.Learned += OnTopicLearned;
        SkillGraphPanel.Opened += OnSkillsOpened;
        ColonyBoardPanel.Opened += OnBoardOpened;
        ChroniclePanel.Opened += OnChronicleOpened;
        MarketPanel.Opened += OnMarketOpened;
        SlotPanel.Opened += OnSlotOpened;
        ServiceLocator.Players.PlayerRegistered += OnPlayerRegistered;
        ServiceLocator.Players.PlayerUnregistered += OnPlayerUnregistered;

        var players = ServiceLocator.Players.GetAllPlayers();
        for (int i = 0; i < players.Count; i++) OnPlayerRegistered(players[i]);
    }

    private void OnDestroy()
    {
        Unbind();
        if (State != null) State.Learned -= OnTopicLearned;
        SkillGraphPanel.Opened -= OnSkillsOpened;
        ColonyBoardPanel.Opened -= OnBoardOpened;
        ChroniclePanel.Opened -= OnChronicleOpened;
        MarketPanel.Opened -= OnMarketOpened;
        SlotPanel.Opened -= OnSlotOpened;
        ServiceLocator.Players.PlayerRegistered -= OnPlayerRegistered;
        ServiceLocator.Players.PlayerUnregistered -= OnPlayerUnregistered;
    }

    private void OnPlayerRegistered(AEntity registered)
    {
        if (_player != null || registered is not PlayerEntity player || player.IsDisposed) return;
        if (!WorldAuthority.TryGetLocalClientId(out ulong localId) || player.GetEntityComponent<MainComponent>()?.GetClientID() != localId) return;

        _player = player;
        _bus = player.GetEntityComponent<EventBusComponent>()?.EventBus;
        if (_bus != null)
        {
            _bus.Subscribe<PickUpResultEvent>(OnPickUp);
            _bus.Subscribe<EatResultEvent>(OnEat);
            _bus.Subscribe<ForageResultEvent>(OnForage);
            _bus.Subscribe<FightResultEvent>(OnFight);
            _bus.Subscribe<DepositResultEvent>(OnDeposit);
            _bus.Subscribe<BuildResultEvent>(OnBuild);
            _bus.Subscribe<RestResultEvent>(OnRest);
            _bus.Subscribe<CourtResultEvent>(OnCourt);
        }
        _panel = GuidePanel.Create();
        _panel.Open(State, _player, in settings);
    }

    private void OnPlayerUnregistered(AEntity unregistered)
    {
        if (ReferenceEquals(_player, unregistered)) Unbind();
    }

    private void Unbind()
    {
        if (_bus != null)
        {
            _bus.Unsubscribe<PickUpResultEvent>(OnPickUp);
            _bus.Unsubscribe<EatResultEvent>(OnEat);
            _bus.Unsubscribe<ForageResultEvent>(OnForage);
            _bus.Unsubscribe<FightResultEvent>(OnFight);
            _bus.Unsubscribe<DepositResultEvent>(OnDeposit);
            _bus.Unsubscribe<BuildResultEvent>(OnBuild);
            _bus.Unsubscribe<RestResultEvent>(OnRest);
            _bus.Unsubscribe<CourtResultEvent>(OnCourt);
            _bus = null;
        }
        if (_panel != null) _panel.Close();
        _panel = null;
        _player = null;
    }

    private void OnTopicLearned(GuideTopic topic) => UISoundSystem.Instance?.PlaySuccess();

    private void OnSkillsOpened() => State.Learn(GuideTopic.Skills);

    private void OnBoardOpened() => State.Learn(GuideTopic.Board);

    private void OnChronicleOpened() => State.Learn(GuideTopic.Chronicle);

    // Opened far from a terminal the window teaches nothing about it.
    private void OnMarketOpened()
    {
        if (_player != null && !_player.IsDisposed && _player.AtMarketTerminal()) State.Learn(GuideTopic.Terminal);
    }

    private void OnSlotOpened() => State.Learn(GuideTopic.SlotMachine);

    private void OnPickUp(AEntity sender, PickUpResultEvent e)
    {
        if (e.Ok) State.Learn(GuideTopic.PickUp);
    }

    private void OnEat(AEntity sender, EatResultEvent e)
    {
        if (e.Result == (byte)EatResult.Ok) State.Learn(GuideTopic.Eat);
    }

    private void OnForage(AEntity sender, ForageResultEvent e)
    {
        if (PlayerForaging.Fed((ForageResult)e.Result)) State.Learn(GuideTopic.Eat);
    }

    private void OnFight(AEntity sender, FightResultEvent e)
    {
        if (e.Result > (byte)FightResult.Escaped) return;
        State.Learn((FightAct)e.Act is FightAct.Guard or FightAct.Dodge ? GuideTopic.Guard : GuideTopic.Strike);
    }

    private void OnDeposit(AEntity sender, DepositResultEvent e)
    {
        if (e.Result == (byte)FuelDepositResult.Ok) State.Learn(GuideTopic.Deposit);
    }

    private void OnBuild(AEntity sender, BuildResultEvent e)
    {
        if (HudText.BuildIsQuiet(e.Result)) State.Learn(GuideTopic.Build);
    }

    private void OnRest(AEntity sender, RestResultEvent e)
    {
        if (e.Result == (byte)RestResult.Started) State.Learn(GuideTopic.Rest);
    }

    private void OnCourt(AEntity sender, CourtResultEvent e)
    {
        if (e.Result == (byte)CourtResult.Queued) State.Learn(GuideTopic.Court);
    }
}
