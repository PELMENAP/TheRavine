using UnityEngine;
using UnityEngine.Rendering;

public sealed class VisualCullingComponent : IComponent
{
    private readonly Renderer[] _bodyRenderers;
    private readonly ShadowCastingMode[] _originalShadows;
    private readonly Collider[] _colliders;
    private readonly Mimic _mimic;
    private readonly GameObject _labelObject;

    public bool IsVisible { get; private set; } = true;
    public bool IsShadowOnly { get; private set; }
    public bool IsLabelNear { get; private set; } = true;
    public bool IsLabelShown => IsVisible && IsLabelNear;
    public bool HasActiveAnimation => IsVisible && _mimic != null && _mimic.enabled;
    public bool IsDisposed { get; private set; }

    public VisualCullingComponent(GameObject root, GameObject labelObject = null, bool toggleColliders = false)
    {
        _bodyRenderers = root.GetComponentsInChildren<Renderer>(true);
        _originalShadows = new ShadowCastingMode[_bodyRenderers.Length];
        for (int i = 0; i < _bodyRenderers.Length; i++)
            _originalShadows[i] = _bodyRenderers[i].shadowCastingMode;
        _colliders = toggleColliders ? root.GetComponentsInChildren<Collider>(true) : System.Array.Empty<Collider>();
        _mimic = root.GetComponentInChildren<Mimic>(true);
        _labelObject = labelObject;
    }

    public void SetVisible(bool visible)
    {
        if (IsDisposed) return;
        if (visible)
        {
            if (IsVisible && !IsShadowOnly) return;
            IsVisible = true;
            IsShadowOnly = false;

            for (int i = 0; i < _bodyRenderers.Length; i++)
            {
                Renderer r = _bodyRenderers[i];
                r.shadowCastingMode = _originalShadows[i];
                r.enabled = true;
            }

            for (int i = 0; i < _colliders.Length; i++)
                _colliders[i].enabled = true;

            if (_mimic != null)
                _mimic.enabled = true;

            if (_labelObject != null)
                _labelObject.SetActive(IsLabelShown);
            return;
        }

        if (!IsVisible && !IsShadowOnly) return;
        IsVisible = false;
        IsShadowOnly = false;

        for (int i = 0; i < _bodyRenderers.Length; i++)
            _bodyRenderers[i].enabled = false;

        for (int i = 0; i < _colliders.Length; i++)
            _colliders[i].enabled = false;

        if (_mimic != null)
            _mimic.enabled = false;

        if (_labelObject != null)
            _labelObject.SetActive(false);
    }

    // Keeps shadow casting alive for an off-camera agent while hiding its body, animation updates, and label.
    public void SetShadowOnly(bool active)
    {
        if (IsDisposed) return;
        if (!active)
        {
            SetVisible(false);
            return;
        }
        if (IsShadowOnly && !IsVisible) return;

        IsVisible = false;
        IsShadowOnly = true;

        for (int i = 0; i < _bodyRenderers.Length; i++)
        {
            Renderer r = _bodyRenderers[i];
            bool casts = _originalShadows[i] != ShadowCastingMode.Off;
            r.shadowCastingMode = casts ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.Off;
            r.enabled = casts;
        }

        for (int i = 0; i < _colliders.Length; i++)
            _colliders[i].enabled = false;

        if (_mimic != null)
            _mimic.enabled = false;

        if (_labelObject != null)
            _labelObject.SetActive(false);
    }

    public void SetLabelNear(bool near)
    {
        if (IsDisposed || IsLabelNear == near) return;
        IsLabelNear = near;

        if (_labelObject != null && IsVisible)
            _labelObject.SetActive(near);
    }

    public void Dispose() => IsDisposed = true;
}
