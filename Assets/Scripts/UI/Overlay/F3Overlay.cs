#if UNITY_EDITOR
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

using TheRavine.Base;

namespace TheRavine.Overlay
{
    public sealed class F3Overlay : MonoBehaviour
    {
        private const string KeyBinding = "<Keyboard>/f3";
        private const int CanvasSortingOrder = 60;
        private const float WindowSeconds = 1f;
        private const float RefreshInterval = 0.25f;
        private const float FontSize = 18f;
        private const float Margin = 16f;
        private const float Padding = 12f;
        private static readonly Vector2 PanelSize = new(360f, 96f);
        private static readonly Color PanelColor = new(0.047f, 0.051f, 0.043f, 0.5f);
        private static readonly Color InkColor = new(0.918f, 0.902f, 0.855f, 1f);

        private readonly StringBuilder builder = new(160);
        private FpsWindow fps;
        private InputAction key;
        private GameObject canvasObject;
        private TextMeshProUGUI label;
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
            canvasObject.SetActive(false);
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
            if (canvasObject.activeSelf != visible) canvasObject.SetActive(visible);
            if (!visible) return;

            Compose();
            label.SetText(builder);
        }

        private void Compose()
        {
            builder.Clear();
            builder.Append("FPS ");
            if (fps.HasValue)
            {
                builder.Append((int)(fps.Fps + 0.5f)).Append("  worst ");
                AppendFixed(fps.WorstMs, 10);
                builder.Append(" ms");
            }
            else builder.Append("--");

            builder.Append('\n');
            if (manager == null) manager = FindAnyObjectByType<EntityManager>();
            if (manager == null) builder.Append("Agents --");
            else if (WorldAuthority.IsAuthority) builder.Append("Agents ").Append(manager.AgentCount);
            else builder.Append("Agents nearby ").Append(manager.PuppetCount);

            builder.Append("\nOutdoors  phase ");
            AppendFixed(WorldDayPhase.Value, 100);
            builder.Append("  rain ");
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
            canvasObject = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler));
            canvasObject.transform.SetParent(transform, false);
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = CanvasSortingOrder;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);

            var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(canvasObject.transform, false);
            var panelRect = (RectTransform)panel.transform;
            panelRect.anchorMin = panelRect.anchorMax = panelRect.pivot = new Vector2(0f, 1f);
            panelRect.sizeDelta = PanelSize;
            panelRect.anchoredPosition = new Vector2(Margin, -Margin);
            var image = panel.GetComponent<Image>();
            image.color = PanelColor;
            image.raycastTarget = false;

            var labelObject = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelObject.transform.SetParent(panel.transform, false);
            var labelRect = (RectTransform)labelObject.transform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(Padding, Padding);
            labelRect.offsetMax = new Vector2(-Padding, -Padding);
            label = labelObject.GetComponent<TextMeshProUGUI>();
            label.alignment = TextAlignmentOptions.TopLeft;
            label.fontSize = FontSize;
            label.color = InkColor;
            label.richText = false;
            label.raycastTarget = false;

            var tickerObject = new GameObject("Ticker");
            tickerObject.transform.SetParent(transform, false);
            ticker = tickerObject.AddComponent<Ticker>();
            ticker.Owner = this;
            ticker.enabled = false;

            canvasObject.SetActive(false);
        }

        private sealed class Ticker : MonoBehaviour
        {
            public F3Overlay Owner;

            private void Update() => Owner.Tick(Time.unscaledDeltaTime, Time.unscaledTime);
        }
    }
}
#endif
