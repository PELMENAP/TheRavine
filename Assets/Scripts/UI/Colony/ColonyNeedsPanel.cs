using LitMotion;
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
    private const string TokensPath = "UI/DesignTokens";
    private const string StyleSheetPath = "UI/ColonyNeeds";
    private const string BuiltinFont = "LegacyRuntime.ttf";
    private const string AccentClass = "needs-row--accent";

    [SerializeField] private PanelSettings panelSettings;

    private PanelSettings _fallbackSettings;
    private ThemeStyleSheet _fallbackTheme;
    private UIDocument _document;
    private VisualElement _box;
    private readonly Label[] _rows = new Label[ColonyNeedsLines.RowCount];
    private readonly long[] _keys = new long[ColonyNeedsLines.RowCount];
    private IVisualElementScheduledItem _refresh;
    private MotionHandle _handle;
    private ColonyNeedsSettings _settings;
    private ColonyNeedsMarks _marks;
    private PlayerEntity _player;
    private MapGenerator _map;
    private ColonyNeedsRow _accent = ColonyNeedsRow.None;
    private bool _wanted;
    private float _opacity;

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
        if (panelSettings == null) panelSettings = _fallbackSettings = CreateFallbackSettings();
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
        root.pickingMode = PickingMode.Ignore;

        _box = new VisualElement { pickingMode = PickingMode.Ignore };
        _box.AddToClassList("needs");
        _box.style.bottom = _settings.BottomOffset;
        _box.style.display = DisplayStyle.None;
        _box.style.opacity = 0f;
        root.Add(_box);

        for (int i = 0; i < _rows.Length; i++)
        {
            var row = new Label(string.Empty) { enableRichText = false, pickingMode = PickingMode.Ignore };
            row.AddToClassList("needs-row");
            row.style.display = DisplayStyle.None;
            _box.Add(row);
            _rows[i] = row;
            _keys[i] = -1;
        }
    }

    private void Refresh()
    {
        if (_player == null || _player.IsDisposed) return;

        if (!_player.TryReadNeeds(out ColonyNeedsReading reading))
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

        SetRow(ColonyNeedsRow.Task, in lines, in reading);
        SetRow(ColonyNeedsRow.Site, in lines, in reading);
        SetAccent(lines.IsEmpty ? ColonyNeedsRow.None : lines.Accent);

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

    private void SetRow(ColonyNeedsRow which, in ColonyNeedsLines lines, in ColonyNeedsReading reading)
    {
        int i = (int)which;
        Label label = _rows[i];
        if (!lines.Has(which))
        {
            if (_keys[i] != -1)
            {
                _keys[i] = -1;
                label.style.display = DisplayStyle.None;
            }
            return;
        }

        long key = which == ColonyNeedsRow.Task ? lines.TaskKey : lines.SiteKey;
        if (_keys[i] == key) return;
        if (_keys[i] == -1) label.style.display = DisplayStyle.Flex;
        _keys[i] = key;
        label.text = which == ColonyNeedsRow.Task
            ? ColonyNeedsView.TaskText(in reading, lines.TaskSector)
            : ColonyNeedsView.SiteText(in reading, lines.SiteSector);
    }

    private void SetAccent(ColonyNeedsRow accent)
    {
        if (accent == _accent) return;
        _accent = accent;
        for (int i = 0; i < _rows.Length; i++) _rows[i].EnableInClassList(AccentClass, (int)accent == i);
    }

    private void SetWanted(bool wanted)
    {
        if (wanted == _wanted) return;
        _wanted = wanted;
        _handle.TryCancel();
        if (wanted) _box.style.display = DisplayStyle.Flex;

        var motion = LMotion.Create(_opacity, wanted ? 1f : 0f, FadeSeconds)
            .WithEase(Ease.OutCubic)
            .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale);
        _handle = wanted
            ? motion.Bind(this, static (v, panel) => panel.SetOpacity(v))
            : motion.WithOnComplete(HideBox).Bind(this, static (v, panel) => panel.SetOpacity(v));
    }

    private void SetOpacity(float value)
    {
        _opacity = value;
        _box.style.opacity = value;
    }

    private void HideBox()
    {
        if (_wanted) return;
        _box.style.display = DisplayStyle.None;
        for (int i = 0; i < _keys.Length; i++) _keys[i] = -1;
    }
}
