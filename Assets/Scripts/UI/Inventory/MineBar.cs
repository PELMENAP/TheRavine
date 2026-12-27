using System;
using UnityEngine;
using UnityEngine.UIElements;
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

        public static MineBarStyle Default => new()
        {
            width = 96f,
            height = 8f,
            lift = 0.4f,
        };
    }

    // The time left on the block under the tool. The server ends the work; the bar only runs the seconds it was told and waits full.
    public sealed class MineBar : IDisposable
    {
        private readonly VisualElement bar, fill;
        private readonly float lift;
        private Vector3 point;
        private float seconds;
        private float passed;

        public MineBar(in MineBarStyle style, VisualElement parent)
        {
            lift = style.lift;
            bar = UiKit.Box(parent, "hud-mine");
            bar.style.width = style.width;
            bar.style.height = style.height;
            fill = UiKit.Box(bar, "hud-fill");
            bar.pickingMode = fill.pickingMode = PickingMode.Ignore;
            Hide();
        }

        public static float Share(float passed, float seconds) => seconds > 0f ? Mathf.Clamp01(passed / seconds) : 0f;

        public void Show(Vector3 top, float duration)
        {
            point = top + new Vector3(0f, lift, 0f);
            seconds = duration;
            passed = 0f;
            UiKit.Show(bar, true);
            Draw();
        }

        public void Hide()
        {
            seconds = 0f;
            UiKit.Show(bar, false);
        }

        public void Tick()
        {
            if (!(seconds > 0f)) return;
            passed += Time.deltaTime * SimulationClock.TimeScale;
            Draw();
        }

        private void Draw()
        {
            fill.style.width = Length.Percent(100 * Share(passed, seconds));
            Camera cam = Camera.main;
            Vector3 screen = cam != null ? cam.WorldToScreenPoint(point) : default;
            UiLook look = UiElements.State.Look(UiElement.MiningBar);
            bar.style.opacity = screen.z > 0f && UiElements.State.IsOn(UiElement.MiningBar) ? look.Opacity : 0f;
            bar.style.scale = new Scale(Vector3.one * look.Scale);
            Vector2 position = RuntimePanelUtils.ScreenToPanel(bar.panel, new Vector2(screen.x, Screen.height - screen.y));
            bar.style.left = position.x;
            bar.style.top = position.y;
        }

        public void Dispose() => bar.RemoveFromHierarchy();
    }
}
