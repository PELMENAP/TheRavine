#if UNITY_EDITOR
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

using TheRavine.Base;

namespace TheRavine.Overlay
{
    public sealed class F3Overlay : MonoBehaviour
    {
        private const string KeyBinding = "<Keyboard>/f3";
        private const int CanvasSortingOrder = 60;
        private const float WindowSeconds = 1f;
        private const float RefreshInterval = 0.25f;
        private readonly StringBuilder builder = new(160);
        private FpsWindow fps;
        private InputAction key;
        private UiLayer layer;
        private Label label;
        private Ticker ticker;
        private EntityManager manager;
        private float nextRefresh;
        private bool wanted;

        public static void Ensure()
        {
            if (FindAnyObjectByType<F3Overlay>() != null) return;

            var root = new GameObject("F3Overlay");
            DontDestroyOnLoad(root);
            root.AddComponent<F3Overlay>();
        }

        private void Awake()
        {
            key = new InputAction("DebugOverlay", InputActionType.Button, KeyBinding);
            key.performed += OnKey;
            key.Enable();
            BuildView();
        }

        private void OnDestroy()
        {
            if (key == null) return;
            key.performed -= OnKey;
            key.Dispose();
            layer?.Dispose();
        }

        private void OnKey(InputAction.CallbackContext context)
        {
            if (wanted)
            {
                SetWanted(false);
                return;
            }

            if (!GameplayActive()) return;
            SetWanted(true);
        }

        private static bool GameplayActive()
        {
            ServiceLocator.Services.TryGet(out ActionMapController input);
            return input != null && input.IsGameplayActive;
        }

        private void SetWanted(bool value)
        {
            wanted = value;
            LabelView.Full = value;
            ticker.enabled = value;
            UiKit.Show(label, false);
            if (!value) return;

            fps.Reset();
            nextRefresh = 0f;
        }

        private void Tick(float unscaledDelta, float unscaledTime)
        {
            fps.Add(unscaledDelta, WindowSeconds);
            if (unscaledTime < nextRefresh) return;
            nextRefresh = unscaledTime + RefreshInterval;

            bool visible = GameplayActive();
            UiKit.Show(label, visible);
            if (!visible) return;

            Compose();
            UiKit.Set(label, builder.ToString());
        }

        private void Compose()
        {
            builder.Clear();
            builder.Append("FPS ");
            if (fps.HasValue)
            {
                builder.Append((int)(fps.Fps + 0.5f)).Append("  худший кадр ");
                AppendFixed(fps.WorstMs, 10);
                builder.Append(" мс");
            }
            else builder.Append("--");

            builder.Append('\n');
            if (manager == null) manager = FindAnyObjectByType<EntityManager>();
            if (manager == null) builder.Append("Существа —");
            else if (WorldAuthority.IsAuthority) builder.Append("Существа ").Append(manager.AgentCount);
            else builder.Append("Рядом ").Append(manager.PuppetCount);

            builder.Append("\nСнаружи  фаза ");
            AppendFixed(WorldDayPhase.Value, 100);
            builder.Append("  дождь  ");
            AppendFixed(SkyCover.Rain, 100);
        }

        private void AppendFixed(float value, int scale)
        {
            if (!(value > 0f) || float.IsInfinity(value)) value = 0f;
            int scaled = (int)(value * scale + 0.5f);
            int whole = scaled / scale;
            int fraction = scaled % scale;
            builder.Append(whole).Append('.');
            if (scale >= 100 && fraction < 10) builder.Append('0');
            builder.Append(fraction);
        }

        private void BuildView()
        {
            layer = new UiLayer("Overlay", CanvasSortingOrder, transform);
            label = UiKit.Text(layer.Root, "", "hud-fps");

            var tickerObject = new GameObject("Ticker");
            tickerObject.transform.SetParent(transform, false);
            ticker = tickerObject.AddComponent<Ticker>();
            ticker.Owner = this;
            ticker.enabled = false;

            UiKit.Show(label, false);
        }

        private sealed class Ticker : MonoBehaviour
        {
            public F3Overlay Owner;

            private void Update() => Owner.Tick(Time.unscaledDeltaTime, Time.unscaledTime);
        }
    }
}
#endif
