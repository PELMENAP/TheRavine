using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.Events;
using TheRavine.Inventory;
using TheRavine.ObjectControl;

// The exchange as the player sees it. It shows what the server sends while it is open and sends intent only.
public sealed class MarketPanel : MonoBehaviour
{
    private const int PanelSortingOrder = 100;
    private const float MessageSeconds = 2f;
    // A watch request over the server's budget is dropped; it is sent again until the first answer.
    private const int RewatchMs = 1000;
    private const string TokensPath = "UI/DesignTokens";
    private const string StyleSheetPath = "UI/Market";
    private const string BuiltinFont = "LegacyRuntime.ttf";
    private const string SelectedClass = "market-button--selected";

    [SerializeField] private PanelSettings panelSettings;

    private PanelSettings _fallbackSettings;
    private ThemeStyleSheet _fallbackTheme;
    private PlayerEntity _player;
    private EventBus _bus;
    private ActionMapController _input;
    private HudMessage _message;
    private readonly List<Button> _goods = new();
    private MarketChart _chart;
    private Label _title;
    private Label _density;
    private Label _balance;
    private Label _reason;
    private Label _quantityLabel;
    private Label _priceLabel;
    private Label _total;
    private Label _status;
    private VisualElement _form;
    private VisualElement _bids;
    private VisualElement _asks;
    private VisualElement _own;
    private Button _buy;
    private Button _sell;
    private MarketPacket _packet;
    private int _good = -1;
    private OrderSide _side;
    // Below zero the exchange is shown.
    private int _tab = -1;
    private VisualElement _exchange;
    private DealsPane _deals;
    private readonly List<Button> _tabs = new();
    private readonly List<int> _tabIds = new();
    private long _quantity = 1;
    private long _price = 1;
    private bool _resetPrice = true;

    public bool IsOpen { get; private set; }

    public static void ToggleLocal()
    {
        var existing = FindAnyObjectByType<MarketPanel>();
        if (existing != null && existing.IsOpen)
        {
            existing.Close();
            return;
        }
        SimulationRules rules = SimulationRules.Active;
        if (!rules.EconomyEnabled || rules.EconomyGoodCount == 0) return;
        if (!WorldAuthority.TryGetLocalClientId(out ulong id) || !ServiceLocator.Players.TryGetPlayerById(id, out AEntity entity) ||
            entity is not PlayerEntity player || player.IsDisposed) return;

        ServiceLocator.Services.TryGet(out ActionMapController input);
        if (input != null && !input.IsGameplayActive) return;

        var created = new GameObject("MarketPanel");
        created.SetActive(false);
        created.AddComponent<MarketPanel>().Open(player, input);
    }

    public void Open(PlayerEntity player, ActionMapController input)
    {
        if (IsOpen || player == null) return;
        _player = player;
        _input = input;

        var document = gameObject.AddComponent<UIDocument>();
        if (panelSettings == null) panelSettings = _fallbackSettings = CreateFallbackSettings();
        document.panelSettings = panelSettings;
        gameObject.SetActive(true);
        BuildTree(document.rootVisualElement);
        _message = new HudMessage();

        _bus = player.GetEntityComponent<EventBusComponent>().EventBus;
        _bus.Subscribe<MarketViewEvent>(OnView);
        _bus.Subscribe<MarketResultEvent>(OnResult);
        _bus.Subscribe<DealViewEvent>(OnDeals);
        _bus.Subscribe<DealResultEvent>(OnDealResult);

        IsOpen = true;
        if (_input != null)
        {
            _input.DisableAll();
            _input.EnableUI();
        }
        Select(SimulationRules.Active.GoodAt(0).objectId);
        document.rootVisualElement.schedule.Execute(Rewatch).Every(RewatchMs).StartingIn(RewatchMs);
    }

    private void Rewatch()
    {
        if (!IsOpen) return;
        if (_tab >= 0)
        {
            if (!_deals.HasPacket) _player.RequestDealView(_tab, true);
        }
        else if (_packet == null) _player.RequestMarketWatch(_good);
    }

    // Only the open tab is watched.
    private void ShowTab(int tab)
    {
        if (tab == _tab) return;
        if (_tab >= 0 && tab < 0) _player.RequestDealView(-1, false);
        _tab = tab;
        for (int i = 0; i < _tabs.Count; i++) _tabs[i].EnableInClassList(SelectedClass, _tabIds[i] == tab);
        _exchange.style.display = tab < 0 ? DisplayStyle.Flex : DisplayStyle.None;
        _deals.Root.style.display = tab < 0 ? DisplayStyle.None : DisplayStyle.Flex;
        if (tab < 0)
        {
            Select(_good);
            return;
        }
        _player.RequestMarketWatch(-1);
        _packet = null;
        _deals.Clear();
        _player.RequestDealView(tab, true);
    }

    private void OnDeals(AEntity entity, DealViewEvent e)
    {
        if (e.Packet == null || _tab < 0 || (int)e.Packet.Tab != _tab) return;
        _balance.text = "Balance " + e.Packet.Balance;
        _deals.Show(e.Packet);
    }

    private void OnDealResult(AEntity entity, DealResultEvent e)
    {
        if (_tab < 0) return;
        string refusal = _deals.Answer((DealResult)e.Result);
        if (refusal == null) return;
        UISoundSystem.Instance?.PlayDeny();
        _message?.Show(refusal, MessageSeconds);
    }

    public void Close()
    {
        if (!IsOpen) return;
        Release();
        _input?.SwitchToGameplay();
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    private void Release()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _bus?.Unsubscribe<MarketViewEvent>(OnView);
        _bus?.Unsubscribe<MarketResultEvent>(OnResult);
        _bus?.Unsubscribe<DealViewEvent>(OnDeals);
        _bus?.Unsubscribe<DealResultEvent>(OnDealResult);
        if (_player != null && !_player.IsDisposed)
        {
            _player.RequestMarketWatch(-1);
            if (_tab >= 0) _player.RequestDealView(-1, false);
        }
        _message?.Dispose();
        _message = null;
    }

    private void OnDestroy()
    {
        Release();
        if (_fallbackSettings != null) Destroy(_fallbackSettings);
        if (_fallbackTheme != null) Destroy(_fallbackTheme);
    }

    private PanelSettings CreateFallbackSettings()
    {
        _fallbackTheme = ScriptableObject.CreateInstance<ThemeStyleSheet>();
        var settings = ScriptableObject.CreateInstance<PanelSettings>();
        settings.themeStyleSheet = _fallbackTheme;
        settings.sortingOrder = PanelSortingOrder;
        settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
        settings.referenceResolution = new Vector2Int(1280, 720);
        settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
        settings.match = 0.5f;
        return settings;
    }

    private void Select(int good)
    {
        _good = good;
        _packet = null;
        _resetPrice = true;
        _quantity = 1;
        var rules = SimulationRules.Active;
        for (int i = 0; i < _goods.Count; i++) _goods[i].EnableInClassList(SelectedClass, rules.GoodAt(i).objectId == good);
        _title.text = GoodName(good);
        _chart.Show(null);
        _density.text = string.Empty;
        _bids.Clear();
        _asks.Clear();
        ShowForm();
        _player.RequestMarketWatch(good);
    }

    private void SetSide(OrderSide side)
    {
        _side = side;
        _resetPrice = true;
        ShowForm();
    }

    private void OnView(AEntity entity, MarketViewEvent e)
    {
        MarketPacket packet = e.Packet;
        if (packet == null) return;
        var rules = SimulationRules.Active;
        for (int i = 0; i < _goods.Count && i < packet.References.Length; i++)
            _goods[i].text = GoodName(rules.GoodAt(i).objectId) + "  " + MarketView.Price(packet.References[i]);
        _balance.text = "Balance " + packet.Balance;
        ShowOwn(packet);
        if (packet.Good != _good) return;

        _packet = packet;
        _chart.Show(packet.History);
        _density.text = MarketView.Density(packet.Density, packet.Average);
        long scale = System.Math.Max(MarketView.Total(packet.Bids), MarketView.Total(packet.Asks));
        ShowDepth(_bids, packet.Bids, scale);
        ShowDepth(_asks, packet.Asks, scale);
        ShowForm();
    }

    private void OnResult(AEntity entity, MarketResultEvent e)
    {
        var result = (MarketResult)e.Result;
        bool refused = (MarketAction)e.Action switch
        {
            MarketAction.Order => !PlayerMarket.Accepted(result),
            MarketAction.Cancel => result != MarketResult.Cancelled,
            _ => false,
        };
        string text = MarketView.Refusal(result);
        _status.text = text;
        if (!refused) return;
        UISoundSystem.Instance?.PlayDeny();
        _message?.Show(text, MessageSeconds);
    }

    private void ShowDepth(VisualElement column, DepthLevel[] levels, long scale)
    {
        column.Clear();
        long sum = 0;
        foreach (DepthLevel level in levels)
        {
            sum += level.Quantity;
            var row = new VisualElement();
            row.AddToClassList("market-depth__row");
            var bar = new VisualElement();
            bar.AddToClassList("market-depth__bar");
            bar.style.width = Length.Percent(MarketView.Share(sum, scale) * 100f);
            row.Add(bar);
            row.Add(Text(level.Price + "   " + level.Quantity, "market-depth__text"));
            column.Add(row);
        }
    }

    private void ShowOwn(MarketPacket packet)
    {
        _own.Clear();
        bool open = packet.Trade == MarketResult.Resting;
        foreach (OwnLot lot in packet.Own)
        {
            var row = new VisualElement();
            row.AddToClassList("market-own__row");
            row.Add(Text(MarketView.LotText(in lot, GoodName(lot.Good)), "market-own__text"));
            int id = lot.Id;
            var cancel = Press("Cancel", () => _player.RequestMarketCancel(id));
            cancel.SetEnabled(open);
            row.Add(cancel);
            _own.Add(row);
        }
    }

    private void ShowForm()
    {
        MarketResult state = _packet != null ? _packet.Trade : MarketResult.NotReady;
        if (_packet != null && _resetPrice)
        {
            int index = SimulationRules.Active.EconomyGoodIndex(_good);
            _price = MarketView.StartPrice(_side, _packet.Bids, _packet.Asks, index >= 0 ? _packet.References[index] : 0L);
            _resetPrice = false;
        }
        _buy.EnableInClassList(SelectedClass, _side == OrderSide.Buy);
        _sell.EnableInClassList(SelectedClass, _side == OrderSide.Sell);
        _quantityLabel.text = _quantity.ToString();
        _priceLabel.text = _price.ToString();
        _total.text = MarketView.Total(_side, _quantity, _price, _packet != null ? _packet.Fee : 0f);
        _reason.text = MarketView.ReadOnlyReason(state);
        _form.SetEnabled(state == MarketResult.Resting);
    }

    private void Place()
    {
        if (!_player.RequestMarketOrder(_good, _side, (int)_quantity, _price))
        {
            string text = MarketView.Refusal(_side == OrderSide.Sell ? MarketResult.NoStock : MarketResult.NotReady);
            _status.text = text;
            UISoundSystem.Instance?.PlayDeny();
            _message?.Show(text, MessageSeconds);
        }
    }

    private void BuildTree(VisualElement root)
    {
        var tokens = Resources.Load<StyleSheet>(TokensPath);
        if (tokens != null) root.styleSheets.Add(tokens);
        var sheet = Resources.Load<StyleSheet>(StyleSheetPath);
        if (sheet != null) root.styleSheets.Add(sheet);
        var font = Resources.GetBuiltinResource<Font>(BuiltinFont);
        if (font != null) root.style.unityFontDefinition = FontDefinition.FromFont(font);

        root.style.position = Position.Absolute;
        root.style.left = root.style.top = root.style.right = root.style.bottom = 0f;

        var shell = Box("market", root);
        var window = Box("market__window", shell);
        var header = Box("market__header", window);
        header.Add(Text("MARKET", "market__title"));
        _balance = Text(string.Empty, "market__balance");
        header.Add(_balance);
        AddTab(header, -1, DealPanelView.TabName(DealTab.Count));
        for (var tab = DealTab.Bounties; tab < DealTab.Count; tab++)
            if (DealPanelView.Enabled(tab, SimulationRules.Active)) AddTab(header, (int)tab, DealPanelView.TabName(tab));
        _tabs[0].AddToClassList(SelectedClass);
        header.Add(Press("Close", Close));

        var body = _exchange = Box("market__body", window);
        var list = Box("market__list", body);
        var rules = SimulationRules.Active;
        _goods.Clear();
        for (int i = 0; i < rules.EconomyGoodCount; i++)
        {
            int good = rules.GoodAt(i).objectId;
            var row = Press(GoodName(good), () => Select(good));
            row.AddToClassList("market__good");
            _goods.Add(row);
            list.Add(row);
        }

        var middle = Box("market__middle", body);
        _title = Text(string.Empty, "market__title");
        middle.Add(_title);
        _chart = new MarketChart();
        middle.Add(_chart);
        _density = Text(string.Empty, "market__note");
        middle.Add(_density);
        var depth = Box("market-depth", middle);
        var bidSide = Box("market-depth__side", depth);
        bidSide.Add(Text("Demand", "market__note"));
        _bids = Box("market-depth__list", bidSide);
        var askSide = Box("market-depth__side", depth);
        askSide.Add(Text("Supply", "market__note"));
        _asks = Box("market-depth__list", askSide);

        var side = Box("market__side", body);
        _reason = Text(string.Empty, "market__reason");
        side.Add(_reason);
        _form = Box("market-form", side);
        var sides = Box("market-form__row", _form);
        _buy = Press("Buy", () => SetSide(OrderSide.Buy));
        _sell = Press("Sell", () => SetSide(OrderSide.Sell));
        sides.Add(_buy);
        sides.Add(_sell);
        _quantityLabel = Stepper("Quantity", (direction, coarse) =>
            _quantity = MarketView.Step(_quantity, direction, coarse, 1, SimulationRules.Active.MaxOrderQuantity));
        _priceLabel = Stepper("Price", (direction, coarse) =>
            _price = MarketView.Step(_price, direction, coarse, 1, SimulationRules.Active.MaxOrderPrice));
        _total = Text(string.Empty, "market__note");
        _form.Add(_total);
        _form.Add(Press("Place order", Place));
        side.Add(Text("Own lots", "market__note"));
        _own = Box("market-own", side);
        _status = Text(string.Empty, "market__note");
        side.Add(_status);

        _deals = new DealsPane(request => _player.RequestDeal(in request));
        _deals.Root.style.display = DisplayStyle.None;
        window.Add(_deals.Root);
    }

    private void AddTab(VisualElement header, int tab, string name)
    {
        var button = Press(name, () => ShowTab(tab));
        _tabs.Add(button);
        _tabIds.Add(tab);
        header.Add(button);
    }

    // A value with a button on each side; a held Shift takes the coarse step.
    private Label Stepper(string name, System.Action<int, bool> change)
    {
        var row = Box("market-form__row", _form);
        row.Add(Text(name, "market-form__name"));
        row.Add(StepButton("-", -1, change));
        var value = Text(string.Empty, "market-form__value");
        row.Add(value);
        row.Add(StepButton("+", 1, change));
        return value;
    }

    private Button StepButton(string text, int direction, System.Action<int, bool> change)
    {
        var button = new Button { text = text, enableRichText = false };
        button.AddToClassList("market-button");
        button.clickable.clickedWithEventInfo += e =>
        {
            change(direction, e is IPointerEvent pointer && pointer.shiftKey);
            ShowForm();
        };
        return button;
    }

    private static Button Press(string text, System.Action action)
    {
        var button = new Button(action) { text = text, enableRichText = false };
        button.AddToClassList("market-button");
        return button;
    }

    private static Label Text(string text, string style)
    {
        var label = new Label(text) { enableRichText = false };
        label.AddToClassList(style);
        return label;
    }

    private static VisualElement Box(string style, VisualElement parent)
    {
        var box = new VisualElement();
        box.AddToClassList(style);
        parent.Add(box);
        return box;
    }

    private static string GoodName(int objectId)
    {
        var item = ServiceLocator.Services.TryGet(out ObjectSystem objects) ? objects.GetInfo(objectId)?.InventoryItemInfo : null;
        if (item == null) return "#" + objectId;
        return string.IsNullOrEmpty(item.title) ? item.id : item.title;
    }
}
