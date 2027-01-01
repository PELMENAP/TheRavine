#if UNITY_EDITOR
using TheRavine.Base;
using UnityEditor;
using UnityEngine;

namespace TheRavine.MenuEditor
{
    /// <summary>
    /// Editor-only safe-area guide mirroring Menu.uss overlay zones across aspect ratios
    /// so horizon, poles, bright water glints, and birds remain clear of text and buttons.
    /// </summary>
    [InitializeOnLoad]
    public static class MenuSafeAreaGuideOverlay
    {
        private const string PrefKey = "TheRavine.MenuSafeAreaGuide.Enabled";
        private const string PanelPrefKey = "TheRavine.MenuSafeAreaGuide.ShowWorldPanel";

        private static bool enabled;
        private static bool showWorldPanel;
        private static readonly MenuSafeRect[] EntranceZones = new MenuSafeRect[4];

        static MenuSafeAreaGuideOverlay()
        {
            enabled = EditorPrefs.GetBool(PrefKey, false);
            showWorldPanel = EditorPrefs.GetBool(PanelPrefKey, false);
            SceneView.duringSceneGui += OnSceneGui;
        }

        [MenuItem("Tools/TheRavine/UI/Menu/Toggle Safe Area Guide")]
        public static void ToggleGuide()
        {
            enabled = !enabled;
            EditorPrefs.SetBool(PrefKey, enabled);
            SceneView.RepaintAll();
            Debug.Log($"[MenuSafeAreaGuide] Overlay {(enabled ? "enabled" : "disabled")}.");
        }

        [MenuItem("Tools/TheRavine/UI/Menu/Toggle World Panel Safe Area")]
        public static void ToggleWorldPanel()
        {
            showWorldPanel = !showWorldPanel;
            EditorPrefs.SetBool(PanelPrefKey, showWorldPanel);
            SceneView.RepaintAll();
        }

        private static void OnSceneGui(SceneView view)
        {
            if (!enabled || view == null || view.camera == null) return;

            float aspect = view.camera.aspect;
            MenuSafeArea.FillEntranceZones(aspect, EntranceZones);

            Handles.BeginGUI();
            Rect pixelRect = view.position;
            float w = pixelRect.width;
            float h = pixelRect.height;

            foreach (var zone in EntranceZones)
                DrawViewportRect(zone.ViewportRect, w, h, zone.Label, new Color(0.95f, 0.72f, 0.25f, 0.22f), new Color(0.95f, 0.72f, 0.25f, 0.85f));

            if (showWorldPanel)
                DrawViewportRect(MenuSafeArea.WorldPanelViewport(aspect), w, h, "World Selection Panel (Menu.uss)", new Color(0.28f, 0.65f, 0.95f, 0.16f), new Color(0.28f, 0.65f, 0.95f, 0.8f));

            Handles.EndGUI();
        }

        private static void DrawViewportRect(Rect vp, float width, float height, string label, Color fill, Color outline)
        {
            // Convert bottom-left viewport coords to GUI top-left coords.
            Rect gui = new(
                vp.xMin * width,
                (1f - vp.yMax) * height,
                vp.width * width,
                vp.height * height);

            EditorGUI.DrawRect(gui, fill);
            Handles.color = outline;
            Handles.DrawAAPolyLine(2f,
                new Vector3(gui.xMin, gui.yMin),
                new Vector3(gui.xMax, gui.yMin),
                new Vector3(gui.xMax, gui.yMax),
                new Vector3(gui.xMin, gui.yMax),
                new Vector3(gui.xMin, gui.yMin));
            GUI.Label(new Rect(gui.xMin + 6f, gui.yMin + 4f, gui.width - 12f, 20f), label, EditorStyles.whiteMiniLabel);
        }
    }
}
#endif
