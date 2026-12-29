using System.Collections.Generic;
using UnityEngine.UIElements;

using TheRavine.EntityControl;
using TheRavine.Events;
using TheRavine.Inventory;
using TheRavine.ObjectControl;

// The exchange as the player sees it. It shows what the server sends while it is open and sends intent only.
public sealed class MarketPanel : WindowPanel
{
    private const float MessageSeconds = 2f;

    private EventBus _bus;
    private HudMessage _message;
    private readonly List<Button> _goods = new();
    private readonly List<Label> _goodPrices = new();
    private MarketChart _chart;
    private Label _title, _quotes, _age, _range;
    private VisualElement _details;
    private bool _expanded, _recent;
    private int _pending = -1;
    private float _received;
    [UnityEngine.SerializeField, UnityEngine.Min(1)] private float quoteLifetime = 10;

    private Label _scarcity;
    private Label _reason;
    private Label _quantityLabel;
    private Label _priceLabel;
    private Label _total;
    private Label _status;
    private VisualElement _form;
    private VisualElement _bids;
    private VisualElement _asks;
    private VisualElement _own;
    private Label _ownTitle;
    private Button _place;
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

    protected override HintAction Tab => HintAction.Market;
    protected override string SheetName => "Market";
    // A watch request over the server's budget is dropped; it is sent again until the first answer.
    protected override int RefreshMs => 1000;

    public static event System.Action Opened;

    public static bool Exists => SimulationRules.IsBound && SimulationRules.Active.EconomyEnabled && SimulationRules.Active.EconomyGoodCount > 0;

    public static void ToggleLocal()
    {
        if (Exists) Toggle<MarketPanel>();
    }

    protected override void OnOpened()
    {
        _message = new HudMessage();
        _bus = Player.GetEntityComponent<EventBusComponent>().EventBus;
        _bus.Subscribe<MarketViewEvent>(OnView);
        _bus.Subscribe<MarketResultEvent>(OnResult);
        _bus.Subscribe<DealViewEvent>(OnDeals);
        _bus.Subscribe<DealResultEvent>(OnDealResult);
        Select(SimulationRules.Active.GoodAt(0).objectId);
        Opened?.Invoke();
    }

    protected override void Refresh()
    {
        if (_tab >= 0)
        {
            if (!_deals.HasPacket) Player.RequestDealView(_tab, true);
        }
        else if (_packet == null) Player.RequestMarketWatch(_good);
        else
        {
            ShowForm();
            if (Stale) Player.RequestMarketWatch(_good);
        }
    }

    // Only the open tab is watched.
    private void ShowTab(int tab)
    {
        if (tab == _tab) return;
        if (_tab >= 0 && tab < 0) Player.RequestDealView(-1, false);
        _tab = tab;
        for (int i = 0; i < _tabs.Count; i++) _tabs[i].EnableInClassList(SelectedClass, _tabIds[i] == tab);
        Show(_exchange, tab < 0);
        Show(_deals.Root, tab >= 0);
        if (tab < 0)
        {
            Select(_good);
            return;
        }
        Player.RequestMarketWatch(-1);
        _packet = null;
        _deals.Clear();
        Player.RequestDealView(tab, true);
    }

    private void OnDeals(AEntity entity, DealViewEvent e)
    {
        if (e.Packet == null || _tab < 0 || (int)e.Packet.Tab != _tab) return;
        SetNote(MarketView.Balance(e.Packet.Balance));
        _deals.Show(e.Packet);
    }

    private void OnDealResult(AEntity entity, DealResultEvent e)
    {
        if (_tab < 0) return;
        string refusal = _deals.Answer((DealResult)e.Result);
        if (refusal == null)
        {
            UISoundSystem.Instance?.PlayCoin();
            return;
        }
        UISoundSystem.Instance?.PlayDeny();
        _message?.Show(refusal, MessageSeconds);
    }

    protected override void OnClosing()
    {
        _bus?.Unsubscribe<MarketViewEvent>(OnView);
        _bus?.Unsubscribe<MarketResultEvent>(OnResult);
        _bus?.Unsubscribe<DealViewEvent>(OnDeals);
        _bus?.Unsubscribe<DealResultEvent>(OnDealResult);
        if (Player != null && !Player.IsDisposed)
        {
            Player.RequestMarketWatch(-1);
            if (_tab >= 0) Player.RequestDealView(-1, false);
        }
        _message?.Dispose();
        _message = null;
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
        _quotes.text = _age.text = "";
        _own.Clear();
        Show(_ownTitle, false);
        _scarcity.text = string.Empty;
        _status.text = string.Empty;
        _bids.Clear();
        _asks.Clear();
        ShowForm();
        Player.RequestMarketWatch(good);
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
        if (packet == null || _tab >= 0 || packet.Good != _good) return;
        for (int i = 0; i < _goodPrices.Count && i < packet.References.Length; i++) Set(_goodPrices[i], MarketView.Price(packet.References[i]));
        SetNote(MarketView.Balance(packet.Balance));
        ShowOwn(packet);

        _packet = packet;
        _received = UnityEngine.Time.unscaledTime;
        ShowHistory();
        int index = SimulationRules.Active.EconomyGoodIndex(_good);
        long bid = packet.Bids.Length == 0 ? 0 : packet.Bids[0].Price;
        long ask = packet.Asks.Length == 0 ? 0 : packet.Asks[0].Price;
        long trade = MarketView.LastTrade(packet.History);
        _quotes.text = Loc.Get("ui.reference") + "  " + MarketView.Price(packet.References[index]) +
            "    " + Loc.Get("ui.last") + "  " + MarketView.Price(trade) + "\n" +
            Loc.Get("market.demand") + "  " + MarketView.Price(bid) + "    " + Loc.Get("market.supply") + "  " + MarketView.Price(ask);
        _scarcity.text = MarketView.Scarcity(packet.Density, packet.Average);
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
        if ((MarketAction)e.Action == MarketAction.Order && e.ObjectId == _pending) _pending = -1;
        _status.text = GoodName(e.ObjectId) + " · " + text + (e.Filled > 0 ? " × " + e.Filled : "");
        ShowForm();
        if (!refused)
        {
            if (result == MarketResult.Filled) UISoundSystem.Instance?.PlayCoin();
            else if (result == MarketResult.Resting) UISoundSystem.Instance?.PlayConfirm();
            else if (result == MarketResult.Cancelled) UISoundSystem.Instance?.PlayClose();
            return;
        }
        UISoundSystem.Instance?.PlayDeny();
        _message?.Show(text, MessageSeconds);
    }

    private void ShowDepth(VisualElement column, DepthLevel[] levels, long scale)
    {
        column.Clear();
        if (levels.Length == 0) column.Add(TextKey("market.nobody_yet", "market__note"));
        long sum = 0;
        foreach (DepthLevel level in levels)
        {
            sum += level.Quantity;
            var row = Box("market-depth__row", column);
            Box("market-depth__bar", row).style.width = Length.Percent(MarketView.Share(sum, scale) * 100f);
            row.Add(Text(level.Price.ToString(System.Globalization.CultureInfo.InvariantCulture), "market-depth__number"));
            row.Add(Text(level.Quantity.ToString(System.Globalization.CultureInfo.InvariantCulture), "market-depth__number"));
        }
    }

    private void ShowOwn(MarketPacket packet)
    {
        _own.Clear();
        Show(_ownTitle, packet.Own.Length > 0 && _expanded);
        bool open = packet.Trade == MarketResult.Resting;
        foreach (OwnLot lot in packet.Own)
        {
            var row = new VisualElement();
            row.AddToClassList("market-own__row");
            row.Add(Text(MarketView.LotText(in lot, GoodName(lot.Good)), "market-own__text"));
            int id = lot.Id;
            var cancel = PressKey("menu.cancel", () => Player.RequestMarketCancel(id));
            cancel.SetEnabled(open);
            row.Add(cancel);
            _own.Add(row);
        }
    }

    private bool Stale => UnityEngine.Time.unscaledTime - _received > quoteLifetime;

    private void ShowHistory()
    {
        if (_packet == null) return;
        var history = _packet.History;
        if (_recent && history.Length > 1) history = history[(history.Length / 2)..];
        _chart.Show(history);
        _range.text = Loc.Get("ui.buckets") + "  " + history.Length + " · ▥ " + Loc.Get("market.volume");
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
        _quantityLabel.text = _quantity.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _priceLabel.text = _price.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _total.text = MarketView.Total(_side, _quantity, _price, _packet != null ? _packet.Fee : 0f);
        _reason.text = _packet != null ? MarketView.ReadOnlyReason(state) : string.Empty;
        Show(_form, state == MarketResult.Resting);
        if (_packet != null)
        {
            bool buy = _side == OrderSide.Buy;
            var inventory = ServiceLocator.Services.TryGet(out IInventoryDrain drain) ? drain as UIInventory : null;
            int stock = inventory != null ? inventory.AvailableSound(_good) : -1;
            long depth = MarketView.VisibleVolume(_side, _price, buy ? _packet.Asks : _packet.Bids);
            _age.text = Loc.Get("ui.stock") + "  " + (stock < 0 ? "—" : stock.ToString()) + " · " +
                Loc.Get("ui.age") + "  " + (int)(UnityEngine.Time.unscaledTime - _received);
            bool valid = MarketView.Estimate(_side, _quantity, _price, _packet.Fee, out long amount, out _);
            var reason = PlayerMarket.CheckOrder(true, true, true, true, (byte)_side, (int)_quantity, _price,
                stock < 0 ? int.MaxValue : stock, _packet.Balance, !buy || inventory == null || inventory.HasRoomFor(_good, (int)_quantity), SimulationRules.Active);
            if (!valid) reason = MarketResult.BadPrice;
            else if (buy && amount > _packet.Balance) reason = MarketResult.NoMoney;
            if (state == MarketResult.Resting)
            {
                _total.text = "≈ " + _total.text + "\n" + Loc.Get("ui.liquidity") + "  " + System.Math.Min(depth, _quantity) + "/" + _quantity;
                if (valid) _total.text += "\n≈ " + Loc.Get("market.balance") + ((decimal)_packet.Balance + (buy ? -amount : amount));
                if (reason != MarketResult.Resting) _reason.text = MarketView.Refusal(reason);
                if (Stale) _reason.text = MarketView.Refusal(MarketResult.NotReady);
                if (_pending >= 0) _reason.text = Loc.Get("ui.pending");
            }
            _place.SetEnabled(!Stale && _pending < 0 && state == MarketResult.Resting && reason == MarketResult.Resting);
        }
        _place.text = _side == OrderSide.Buy ? Loc.Get("market.buy_order") : Loc.Get("market.sell_order");
    }

    private void Place()
    {
        ShowForm();
        if (_packet == null || !_place.enabledSelf) return;
        _pending = _good;
        _status.text = "";
        _place.SetEnabled(false);
        if (!Player.RequestMarketOrder(_good, _side, (int)_quantity, _price))
        {
            _pending = -1;
            ShowForm();
            string text = MarketView.Refusal(_side == OrderSide.Sell ? MarketResult.NoStock : MarketResult.NotReady);
            _status.text = text;
            UISoundSystem.Instance?.PlayDeny();
            _message?.Show(text, MessageSeconds);
        }
    }

    protected override void Build(VisualElement body)
    {
        var content = Box("market", body);
        var tabs = Box("market__tabs", content);
        AddTab(tabs, -1, DealPanelView.TabName(DealTab.Count));
        for (var tab = DealTab.Bounties; tab < DealTab.Count; tab++)
            if (DealPanelView.Enabled(tab, SimulationRules.Active)) AddTab(tabs, (int)tab, DealPanelView.TabName(tab));
        _tabs[0].AddToClassList(SelectedClass);
        // A lone tab leads nowhere.
        Show(tabs, _tabs.Count > 1);

        _exchange = Box("market__columns", content);
        BuildGoods(Scroll("market__list", _exchange).contentContainer);
        BuildGood(Scroll("market__middle", _exchange).contentContainer);
        BuildOrder(Scroll("market__side", _exchange).contentContainer);
        _exchange.RegisterCallback<GeometryChangedEvent>(e => _exchange.EnableInClassList("market--narrow", e.newRect.width < 800));

        _deals = new DealsPane(request => Player.RequestDeal(in request));
        Show(_deals.Root, false);
        content.Add(_deals.Root);
    }

    private void BuildGoods(VisualElement list)
    {
        list.Add(TextKey("market.goods", "section-title"));
        var search = UiKit.Input(list, 80);
        search.tooltip = Loc.Get("ui.find");
        search.RegisterValueChangedCallback(e =>
        {
            foreach (var row in _goods)
                Show(row, row.Q<Label>(className: "market__good-name").text.IndexOf(e.newValue.Trim(), System.StringComparison.OrdinalIgnoreCase) >= 0);
        });
        var rules = SimulationRules.Active;
        for (int i = 0; i < rules.EconomyGoodCount; i++)
        {
            int good = rules.GoodAt(i).objectId;
            var row = Press(string.Empty, () => Select(good));
            row.AddToClassList("market__good");
            var name = Text(GoodName(good), "market__good-name");
            var price = Text(string.Empty, "market__good-price");
            name.pickingMode = price.pickingMode = PickingMode.Ignore;
            if (ServiceLocator.Services.TryGet(out ObjectSystem objects))
            {
                var icon = objects.GetInfo(good)?.InventoryItemInfo?.spriteIcon;
                if (icon != null) UiKit.Add(row, new Image { sprite = icon, pickingMode = PickingMode.Ignore }, "market-icon");
            }
            row.Add(name);
            row.Add(price);
            _goods.Add(row);
            _goodPrices.Add(price);
            list.Add(row);
        }
    }

    private void BuildGood(VisualElement middle)
    {
        var head = Box("market__head", middle);
        _title = Text(string.Empty, "market__title");
        head.Add(_title);
        _scarcity = Text(string.Empty, "market__note");
        head.Add(_scarcity);
        _quotes = Sentence("", "reading");
        middle.Add(_quotes);
        _age = Sentence("", "reading");
        middle.Add(_age);
        _chart = new MarketChart();
        _chart.style.height = 84;
        middle.Add(_chart);
        middle.Add(PressKey("ui.details", () =>
        {
            _expanded = !_expanded;
            Show(_details, _expanded);
            _chart.style.height = _expanded ? 224 : 84;
            Show(_own, _expanded);
            Show(_ownTitle, _expanded && _own.childCount > 0);
        }));
        _details = Box("market-details", middle);
        Show(_details, false);
        _range = Sentence("", "reading");
        _details.Add(_range);
        _details.Add(PressKey("ui.buckets", () => { _recent = !_recent; ShowHistory(); }));
        var depth = Box("market-depth", _details);
        _bids = DepthColumn(depth, "market.demand");
        _asks = DepthColumn(depth, "market.supply");
    }

    private static VisualElement DepthColumn(VisualElement depth, string title)
    {
        var side = Box("market-depth__side", depth);
        var head = Box("market-depth__row", side);
        head.Add(TextKey(title, "market-depth__title"));
        head.Add(TextKey("market.volume_2", "market-depth__title"));
        return Box("market-depth__list", side);
    }

    private void BuildOrder(VisualElement side)
    {
        side.Add(TextKey("market.your_order", "section-title"));
        _reason = Sentence(string.Empty, "reading");
        side.Add(_reason);
        _form = Box("market-form", side);
        var sides = Box("market-form__row", _form);
        _buy = PressKey("market.buy", () => SetSide(OrderSide.Buy));
        _sell = PressKey("market.sell", () => SetSide(OrderSide.Sell));
        _buy.AddToClassList("market-form__side");
        _sell.AddToClassList("market-form__side");
        sides.Add(_buy);
        sides.Add(_sell);
        _quantityLabel = Stepper("market.volume", (direction, coarse) =>
            _quantity = MarketView.Step(_quantity, direction, coarse, 1, SimulationRules.Active.MaxOrderQuantity));
        _priceLabel = Stepper("ui.limit", (direction, coarse) =>
            _price = MarketView.Step(_price, direction, coarse, 1, SimulationRules.Active.MaxOrderPrice));
        _total = Text(string.Empty, "market-form__total");
        _form.Add(_total);
        _place = Press(string.Empty, Place);
        UiKit.MarkAction(_place);
        _form.Add(_place);
        _status = Sentence(string.Empty, "reading");
        _status.AddToClassList("market__status");
        side.Add(_status);
        _ownTitle = TextKey("market.your_orders", "section-title");
        Show(_ownTitle, false);
        side.Add(_ownTitle);
        _own = Box("market-own", side);
        Show(_own, false);
    }

    private void AddTab(VisualElement row, int tab, string name)
    {
        var button = Press(name, () => ShowTab(tab));
        _tabs.Add(button);
        _tabIds.Add(tab);
        row.Add(button);
    }

    // A value with a button on each side; a held Shift takes the coarse step.
    private Label Stepper(string name, System.Action<int, bool> change)
    {
        var row = Box("market-form__row", _form);
        row.Add(TextKey(name, "market-form__name"));
        row.Add(StepButton("-", -1, change));
        var value = Text(string.Empty, "market-form__value");
        row.Add(value);
        row.Add(StepButton("+", 1, change));
        return value;
    }

    private Button StepButton(string text, int direction, System.Action<int, bool> change)
    {
        var button = new Button { text = text, enableRichText = false };
        button.AddToClassList("button");
        button.AddToClassList("market-form__step");
        button.clickable.clickedWithEventInfo += e =>
        {
            change(direction, e is IPointerEvent pointer && pointer.shiftKey);
            ShowForm();
        };
        return button;
    }

    public static string GoodName(int objectId)
    {
        var item = ServiceLocator.Services.TryGet(out ObjectSystem objects) ? objects.GetInfo(objectId)?.InventoryItemInfo : null;
        if (item == null) return "#" + objectId;
        return string.IsNullOrEmpty(item.title) ? item.id : item.title;
    }
}
