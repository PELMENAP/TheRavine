using System;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

// Bootstrap may build a screen before its owner is active. Keep the document
// independent so enabling that owner cannot replace the bound visual tree.
public sealed class UiLayer : IDisposable
{
    private readonly GameObject host;
    private readonly UIDocument document;
    private readonly PanelSettings settings;
    private readonly ThemeStyleSheet theme;
    private readonly UiLayerHost companion;
    public VisualElement Root { get; }

    public UiLayer(string sheet, int order, Transform parent = null)
    {
        host = new GameObject(sheet + " UI") { hideFlags = HideFlags.DontSave };
        host.SetActive(false);
        if (parent != null) host.transform.SetParent(parent, false);
        settings = UiStyle.CreateSettings(order, out theme);
        document = host.AddComponent<UIDocument>();
        document.panelSettings = settings;
        companion = host.AddComponent<UiLayerHost>();
        host.SetActive(true);
        Root = new VisualElement();
        Root.pickingMode = PickingMode.Ignore;
        Root.AddToClassList("ui-layer");
        UiStyle.Apply(Root, "Window", sheet);
        companion.Bind(document, Root);
    }

    public void Dispose()
    {
        companion?.Unbind();
        UiKit.Show(Root, false);
        if (host != null) Object.Destroy(host);
        if (settings != null) Object.Destroy(settings);
        if (theme != null) Object.Destroy(theme);
    }
}
