using LitMotion;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

using TheRavine.EntityControl;
using TheRavine.Events;
using TheRavine.ObjectControl;

// The window of the slot machine the body stands at. The server rolls and pays; here its answer is only shown.
public sealed class SlotPanel : WindowPanel
{
    private const int StepMs = 16;
    private const float ShiftPixels = 8f;
    private const float TurningOpacity = 0.4f;
    // One press of a key can reach both the button and the action.
    private const float PressGapSeconds = 0.1f;
    private const int PayColumns = SlotLaw.Reels - SlotLaw.MinRun + 1;

    private EventBus _bus;
    private InputAction _press;
    private SlotSpin _spin;
    private SlotSet _set;
    private Sprite[] _icons;
    private IVisualElementScheduledItem _ticker;
    private readonly VisualElement[] _strips = new VisualElement[SlotLaw.Reels];
    private readonly VisualElement[] _cells = new VisualElement[SlotLaw.Cells];
    private readonly Image[] _images = new Image[SlotLaw.Cells];
    private readonly int[] _drawn = new int[SlotLaw.Cells];
    private readonly MotionHandle[] _motions = new MotionHandle[SlotLaw.Reels];
    private readonly Button[] _lineButtons = new Button[SlotView.LineChoices.Length];
    private readonly Label[] _pays = new Label[SlotLaw.Symbols * PayColumns];
    private SlotLines _line;
    private Label _outcome;
    private Label _coinsLabel;
    private Label _cost;
    private Button _spinButton;
    private Label _reason;
    private Label _balanceLabel;
    private Label _houseLabel;
    private Label _coverLabel;

    private int _lines = 1;
    private int _coins = 1;
    private long _cell;
    private byte _level;
    private bool _known;
    private long _balance;
    private long _maxCost;
    // The answer of the spin on the screen; its money is told when the last grid stands.
    private SlotPacket _answer;
    private long _paid;
    private double _readyAt;
    private bool _wasWorking;
    private bool _refocus = true;
    private float _skippedAt = -1f;

    protected override HintAction Tab => HintAction.Slot;
    protected override string SheetName => "Slot";
    // A request over the server's budget is refused; it is sent again until the first answer.
    protected override int RefreshMs => 1000;

    public static event System.Action Opened;

    public static bool HasPlayer => TryGetLocal(out _);
    public static bool IsNear => TryGetLocal(out PlayerEntity player) && player.TryFindSlotMachine(out _, out _);
    public static bool IsAllowed => SimulationRules.IsBound && SimulationRules.Active.CasinoEnabled && SimulationRules.Active.EconomyEnabled;
    // Looks for a machine: asked when a window opens, never per frame.
    public static bool Exists => IsAllowed && IsNear;

    public static void ToggleLocal() => Toggle<SlotPanel>();

    private bool IsWorking => _spin.IsTurning || SimulationClock.TimeD < _readyAt;

    protected override void OnOpened()
    {
        _bus = Player.GetEntityComponent<EventBusComponent>().EventBus;
        _bus.Subscribe<CasinoResultEvent>(OnAnswer);
        _press = new InputAction("SlotPress", InputActionType.Button, "<Keyboard>/space");
        _press.AddBinding("<Keyboard>/enter");
        _press.AddBinding("<Keyboard>/numpadEnter");
        _press.performed += OnPress;
        _press.Enable();
        Opened?.Invoke();
    }

    protected override void OnClosing()
    {
        _bus?.Unsubscribe<CasinoResultEvent>(OnAnswer);
        if (_press != null)
        {
            _press.performed -= OnPress;
            _press.Dispose();
            _press = null;
        }
        _ticker?.Pause();
        _spin?.Stop();
        for (int reel = 0; reel < SlotLaw.Reels; reel++) _motions[reel].TryCancel();
    }

    protected override void Refresh()
    {
        if (!Player.TryFindSlotMachine(out long cell, out byte level) || !IsAllowed)
        {
            Close();
            return;
        }
        if (cell != _cell || level != _level) _known = false;
        _cell = cell;
        _level = level;
        if (!_known && !_spin.IsTurning) Player.RequestCasino(CasinoVerb.Info, _cell, _level, _lines, _coins);
    }

    private void OnAnswer(AEntity entity, CasinoResultEvent e)
    {
        SlotPacket packet = e.Packet;
        if (packet == null) return;
        if (SlotView.Closes(packet.Result))
        {
            UISoundSystem.Instance?.PlayDeny();
            Close();
            return;
        }
        if (packet.Verb == CasinoVerb.Info)
        {
            if (_spin.IsTurning) return;
            if (packet.Result == CasinoResult.Ok) Take(packet);
            else Set(_reason, SlotView.Refusal(packet.Result));
            return;
        }
        if (packet.Result == CasinoResult.Ok)
        {
            _answer = packet;
            _readyAt = SimulationClock.TimeD + SimulationRules.Active.SlotSpinSeconds;
            Show(_spin.Answer(Time.unscaledTimeAsDouble, packet.Grids));
            _ticker.Resume();
            return;
        }
        Show(_spin.Stop());
        Take(packet);
        Refuse(SlotView.Refusal(packet.Result));
    }

    private void Take(SlotPacket packet)
    {
        if (SlotView.TellsHouse(packet.Result))
        {
            _known = true;
            _balance = packet.Balance;
            _maxCost = packet.MaxCost;
            Set(_houseLabel, SlotView.House(packet.HouseColony));
        }
        ShowForm();
    }

    private void Refuse(string text)
    {
        Set(_outcome, text);
        UISoundSystem.Instance?.PlayDeny();
    }

    private void Spin()
    {
        if (_spin.IsTurning || !_spinButton.enabledSelf || Time.unscaledTime - _skippedAt < PressGapSeconds) return;
        _paid = SlotLaw.Cost(_lines, _coins);
        _spin.Begin(Time.unscaledTimeAsDouble, _lines);
        Set(_outcome, string.Empty);
        Show(SlotEvent.Grid | SlotEvent.Line);
        _ticker.Resume();
        // Last: a host is answered inside the request.
        if (Player.RequestCasino(CasinoVerb.Spin, _cell, _level, _lines, _coins))
        {
            UISoundSystem.Instance?.PlayCoin();
            return;
        }
        Show(_spin.Stop());
        Refuse(SlotView.Refusal(CasinoResult.NotReady));
    }

    private void OnPress(InputAction.CallbackContext context)
    {
        if (!TrySkip() && _spinButton.focusController?.focusedElement == _spinButton) Spin();
    }

    // Lines that take turns are cut short only while no next spin is offered.
    private bool TrySkip()
    {
        if (_spin.Phase is SlotPhase.Rest or SlotPhase.Waiting || _spin.Phase == SlotPhase.Lines && !IsWorking) return false;
        _skippedAt = Time.unscaledTime;
        Show(_spin.Skip());
        return true;
    }

    private void Animate()
    {
        if (!IsOpen) return;
        SlotEvent changed = _spin.Step(Time.unscaledTimeAsDouble);
        if (changed != SlotEvent.None) Show(changed);
        else if (_spin.IsTurning) DrawIcons();
        if (IsWorking != _wasWorking) ShowForm();
        if (_spin.Phase == SlotPhase.Rest && !_wasWorking) _ticker.Pause();
    }

    // Draws what a step of the spin changed.
    private void Show(SlotEvent changed)
    {
        if (changed == SlotEvent.None) return;
        if ((changed & SlotEvent.Grid) != 0) DrawGrid();
        else if ((changed & SlotEvent.Reel) != 0) SettleReel(_spin.Settled - 1);
        DrawIcons();
        if ((changed & SlotEvent.Line) != 0) DrawLine();
        if ((changed & SlotEvent.Stood) != 0) Tell();
        else if ((changed & SlotEvent.NoAnswer) != 0)
        {
            // The spin may have been paid: the money is asked for again.
            _known = false;
            Refuse(SlotView.NoAnswer);
        }
        else if (_spin.Phase == SlotPhase.Standing && _spin.Game == 0)
        {
            Set(_outcome, SlotView.Free(_spin.Games - 1));
            if ((changed & SlotEvent.Reel) != 0) UISoundSystem.Instance?.PlaySuccess();
        }
        else if (_spin.IsTurning && _spin.Game > 0) Set(_outcome, SlotView.FreeGame(_spin.Game, _spin.Games - 1));
        if (_wasWorking != IsWorking) ShowForm();
    }

    private void Tell()
    {
        if (_answer == null) return;
        Set(_outcome, SlotView.Outcome(_answer.Win, _paid, _spin.Games - 1));
        // A win below the cost is a loss and stays silent.
        if (_answer.Win > _paid) UISoundSystem.Instance?.PlayReward();
        Take(_answer);
        _answer = null;
    }

    private void DrawGrid()
    {
        for (int reel = 0; reel < SlotLaw.Reels; reel++)
        {
            _motions[reel].TryCancel();
            Place(_strips[reel], reel < _spin.Settled ? 1f : 0f, 0f);
        }
    }

    private void SettleReel(int reel)
    {
        // Several reels settle in one step after a long frame.
        for (int i = 0; i < reel; i++)
            if (!_motions[i].IsActive()) Place(_strips[i], 1f, 0f);
        _motions[reel].TryCancel();
        _motions[reel] = LMotion.Create(0f, 1f, SlotSpin.ReelSeconds)
            .WithEase(Ease.OutCubic)
            .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
            .Bind(_strips[reel], static (t, strip) => Place(strip, t, (t - 1f) * ShiftPixels));
        // The reels of a free game are too quick for a sound of each.
        if (_spin.Game == 0 || reel == SlotLaw.Reels - 1) UISoundSystem.Instance?.PlayClick();
    }

    private static void Place(VisualElement strip, float settled, float shift)
    {
        strip.style.opacity = Mathf.Lerp(TurningOpacity, 1f, settled);
        strip.style.translate = new Translate(0f, shift);
    }

    private void DrawIcons()
    {
        double now = Time.unscaledTimeAsDouble;
        for (int cell = 0; cell < SlotLaw.Cells; cell++)
        {
            int symbol = _spin.SymbolAt(cell, now);
            if (_drawn[cell] == symbol) continue;
            _drawn[cell] = symbol;
            _images[cell].sprite = _icons[symbol];
        }
    }

    private void DrawLine()
    {
        int line = _spin.Line, run = _spin.Run;
        _line.Show(line, run);
        for (int cell = 0; cell < SlotLaw.Cells; cell++)
        {
            int reel = cell % SlotLaw.Reels;
            _cells[cell].EnableInClassList("slot-cell--won", line >= 0 && reel < run && SlotLaw.CellOf(line, reel) == cell);
        }
    }

    private void ShowForm()
    {
        long cost = SlotLaw.Cost(_lines, _coins);
        _wasWorking = IsWorking;
        for (int i = 0; i < _lineButtons.Length; i++) _lineButtons[i].EnableInClassList(SelectedClass, SlotView.LineChoices[i] == _lines);
        Set(_coinsLabel, _coins.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Set(_cost, cost.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (_known)
        {
            Set(_balanceLabel, _balance.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Set(_coverLabel, _maxCost.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        string reason = _known ? SlotView.Reason(cost, _balance, _maxCost, _wasWorking) : string.Empty;
        Set(_reason, reason);
        OfferSpin(_known && reason.Length == 0);
        for (int s = 0; s < _set.Symbols.Length; s++)
            for (int k = 0; k < PayColumns; k++)
                if (_pays[s * PayColumns + k] != null)
                    Set(_pays[s * PayColumns + k], SlotView.Pay(in _set.Symbols[s], SlotLaw.MinRun + k, _coins).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    // A disabled button lets the focus go; it comes back with the next spin unless another element took it.
    private void OfferSpin(bool offered)
    {
        if (_spinButton.enabledSelf != offered)
        {
            if (!offered) _refocus |= _spinButton.focusController?.focusedElement == _spinButton;
            _spinButton.SetEnabled(offered);
        }
        if (!offered || !_refocus) return;
        _refocus = false;
        Focusable focused = _spinButton.focusController?.focusedElement;
        if (focused == null || focused == _spinButton) _spinButton.Focus();
    }

    protected override void Build(VisualElement body)
    {
        _set = SimulationRules.Active.Slot;
        _spin = new SlotSpin(in _set);
        _icons = new Sprite[_set.Symbols.Length];
        ServiceLocator.Services.TryGet(out ObjectSystem objects);
        for (int s = 0; s < _icons.Length; s++)
        {
            var item = objects != null ? objects.GetInfo(_set.Symbols[s].objectId)?.InventoryItemInfo : null;
            if (item != null) _icons[s] = item.spriteIcon;
        }

        var content = Box("slot", body);
        content.RegisterCallback<PointerDownEvent>(_ => TrySkip(), TrickleDown.TrickleDown);
        BuildGrid(Box("slot__main", content));
        var side = Box("slot__side", content);
        BuildForm(side);
        BuildPays(side);
        _ticker = content.schedule.Execute(Animate).Every(StepMs);
        _ticker.Pause();
        ShowForm();
    }

    private void BuildGrid(VisualElement main)
    {
        var grid = Box("slot-grid", main);
        for (int reel = 0; reel < SlotLaw.Reels; reel++)
        {
            var column = Box("slot-reel", grid);
            for (int row = 0; row < SlotLaw.Rows; row++) _cells[row * SlotLaw.Reels + reel] = Box("slot-cell", column);
            _strips[reel] = Box("slot-reel__strip", column);
            for (int row = 0; row < SlotLaw.Rows; row++)
            {
                int cell = row * SlotLaw.Reels + reel;
                _images[cell] = Icon("slot-cell__icon", null, Box("slot-cell__place", _strips[reel]));
                _drawn[cell] = -1;
            }
        }
        _line = new SlotLines();
        grid.Add(_line);
        DrawIcons();
        _outcome = Text(string.Empty, "slot__outcome");
        main.Add(_outcome);
        main.Add(Sentence(SlotView.ReturnText(in _set), "reading"));
    }

    private void BuildForm(VisualElement side)
    {
        var lines = Row("slot.lines", side);
        for (int i = 0; i < _lineButtons.Length; i++)
        {
            int choice = SlotView.LineChoices[i];
            _lineButtons[i] = Press(choice.ToString(System.Globalization.CultureInfo.InvariantCulture), () =>
            {
                _lines = choice;
                ShowForm();
            });
            _lineButtons[i].AddToClassList("slot-form__choice");
            lines.Add(_lineButtons[i]);
        }

        var coins = Row("slot.coins_per_line", side);
        coins.Add(StepButton("-", -1));
        _coinsLabel = Text(string.Empty, "slot-form__coins");
        coins.Add(_coinsLabel);
        coins.Add(StepButton("+", 1));
        _cost = Value("slot.bet", side);

        var act = Box("slot-form__act", side);
        _spinButton = PressKey("slot.spin", Spin);
        _spinButton.AddToClassList("slot-form__spin");
        act.Add(_spinButton);
        _reason = Text(string.Empty, "slot-form__reason");
        act.Add(_reason);

        _balanceLabel = Value("slot.balance", side);
        _houseLabel = Value("slot.bank", side);
        _coverLabel = Value("slot.bet_limit", side);
    }

    private void BuildPays(VisualElement side)
    {
        var head = Box("slot-pay", side);
        head.AddToClassList("slot-pay--head");
        head.Add(TextKey("slot.payouts_per_row", "slot-pay__title"));
        for (int run = SlotLaw.MinRun; run <= SlotLaw.Reels; run++) head.Add(Text(run.ToString(System.Globalization.CultureInfo.InvariantCulture), "slot-pay__number"));

        for (int s = 0; s < _set.Symbols.Length; s++)
        {
            var row = Box("slot-pay", side);
            Icon("slot-pay__icon", _icons[s], row);
            row.Add(Text(MarketPanel.GoodName(_set.Symbols[s].objectId), "slot-pay__name"));
            SlotRole role = _set.Symbols[s].role;
            if (role != SlotRole.Plain)
            {
                row.Add(Text(SlotView.RoleText(role, in _set), "slot-pay__role"));
                continue;
            }
            for (int k = 0; k < PayColumns; k++)
            {
                _pays[s * PayColumns + k] = Text(string.Empty, "slot-pay__number");
                row.Add(_pays[s * PayColumns + k]);
            }
        }
    }

    private static VisualElement Row(string name, VisualElement side)
    {
        var row = Box("slot-form__row", side);
        row.Add(TextKey(name, "slot-form__name"));
        return row;
    }

    private static Label Value(string name, VisualElement side)
    {
        var value = Text("—", "slot-form__value");
        Row(name, side).Add(value);
        return value;
    }

    // A held Shift takes the coarse step, as in the exchange.
    private Button StepButton(string text, int direction)
    {
        var button = Press(text, null);
        button.AddToClassList("slot-form__choice");
        button.clickable.clickedWithEventInfo += e =>
        {
            _coins = (int)MarketView.Step(_coins, direction, e is IPointerEvent { shiftKey: true }, 1, _set.MaxCoins);
            ShowForm();
        };
        return button;
    }

    private static Image Icon(string style, Sprite sprite, VisualElement parent)
    {
        var image = new Image { sprite = sprite, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
        image.AddToClassList(style);
        parent.Add(image);
        return image;
    }
}
