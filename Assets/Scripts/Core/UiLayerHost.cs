using UnityEngine;
using UnityEngine.UIElements;

// Companion MonoBehaviour on each UiLayer host so Unity 6.7's UIDocument.HandleLiveReload
// finds an owner and reattaches the C#-built visual tree after panel reloads.
public sealed class UiLayerHost : MonoBehaviour
{
    private UIDocument _document;
    private VisualElement _root;

    public void Bind(UIDocument document, VisualElement root)
    {
        _document = document;
        _root = root;
        Attach();
    }

    public void Unbind()
    {
        _document = null;
        _root = null;
    }

    private void OnEnable() => Attach();

    private void Attach()
    {
        if (_document == null || _root == null) return;
        var panelRoot = _document.rootVisualElement;
        if (panelRoot == null) return;
        panelRoot.pickingMode = PickingMode.Ignore;
        panelRoot.style.position = Position.Absolute;
        panelRoot.style.left = panelRoot.style.top = panelRoot.style.right = panelRoot.style.bottom = 0f;
        if (_root.parent != panelRoot) panelRoot.Add(_root);
    }
}
