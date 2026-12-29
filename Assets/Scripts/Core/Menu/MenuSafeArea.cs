using UnityEngine;

namespace TheRavine.Base
{
    public enum MenuSafeZoneKind
    {
        TitleAndActions = 0,
        ExitButton = 1,
        LeftRibbon = 2,
        RightRibbon = 3,
        WorldPanel = 4
    }

    public readonly struct MenuSafeRect
    {
        public readonly MenuSafeZoneKind Kind;
        /// <summary>Normalized viewport rect (0..1, origin bottom-left).</summary>
        public readonly Rect ViewportRect;
        public readonly string Label;

        public MenuSafeRect(MenuSafeZoneKind kind, Rect viewportRect, string label)
        {
            Kind = kind;
            ViewportRect = viewportRect;
            Label = label;
        }

        public bool ContainsViewportPoint(Vector2 vp, float pad = 0f) =>
            vp.x >= ViewportRect.xMin - pad && vp.x <= ViewportRect.xMax + pad &&
            vp.y >= ViewportRect.yMin - pad && vp.y <= ViewportRect.yMax + pad;
    }

    /// <summary>
    /// Viewport-space safe areas mirroring Assets/Resources/UI/Menu.uss so art framing,
    /// poles, bright reflections, and birds stay clear of actual UI controls across aspect ratios.
    /// </summary>
    public static class MenuSafeArea
    {
        // From Menu.uss:
        // .menu-entrance: bottom 12%, width 76% (logo 360x176 + title 32px + action buttons 56px)
        // .menu-exit: bottom 20px, right 20px
        // .menu-ribbon: top 20%, bottom 20%, width 40px, inset 24px
        // .menu: centered 840x560
        public static Rect TitleAndActionsViewport(float aspect)
        {
            float halfW = Mathf.Clamp(Mathf.Min(0.38f, 420f / (1080f * Mathf.Max(aspect, 0.5f))), 0.16f, 0.42f);
            return new Rect(0.5f - halfW, 0.10f, halfW * 2f, 0.34f);
        }

        public static Rect ExitButtonViewport(float aspect)
        {
            float width = Mathf.Clamp(160f / (1080f * Mathf.Max(aspect, 0.5f)), 0.06f, 0.16f);
            return new Rect(0.985f - width, 0.015f, width, 0.075f);
        }

        public static Rect LeftRibbonViewport(float aspect)
        {
            float x = 24f / (1080f * Mathf.Max(aspect, 0.5f));
            float w = 40f / (1080f * Mathf.Max(aspect, 0.5f));
            return new Rect(x, 0.20f, Mathf.Clamp(w, 0.015f, 0.05f), 0.60f);
        }

        public static Rect RightRibbonViewport(float aspect)
        {
            float r = LeftRibbonViewport(aspect);
            return new Rect(1f - r.xMax, r.y, r.width, r.height);
        }

        public static Rect WorldPanelViewport(float aspect)
        {
            float w = Mathf.Clamp(840f / (1080f * Mathf.Max(aspect, 0.5f)), 0.40f, 0.86f);
            float h = Mathf.Clamp(560f / 1080f, 0.44f, 0.72f);
            return new Rect(0.5f - w * 0.5f, 0.5f - h * 0.5f, w, h);
        }

        public static void FillEntranceZones(float aspect, MenuSafeRect[] destination)
        {
            if (destination == null || destination.Length < 4) return;
            destination[0] = new MenuSafeRect(MenuSafeZoneKind.TitleAndActions, TitleAndActionsViewport(aspect), "Title & Actions");
            destination[1] = new MenuSafeRect(MenuSafeZoneKind.ExitButton, ExitButtonViewport(aspect), "Exit");
            destination[2] = new MenuSafeRect(MenuSafeZoneKind.LeftRibbon, LeftRibbonViewport(aspect), "Left Ribbon");
            destination[3] = new MenuSafeRect(MenuSafeZoneKind.RightRibbon, RightRibbonViewport(aspect), "Right Ribbon");
        }

        public static bool OverlapsProtectedEntranceZone(Vector2 viewportPoint, float aspect, float margin = 0.01f)
        {
            Rect title = TitleAndActionsViewport(aspect);
            if (viewportPoint.x >= title.xMin - margin && viewportPoint.x <= title.xMax + margin &&
                viewportPoint.y >= title.yMin - margin && viewportPoint.y <= title.yMax + margin)
                return true;

            Rect exit = ExitButtonViewport(aspect);
            return viewportPoint.x >= exit.xMin - margin && viewportPoint.x <= exit.xMax + margin &&
                   viewportPoint.y >= exit.yMin - margin && viewportPoint.y <= exit.yMax + margin;
        }

        /// <summary>
        /// Evaluates a quiet-zone visibility multiplier (0 inside protected text, 1 outside) for shader-driven birds.
        /// </summary>
        public static Vector4 TitleFadeRectForShader(float aspect)
        {
            Rect r = TitleAndActionsViewport(aspect);
            return new Vector4(r.xMin, r.yMin, r.xMax, r.yMax);
        }

        public static Vector4 ExitFadeRectForShader(float aspect)
        {
            Rect r = ExitButtonViewport(aspect);
            return new Vector4(r.xMin, r.yMin, r.xMax, r.yMax);
        }
    }
}
