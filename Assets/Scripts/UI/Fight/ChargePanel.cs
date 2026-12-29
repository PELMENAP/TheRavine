using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

using TheRavine.Base;

// The charges the player holds, side by side above the hotbar: one graph for each element that is held.
// After the release the strength stays for a moment.
public sealed class ChargePanel : MonoBehaviour
{
    private static float quietAt;
    public static bool InCombat => Time.unscaledTime < quietAt;
    public static void Combat(float seconds) => quietAt = Mathf.Max(quietAt, Time.unscaledTime + seconds);

    private const int StepMs = 16;
    private const int PanelSortingOrder = 10;

    [SerializeField] private PanelSettings panelSettings;
    [Tooltip("A shorter press is a plain click and shows nothing.")]
    [SerializeField, Min(0f)] private float showAfter = 0.12f;
    [SerializeField, Min(0f)] private float staySeconds = 0.6f;

    private PanelSettings _fallbackSettings;
    private ThemeStyleSheet _fallbackTheme;
    private readonly List<ChargeGraph> _graphs = new();
    private VisualElement _row;
    private IVisualElementScheduledItem _step;

    public bool IsOpen { get; private set; }

    public static ChargePanel Create()
    {
        var created = new GameObject("ChargePanel");
        created.SetActive(false);
        return created.AddComponent<ChargePanel>();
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
        _row = new VisualElement { pickingMode = PickingMode.Ignore };
        _row.AddToClassList("charges");
        root.Add(_row);
        _step = _row.schedule.Execute(Step).Every(StepMs);
        _step.Pause();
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

    public void Begin(UiElement element, ChargeReader read)
    {
        if (!IsOpen || read == null || !UiElements.State.IsOn(element)) return;
        GraphOf(element).Begin(element, read);
        _step.Resume();
    }

    public void BeginJump(UiElement element, JumpChargeReader read)
    {
        if (!IsOpen || read == null || !UiElements.State.IsOn(element)) return;
        GraphOf(element).BeginJump(element, read);
        _step.Resume();
    }

    // A negative time: nothing came of the hold.
    public void End(UiElement element, float held)
    {
        if (!IsOpen) return;
        for (int i = 0; i < _graphs.Count; i++)
        {
            ChargeGraph graph = _graphs[i];
            if (!graph.Held || graph.Element != element) continue;
            if (held < 0f || !graph.Drawn)
            {
                graph.Hide();
                return;
            }
            string number = ChargeGraph.MulText(graph.ReleaseMul(held));
            graph.End(held, number, Time.unscaledTime + staySeconds);
            return;
        }
    }

    // The graph that already shows the element, else a free one, else one more.
    private ChargeGraph GraphOf(UiElement element)
    {
        ChargeGraph free = null;
        for (int i = 0; i < _graphs.Count; i++)
        {
            ChargeGraph graph = _graphs[i];
            if (graph.IsFree) free ??= graph;
            else if (graph.Element == element) return graph;
        }
        if (free != null) return free;
        free = new ChargeGraph();
        _graphs.Add(free);
        _row.Add(free);
        return free;
    }

    private void Step()
    {
        float now = Time.unscaledTime;
        bool any = false;
        for (int i = 0; i < _graphs.Count; i++) any |= _graphs[i].Step(now, showAfter);
        if (!any) _step.Pause();
        else Combat(staySeconds);
    }

    private void OnDestroy()
    {
        if (_fallbackSettings != null) Destroy(_fallbackSettings);
        if (_fallbackTheme != null) Destroy(_fallbackTheme);
    }
}
