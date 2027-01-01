using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.ObjectControl;

public sealed class ControlHintsPanel : MonoBehaviour
{
    private const int RefreshMs = 250;
    private const int PanelSortingOrder = 20;
    // As in ControlHints.uss, before the size chosen by the player.
    private const float CueFontSize = 12f, CueHeight = 20f;
    private const string DoneClass = "hints-row--done";

    [SerializeField] private PanelSettings panelSettings;
    [SerializeField, Range(0f, 1f)] private float hurtBelow = 0.35f;

    private PanelSettings _fallbackSettings;
    private ThemeStyleSheet _fallbackTheme;
    private UIDocument _document;
    private VisualElement _strip;
    private VisualElement _cueRow;
    private VisualElement _list;
    private VisualElement _toggleRow;
    private Label _cueText;
    private Label _cueSuffix;
    private int _revision = -1;
    private readonly VisualElement[] _rows = new VisualElement[KeyHints.Count];
    private readonly Label[] _keys = new Label[KeyHints.Count];
    private IVisualElementScheduledItem _refresh;

    private readonly BodyReading _reading = new();
    private ControlHintsState _state;
    private PlayerEntity _player;
    private ActionMapController _input;
    private readonly bool[] _done = new bool[KeyHints.Count];
    private AmbientCues _cues = (AmbientCues)byte.MaxValue;

    public bool IsOpen { get; private set; }

    public static ControlHintsPanel Create()
    {
        var created = new GameObject("ControlHintsPanel");
        created.SetActive(false);
        return created.AddComponent<ControlHintsPanel>();
    }

    public void Open(ControlHintsState state, PlayerEntity player, string[] keyTexts)
    {
        if (IsOpen || state == null || player == null) return;
        _state = state;
        _player = player;
        ServiceLocator.Services.TryGet(out _input);

        _document = gameObject.AddComponent<UIDocument>();
        if (panelSettings == null) panelSettings = _fallbackSettings = UiStyle.CreateSettings(PanelSortingOrder, out _fallbackTheme);
        _document.panelSettings = panelSettings;
        gameObject.SetActive(true);
        BuildTree(_document.rootVisualElement);
        SetKeyTexts(keyTexts);

        IsOpen = true;
        Apply();
        Refresh();
        _refresh = _strip.schedule.Execute(Refresh).Every(RefreshMs);
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _refresh?.Pause();
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    public void Apply()
    {
        if (!IsOpen) return;
        Show(_list, _state.Visible);
        Show(_toggleRow, !_state.Visible && !_state.ToggleKnown);
        if (_state.Visible) ApplyDone();
        ApplyStrip();
    }

    public void SetKeyTexts(string[] keyTexts)
    {
        for (int i = 0; i < _keys.Length; i++)
        {
            string resolved = keyTexts != null && i < keyTexts.Length ? keyTexts[i] : null;
            string text = ControlHintsView.KeyText(in KeyHints.All[i], resolved);
            if (_keys[i].text != text) _keys[i].text = text;
        }
    }

    private void OnDestroy()
    {
        if (_fallbackSettings != null) Destroy(_fallbackSettings);
        if (_fallbackTheme != null) Destroy(_fallbackTheme);
    }

    private void BuildTree(VisualElement root)
    {
        UiFocus.GameplayOnly(root);
        UiStyle.Apply(root, "ControlHints");
        root.pickingMode = PickingMode.Ignore;

        _strip = NewBox("hints-strip");
        root.Add(_strip);

        _cueRow = NewBox("hints-cue");
        _cueText = NewLabel("hints-cue__text", string.Empty);
        _cueRow.Add(_cueText);
        _cueSuffix = NewLabel("hints-cue__suffix", AmbientCue.Suffix(KeyHints.Of(HintAction.BodyReadings).Keys));
        _cueRow.Add(_cueSuffix);
        Loc.Watch(_cueSuffix, () =>
        {
            _cues = (AmbientCues)byte.MaxValue;
            UiKit.Set(_cueSuffix, AmbientCue.Suffix(KeyHints.Of(HintAction.BodyReadings).Keys));
        });
        _strip.Add(_cueRow);
        Show(_cueRow, false);

        _toggleRow = NewBox("hints-cue");
        var toggle = NewLabel("hints-cue__suffix", "");
        Loc.Watch(toggle, () => UiKit.Set(toggle, KeyHints.ToggleKeys + "  " + KeyHints.ToggleLabel));
        _toggleRow.Add(toggle);
        _strip.Add(_toggleRow);

        _list = NewBox("hints-list");
        var left = NewBox("hints-column");
        var right = NewBox("hints-column");
        _list.Add(left);
        _list.Add(right);
        for (var group = HintGroup.Body; group < HintGroup.Count; group++) BuildGroup(group < HintGroup.Colony ? left : right, group);
        _strip.Add(_list);
        Show(_rows[(int)HintAction.Blueprint], HasBlueprints());
    }

    // The key has nothing to place while the registry lists no blueprint.
    private static bool HasBlueprints() =>
        ServiceLocator.Services.TryGet(out ObjectSystem objects) && objects.infoRegistry != null && objects.infoRegistry.HasBlueprints;

    private void BuildGroup(VisualElement column, HintGroup group)
    {
        var title = NewLabel("hints-title", "");
        Loc.Watch(title, () => UiKit.Set(title, KeyHints.GroupName(group)));
        column.Add(title);
        for (int i = 0; i < KeyHints.Count; i++)
        {
            if (KeyHints.All[i].Group != group) continue;
            _rows[i] = NewBox("hints-row");
            _keys[i] = NewLabel("hints-key", string.Empty);
            _rows[i].Add(_keys[i]);
            int index = i;
            var label = NewLabel("hints-label", "");
            Loc.Watch(label, () =>
            {
                UiKit.Set(label, ControlHintsView.LabelText(in KeyHints.All[index]));
                if (!KeyHints.All[index].FromMap) UiKit.Set(_keys[index], KeyHints.All[index].Keys);
            });
            _rows[i].Add(label);
            column.Add(_rows[i]);
        }
    }

    private static VisualElement NewBox(string className)
    {
        var box = new VisualElement();
        box.AddToClassList(className);
        box.pickingMode = PickingMode.Ignore;
        return box;
    }

    private static Label NewLabel(string className, string text)
    {
        var label = new Label(text);
        label.AddToClassList(className);
        label.enableRichText = false;
        label.pickingMode = PickingMode.Ignore;
        return label;
    }

    private void Refresh()
    {
        if (_player == null || _player.IsDisposed) return;

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.leftCtrlKey.isPressed && (_input == null || _input.IsGameplayActive))
            _state.Mark(HintAction.Sprint);

        if (_state.Visible) ApplyDone();

        _player.TryRead(_reading);
        ApplyChoices();
        AmbientCues cues = UiElements.State.IsOn(UiElement.BodyCue) ? AmbientCue.Select(in _reading, hurtBelow) : AmbientCues.None;
        if (cues != _cues)
        {
            _cues = cues;
            _cueText.text = AmbientCue.Text(cues);
            Show(_cueRow, cues != AmbientCues.None);
        }
        ApplyStrip();
    }

    // A window switched off has no row, and the cue does not name its key.
    private void ApplyChoices()
    {
        UiElementState state = UiElements.State;
        if (_revision == state.Revision) return;
        _revision = state.Revision;
        foreach (WindowTab tab in WindowTab.All) Show(_rows[(int)tab.Action], tab.IsOn);
        Show(_cueSuffix, state.IsOn(UiElement.BodyWindow));
        UiLook look = state.Look(UiElement.BodyCue);
        _cueRow.style.opacity = look.Opacity;
        _cueRow.style.fontSize = CueFontSize * look.Scale;
        _cueRow.style.height = CueHeight * look.Scale;
    }

    // An action never tried in this install stays bright, a known one is dimmed.
    private void ApplyDone()
    {
        for (int i = 0; i < _rows.Length; i++)
        {
            bool done = _state.IsDone(KeyHints.All[i].Action);
            if (done == _done[i]) continue;
            _done[i] = done;
            _rows[i].EnableInClassList(DoneClass, done);
        }
    }

    private void ApplyStrip() => Show(_strip, _state.Visible || !_state.ToggleKnown || _cues != AmbientCues.None);

    private static void Show(VisualElement element, bool shown) => element.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
}
