using UnityEngine;
using UnityEngine.UIElements;
using TheRavine.EntityControl;
using TheRavine.Base;

public class Joystick : MonoBehaviour
{
    [SerializeField] private float handleRange = 1f;
    [SerializeField] private float inputRange = 2f;
    private UiLayer layer;
    private VisualElement pad, handle;
    private Vector2 input, normal;
    private bool isOver, active;
    private int pointer = -1;
    public Vector2 Aim => input;
    public Vector2 Movement => input;

    public void Activate()
    {
        active = true;
        if (isActiveAndEnabled) Build();
    }

    private void OnEnable()
    {
        if (active) Build();
    }

    private void Build()
    {
        if (layer != null) return;
        UiKit.Retire(GetComponentInParent<Canvas>(true));
        layer = new UiLayer("Overlay", 40);
        pad = UiKit.Box(layer.Root, "stick");
        handle = UiKit.Box(pad, "stick-handle");
        handle.pickingMode = PickingMode.Ignore;
        pad.RegisterCallback<PointerDownEvent>(e =>
        {
            if (pointer >= 0 || !Gameplay()) return;
            pointer = e.pointerId;
            pad.CapturePointer(pointer);
            isOver = false;
            Move(e.position);
        });
        pad.RegisterCallback<PointerMoveEvent>(e =>
        {
            if (pointer == e.pointerId) Move(e.position);
        });
        pad.RegisterCallback<PointerUpEvent>(e =>
        {
            if (pointer != e.pointerId) return;
            pointer = -1;
            pad.ReleasePointer(e.pointerId);
            input = isOver ? normal : Vector2.zero;
            Position(input * inputRange);
            isOver = false;
        });
        pad.RegisterCallback<PointerCaptureOutEvent>(e =>
        {
            if (pointer != e.pointerId) return;
            pointer = -1;
            input = Vector2.zero;
            Position(input);
        });
        UiKit.Press(layer.Root, "Поднять", () => Owner()?.AimRaiseMobile()).AddToClassList("stick-pick");
        UiKit.Press(layer.Root, "Поставить", () => Owner()?.AimPlaceMobile()).AddToClassList("stick-place");
    }

    private static bool Gameplay() =>
        ServiceLocator.Services.TryGet(out ActionMapController actions) && actions.IsGameplayActive;

    private static PlayerController Owner()
    {
        if (Gameplay())
            foreach (var player in FindObjectsByType<PlayerController>())
                if (player.IsOwner) return player;
        return null;
    }

    private void Move(Vector2 position)
    {
        Vector2 raw = (pad.WorldToLocal(position) - pad.contentRect.center) * (4 / pad.contentRect.width);
        raw.y = -raw.y;
        normal = raw.normalized;
        if (raw.magnitude >= inputRange) return;
        input = raw;
        if (raw.magnitude > handleRange) isOver = true;
        Position(input);
    }

    private void Position(Vector2 direction)
    {
        float radius = pad.contentRect.width * 0.5f;
        handle.style.translate = new Translate(direction.x * radius, -direction.y * radius);
    }

    private void OnDisable()
    {
        isOver = false;
        pointer = -1;
        input = normal = Vector2.zero;
        layer?.Dispose();
        layer = null;
    }

    public void OnDisabling()
    {
        active = false;
        OnDisable();
    }
}
