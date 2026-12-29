using System;
using UnityEngine;
using UnityEngine.UIElements;

using TheRavine.Base;
using TheRavine.EntityControl;

// A short line above the hotbar for each act of the fight that is not ready yet. With everything ready nothing shows and nothing runs.
public sealed class RecoveryPanel : MonoBehaviour
{
    private const int StepMs = 16;
    private const int PanelSortingOrder = 10;
    private const int RowCount = 3;

    [SerializeField] private PanelSettings panelSettings;

    private PanelSettings _fallbackSettings;
    private ThemeStyleSheet _fallbackTheme;
    private readonly Row[] _rows = new Row[RowCount];
    private VisualElement _box;
    private IVisualElementScheduledItem _step;

    public bool IsOpen { get; private set; }

    public static RecoveryPanel Create()
    {
        var created = new GameObject("RecoveryPanel");
        created.SetActive(false);
        return created.AddComponent<RecoveryPanel>();
    }

    public void Open()
    {
        if (IsOpen) return;
        var document = gameObject.AddComponent<UIDocument>();
        if (panelSettings == null) panelSettings = _fallbackSettings = UiStyle.CreateSettings(PanelSortingOrder, out _fallbackTheme);
        document.panelSettings = panelSettings;
        gameObject.SetActive(true);

        VisualElement root = document.rootVisualElement;
        UiFocus.GameplayOnly(root);
        UiStyle.Apply(root, "Recovery");
        root.pickingMode = PickingMode.Ignore;
        _box = NewBox("recovery", root);
        _rows[0] = new Row(UiElement.StrikeRecovery, "fight.strike", "recovery-fill--strike", _box);
        _rows[1] = new Row(UiElement.BlockRecovery, "fight.block", "recovery-fill--block", _box);
        _rows[2] = new Row(UiElement.DodgeRecovery, "fight.dodge", "recovery-fill--dodge", _box);
        _step = _box.schedule.Execute(Step).Every(StepMs);
        _step.Pause();
        _box.style.display = DisplayStyle.None;
        IsOpen = true;
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _step.Pause();
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    public void Begin(FightAct act, float seconds, bool refused)
    {
        if (!IsOpen) return;
        UiElement element = PlayerFight.RecoveryOf(act);
        for (int i = 0; i < _rows.Length; i++)
        {
            if (_rows[i].Element != element) continue;
            if (!refused) _rows[i].Queue(false);
            _rows[i].Clock.Set(Time.timeAsDouble, seconds, refused);
        }
        _box.style.display = DisplayStyle.Flex;
        _step.Resume();
        Step();
    }

    // A blow let go too early falls at the end of the wait.
    public void Wait(FightAct act, float seconds)
    {
        if (!IsOpen) return;
        UiElement element = PlayerFight.RecoveryOf(act);
        for (int i = 0; i < _rows.Length; i++)
            if (_rows[i].Element == element) _rows[i].Queue(seconds > 0f);
        if (seconds > 0f) Begin(act, seconds, true);
    }

    public void Clear()
    {
        if (!IsOpen) return;
        for (int i = 0; i < _rows.Length; i++) _rows[i].Clock = default;
        Step();
    }

    private void OnDestroy()
    {
        if (_fallbackSettings != null) Destroy(_fallbackSettings);
        if (_fallbackTheme != null) Destroy(_fallbackTheme);
    }

    private void Step()
    {
        double now = Time.timeAsDouble;
        bool any = false;
        for (int i = 0; i < _rows.Length; i++) any |= _rows[i].Apply(now);
        if (any) return;
        _box.style.display = DisplayStyle.None;
        _step.Pause();
    }

    private static VisualElement NewBox(string style, VisualElement parent)
    {
        var box = new VisualElement { pickingMode = PickingMode.Ignore };
        box.AddToClassList(style);
        parent.Add(box);
        return box;
    }

    private sealed class Row
    {
        private const float Width = 96f, Height = 32f, Gap = 4f;

        public readonly UiElement Element;
        public RecoveryClock Clock;
        private readonly VisualElement _root;
        private readonly string _title;
        private readonly Label _name;
        private readonly VisualElement _fill;
        private readonly Label _number;
        private bool _shown = true;
        private int _tenths = -1;
        private int _revision = -1;

        public Row(UiElement element, string name, string tone, VisualElement parent)
        {
            Element = element;
            _root = NewBox("recovery-row", parent);
            VisualElement head = NewBox("recovery-head", _root);
            _title = name;
            _name = NewLabel("", "recovery-name");
            Loc.Watch(_name, RefreshTitle);
            head.Add(_name);
            _number = NewLabel(string.Empty, "recovery-number");
            head.Add(_number);
            _fill = NewBox("recovery-fill", NewBox("recovery-track", _root));
            _fill.AddToClassList(tone);
            _fill.style.transformOrigin = new TransformOrigin(Length.Percent(0f), Length.Percent(50f));
        }

        private bool _waiting;

        public void Queue(bool waits)
        {
            _waiting = waits;
            RefreshTitle();
        }

        private void RefreshTitle()
        {
            string title = Loc.Get(_title);
            UiKit.Set(_name, _waiting ? string.Concat(Loc.Get("fight.next"), title.ToLowerInvariant()) : title);
        }

        // False when there is nothing to wait for.
        public bool Apply(double now)
        {
            UiElementState state = UiElements.State;
            bool shown = Clock.IsRunning(now) && state.IsOn(Element, UiPlace.Screen);
            if (shown != _shown)
            {
                _shown = shown;
                _root.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
                if (!shown) Queue(false);
            }
            if (!shown) return false;

            if (_revision != state.Revision)
            {
                _revision = state.Revision;
                UiLook look = state.Look(Element);
                _root.style.opacity = look.Opacity;
                UiStyle.Resize(_root, look.Scale, Width, Height, 50f, Gap);
            }
            _fill.style.scale = new Scale(new Vector3(Clock.Share(now), 1f, 1f));
            int tenths = (int)Math.Ceiling(Clock.Left(now) * 10f);
            if (tenths == _tenths) return true;
            _tenths = tenths;
            _number.text = TenthsText(tenths);
            return true;
        }

        private static string TenthsText(int tenths) => string.Concat((tenths / 10).ToString(System.Globalization.CultureInfo.InvariantCulture), ".", (tenths % 10).ToString(System.Globalization.CultureInfo.InvariantCulture));

        private static Label NewLabel(string text, string style)
        {
            var label = new Label(text) { enableRichText = false, pickingMode = PickingMode.Ignore };
            label.AddToClassList(style);
            return label;
        }
    }
}
