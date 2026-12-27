using System;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

// Bootstrap may build a screen before its owner is active. Keep the document
// independent so enabling that owner cannot replace the bound visual tree.
public sealed class UiLayer : IDisposable
{
    private readonly GameObject host;
    private readonly PanelSettings settings;
    private readonly ThemeStyleSheet theme;
    public VisualElement Root { get; }

    public UiLayer(string sheet, int order, Transform parent = null)
    {
        host = new GameObject(sheet + " UI") { hideFlags = HideFlags.DontSave };
        host.SetActive(false);
        if (parent != null) host.transform.SetParent(parent, false);
        settings = UiStyle.CreateSettings(order, out theme);
        var document = host.AddComponent<UIDocument>();
        document.panelSettings = settings;
        host.SetActive(true);
        Root = document.rootVisualElement;
        UiStyle.Apply(Root, "Window", sheet);
        Root.pickingMode = PickingMode.Ignore;
        Root.AddToClassList("ui-layer");
    }

    public void Dispose()
    {
        UiKit.Show(Root, false);
        if (host != null) Object.Destroy(host);
        if (settings != null) Object.Destroy(settings);
        if (theme != null) Object.Destroy(theme);
    }
}
