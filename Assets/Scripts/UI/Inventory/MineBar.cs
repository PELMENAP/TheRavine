using System;
using UnityEngine;
using UnityEngine.UI;
using TheRavine.Base;

namespace TheRavine.Inventory
{
    [Serializable]
    public struct MineBarStyle
    {
        [Min(1f)] public float width;
        [Min(1f)] public float height;
        [Tooltip("World units between the top of the block and the bar.")]
        public float lift;
        public Color back;
        public Color fill;

        public static MineBarStyle Default => new()
        {
            width = 96f,
            height = 8f,
            lift = 0.4f,
            back = new Color32(21, 23, 20, 224),
            fill = new Color32(234, 230, 218, 255),
        };
    }

    // The time left on the block under the tool. The server ends the work; the bar only runs the seconds it was told and waits full.
    public sealed class MineBar : IDisposable
    {
        private readonly GameObject root;
        private readonly RectTransform bar;
        private readonly RectTransform fill;
        private readonly CanvasGroup group;
        private readonly float lift;
        private Vector3 point;
        private float seconds;
        private float passed;

        public MineBar(in MineBarStyle style)
        {
            lift = style.lift;
            root = new GameObject("MineBar");
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 480;
            group = root.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;

            bar = NewImage("Back", root.transform, style.back);
            bar.anchorMin = bar.anchorMax = Vector2.zero;
            bar.pivot = new Vector2(0.5f, 0.5f);
            bar.sizeDelta = new Vector2(style.width, style.height);

            fill = NewImage("Fill", bar, style.fill);
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = Vector2.one;
            fill.pivot = new Vector2(0f, 0.5f);
            fill.offsetMin = Vector2.one;
            fill.offsetMax = -Vector2.one;
            root.SetActive(false);
        }

        public static float Share(float passed, float seconds) => seconds > 0f ? Mathf.Clamp01(passed / seconds) : 0f;

        public void Show(Vector3 top, float duration)
        {
            point = top + new Vector3(0f, lift, 0f);
            seconds = duration;
            passed = 0f;
            root.SetActive(true);
            Draw();
        }

        public void Hide()
        {
            seconds = 0f;
            if (root != null) root.SetActive(false);
        }

        public void Tick()
        {
            if (!(seconds > 0f)) return;
            passed += Time.deltaTime * SimulationClock.TimeScale;
            Draw();
        }

        private void Draw()
        {
            fill.localScale = new Vector3(Share(passed, seconds), 1f, 1f);
            Camera cam = Camera.main;
            Vector3 screen = cam != null ? cam.WorldToScreenPoint(point) : default;
            UiLook look = UiElements.State.Look(UiElement.MiningBar);
            group.alpha = screen.z > 0f && UiElements.State.IsOn(UiElement.MiningBar) ? look.Opacity : 0f;
            bar.localScale = Vector3.one * look.Scale;
            bar.position = new Vector3(screen.x, screen.y, 0f);
        }

        private static RectTransform NewImage(string name, Transform parent, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var image = go.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return (RectTransform)go.transform;
        }

        public void Dispose()
        {
            if (root != null) UnityEngine.Object.Destroy(root);
        }
    }
}
