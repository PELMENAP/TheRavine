using UnityEngine;
using UnityEngine.UIElements;

using TheRavine.Base;
using TheRavine.EntityControl;

// The blow the player holds: its curve beside the body, above the hotbar, or both. After the release the strength stays for a moment.
public sealed class ChargePanel : MonoBehaviour
{
    private const int StepMs = 16;
    private const int PanelSortingOrder = 10;

    [SerializeField] private PanelSettings panelSettings;
    [Tooltip("A shorter press is a plain click and shows nothing.")]
    [SerializeField, Min(0f)] private float showAfter = 0.12f;
    [SerializeField, Min(0f)] private float staySeconds = 0.6f;
    [SerializeField] private Vector2 besideBody = new(40f, -72f);

    private PanelSettings _fallbackSettings;
    private ThemeStyleSheet _fallbackTheme;
    private VisualElement _root;
    private ChargeGraph _atBody;
    private ChargeGraph _onScreen;
    private IVisualElementScheduledItem _step;
    private PlayerEntity _player;
    private StrikeCharge _charge;
    private bool _drawn;
    private bool _held;
    private float _stayUntil;

    public bool IsOpen { get; private set; }

    public static ChargePanel Create()
    {
        var created = new GameObject("ChargePanel");
        created.SetActive(false);
        return created.AddComponent<ChargePanel>();
    }

    public void Open(PlayerEntity player)
    {
        if (IsOpen || player == null) return;
        _player = player;
        var document = gameObject.AddComponent<UIDocument>();
        if (panelSettings == null) panelSettings = _fallbackSettings = UiStyle.CreateSettings(PanelSortingOrder, out _fallbackTheme);
        document.panelSettings = panelSettings;
        gameObject.SetActive(true);

        _root = document.rootVisualElement;
        UiStyle.Apply(_root, "Recovery");
        _root.pickingMode = PickingMode.Ignore;
        _atBody = new ChargeGraph();
        _atBody.AddToClassList("charge--body");
        _onScreen = new ChargeGraph();
        _onScreen.AddToClassList("charge--screen");
        _root.Add(_atBody);
        _root.Add(_onScreen);
        _step = _root.schedule.Execute(Step).Every(StepMs);
        IsOpen = true;
        Hide();
    }

    public void Close()
    {
        if (!IsOpen) return;
        Hide();
        IsOpen = false;
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    public void Begin()
    {
        if (!IsOpen || !UiElements.State.IsOn(UiElement.StrikeCharge)) return;
        Hide();
        _held = true;
        _step.Resume();
    }

    // A negative time: no blow came of the hold.
    public void End(float held)
    {
        if (!IsOpen || !_held) return;
        _held = false;
        if (held < 0f || !_drawn)
        {
            Hide();
            return;
        }
        var rules = SimulationRules.Active;
        string number = ChargeGraph.MulText(Mathf.Lerp(rules.ChargeMinMul, rules.ChargeMaxMul, _charge.Curve.ShareAfter(held)));
        _atBody.Move(held);
        _onScreen.Move(held);
        _atBody.End(number);
        _onScreen.End(number);
        _stayUntil = Time.unscaledTime + staySeconds;
    }

    private void OnDestroy()
    {
        if (_fallbackSettings != null) Destroy(_fallbackSettings);
        if (_fallbackTheme != null) Destroy(_fallbackTheme);
    }

    private void Hide()
    {
        _drawn = false;
        _held = false;
        _step.Pause();
        _atBody.style.display = _onScreen.style.display = DisplayStyle.None;
    }

    private void Step()
    {
        if (_player.IsDisposed || (!_held && Time.unscaledTime >= _stayUntil))
        {
            Hide();
            return;
        }
        if (_held)
        {
            if (!_player.TryReadCharge(out StrikeCharge charge))
            {
                Hide();
                return;
            }
            if (charge.Held < showAfter) return;
            // A weapon taken in the middle of the hold changes the curve.
            bool other = !_drawn || !charge.Curve.Equals(_charge.Curve);
            _charge = charge;
            if (other) Draw();
            _atBody.Move(charge.Held);
            _onScreen.Move(charge.Held);
        }
        if (_drawn) Place();
    }

    private void Draw()
    {
        _drawn = true;
        UiElementState state = UiElements.State;
        UiLook look = state.Look(UiElement.StrikeCharge);
        Show(_atBody, state.IsOn(UiElement.StrikeCharge, UiPlace.Body), in look);
        Show(_onScreen, state.IsOn(UiElement.StrikeCharge, UiPlace.Screen), in look);
    }

    private void Show(ChargeGraph graph, bool shown, in UiLook look)
    {
        graph.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
        if (!shown) return;
        graph.style.opacity = look.Opacity;
        graph.style.scale = new Scale(new Vector3(look.Scale, look.Scale, 1f));
        graph.Begin(_charge.Curve);
    }

    private void Place()
    {
        Camera view = Camera.main;
        if (view == null || _root.panel == null) return;
        Vector3 body = _player.GetEntityComponent<TransformComponent>().GetEntityPosition();
        Vector2 at = RuntimePanelUtils.CameraTransformWorldToPanel(_root.panel, body, view) + besideBody;
        _atBody.style.translate = new Translate(at.x, at.y);
    }
}
