using UnityEngine;
using UnityEngine.UIElements;

using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.Generator;
using TheRavine.ViewControl;

public sealed class ColonyNeedsPanel : MonoBehaviour
{
    private const int RefreshMs = 250;
    private const int PanelSortingOrder = 10;
    private const float FadeSeconds = 0.12f;

    [SerializeField] private PanelSettings panelSettings;

    private PanelSettings _fallbackSettings;
    private ThemeStyleSheet _fallbackTheme;
    private UIDocument _document;
    private VisualElement _box;
    private Label _line;
    private long _key = -1;
    private IVisualElementScheduledItem _refresh;
    private TweenHandle _handle;
    private ColonyNeedsSettings _settings;
    private ColonyNeedsMarks _marks;
    private PlayerEntity _player;
    private MapGenerator _map;
    private ColonyNeedsRow _shown = ColonyNeedsRow.None;
    private bool _wanted;
    private float _opacity;
    private float _strength = 1f;
    private int _revision = -1;

    public bool IsOpen { get; private set; }

    public static ColonyNeedsPanel Create()
    {
        var created = new GameObject("ColonyNeedsPanel");
        created.SetActive(false);
        return created.AddComponent<ColonyNeedsPanel>();
    }

    public void Open(PlayerEntity player, in ColonyNeedsSettings settings)
    {
        if (IsOpen || player == null) return;
        _player = player;
        _settings = settings;

        _document = gameObject.AddComponent<UIDocument>();
        if (panelSettings == null) panelSettings = _fallbackSettings = UiStyle.CreateSettings(PanelSortingOrder, out _fallbackTheme);
        _document.panelSettings = panelSettings;
        gameObject.SetActive(true);
        BuildTree(_document.rootVisualElement);
        _marks = new ColonyNeedsMarks(in _settings);

        IsOpen = true;
        Refresh();
        _refresh = _box.schedule.Execute(Refresh).Every(RefreshMs);
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _refresh?.Pause();
        _handle.TryCancel();
        _marks?.Dispose();
        _marks = null;
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        _marks?.Dispose();
        if (_fallbackSettings != null) Destroy(_fallbackSettings);
        if (_fallbackTheme != null) Destroy(_fallbackTheme);
    }

    private void BuildTree(VisualElement root)
    {
        UiFocus.GameplayOnly(root);
        UiStyle.Apply(root, "ColonyNeeds");
        root.pickingMode = PickingMode.Ignore;

        _box = new VisualElement { pickingMode = PickingMode.Ignore };
        _box.AddToClassList("needs");
        _box.style.bottom = _settings.BottomOffset;
        _box.style.display = DisplayStyle.None;
        _box.style.opacity = 0f;
        root.Add(_box);

        var title = new Label { pickingMode = PickingMode.Ignore };
        Loc.Bind(title, "body.colony");
        Loc.Watch(title, () => _key = -1);
        title.AddToClassList("needs__title");
        _box.Add(title);
        _line = new Label(string.Empty) { enableRichText = false, pickingMode = PickingMode.Ignore };
        _line.AddToClassList("needs__line");
        _box.Add(_line);
    }

    private void Refresh()
    {
        if (_player == null || _player.IsDisposed) return;

        UiElementState state = UiElements.State;
        if (_revision != state.Revision)
        {
            _revision = state.Revision;
            UiLook look = state.Look(UiElement.ColonyNeeds);
            _strength = look.Opacity;
            _box.style.transformOrigin = new TransformOrigin(Length.Percent(100f), Length.Percent(100f));
            _box.style.scale = new Scale(new Vector3(look.Scale, look.Scale, 1f));
            SetOpacity(_opacity);
        }
        if (!UiFocus.Free || ChargePanel.InCombat || !state.IsOn(UiElement.ColonyNeeds) || !_player.TryReadNeeds(out ColonyNeedsReading reading))
        {
            Apply(default, false);
            return;
        }
        Apply(in reading, true);
    }

    private void Apply(in ColonyNeedsReading reading, bool present)
    {
        ColonyNeedsLines lines = present
            ? ColonyNeedsView.Evaluate(in reading, ViewOrientation.Forward, ViewOrientation.Right, in _settings)
            : default;

        if (!lines.IsEmpty) SetLine(in lines, in reading);
        if (lines.IsEmpty)
        {
            _marks?.Hide();
        }
        else
        {
            if (_map == null) ServiceLocator.Services.TryGet(out _map);
            _marks?.Apply(in reading, _map, Camera.main, lines.Accent);
        }
        SetWanted(!lines.IsEmpty);
    }

    // One need at a time: the rest is read at the board.
    private void SetLine(in ColonyNeedsLines lines, in ColonyNeedsReading reading)
    {
        long key = lines.Accent == ColonyNeedsRow.Task ? lines.TaskKey : lines.SiteKey;
        if (_shown == lines.Accent && _key == key) return;
        _shown = lines.Accent;
        _key = key;
        _line.text = ColonyNeedsView.Text(lines.Accent, in reading, in lines);
    }

    private void SetWanted(bool wanted)
    {
        if (wanted == _wanted) return;
        _wanted = wanted;
        _handle.TryCancel();
        if (wanted) _box.style.display = DisplayStyle.Flex;

        var motion = RavineTween.Create(_opacity, wanted ? 1f : 0f, FadeSeconds)
            .WithEase(TweenEase.OutCubic)
            .IgnoreTimeScale();
        _handle = wanted
            ? motion.Bind(this, static (v, panel) => panel.SetOpacity(v))
            : motion.WithOnComplete(HideBox).Bind(this, static (v, panel) => panel.SetOpacity(v));
    }

    private void SetOpacity(float value)
    {
        _opacity = value;
        _box.style.opacity = value * _strength;
    }

    private void HideBox()
    {
        if (_wanted) return;
        _box.style.display = DisplayStyle.None;
        _key = -1;
    }
}
