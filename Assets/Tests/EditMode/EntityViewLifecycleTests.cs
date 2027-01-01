using System;
using NUnit.Framework;
using UnityEngine;
using TheRavine.EntityControl;

[Category("Regression")]
public class EntityViewLifecycleTests
{
    private sealed class Probe : IDisposable
    {
        public int Disposed;
        public void Dispose() => Disposed++;
    }

    private sealed class ProbeView : AEntityView
    {
        public readonly System.Collections.Generic.List<Probe> Bound = new();
        private Probe _active;

        protected override void SetupBindings()
        {
            var probe = new Probe();
            Bound.Add(probe);
            _active = probe;
        }

        protected override void Unbind()
        {
            _active?.Dispose();
            _active = null;
        }

        public void Teardown() => OnDestroy();
    }

    private GameObject _go;
    private GameObject _root;
    private GameObject _label;

    [TearDown]
    public void TearDown()
    {
        if (_go != null) UnityEngine.Object.DestroyImmediate(_go);
        if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
    }

    [Test]
    public void RebindingDisposesThePreviousSubscription()
    {
        _go = new GameObject("view");
        var view = _go.AddComponent<ProbeView>();

        view.Initialize(null);
        view.Initialize(null);
        view.Initialize(null);

        Assert.AreEqual(3, view.Bound.Count);
        Assert.AreEqual(1, view.Bound[0].Disposed);
        Assert.AreEqual(1, view.Bound[1].Disposed);
        Assert.AreEqual(0, view.Bound[2].Disposed);
    }

    [Test]
    public void DestroyDisposesTheActiveSubscriptionOnce()
    {
        _go = new GameObject("view");
        var view = _go.AddComponent<ProbeView>();
        view.Initialize(null);

        view.Teardown();
        view.Teardown();

        Assert.AreEqual(1, view.Bound[0].Disposed);
    }

    private VisualCullingComponent MakeCulling()
    {
        _root = new GameObject("agent");
        _label = new GameObject("label");
        _label.transform.SetParent(_root.transform);
        return new VisualCullingComponent(_root, _label);
    }

    [Test]
    public void FarLabelIsHiddenWhileTheAgentStaysVisible()
    {
        var culling = MakeCulling();

        culling.SetLabelNear(false);

        Assert.IsTrue(culling.IsVisible);
        Assert.IsFalse(_label.activeSelf);
        Assert.IsFalse(culling.IsLabelShown);

        culling.SetLabelNear(true);
        Assert.IsTrue(_label.activeSelf);
        Assert.IsTrue(culling.IsLabelShown);
    }

    [Test]
    public void CulledAgentKeepsItsLabelHiddenEvenWhenNear()
    {
        var culling = MakeCulling();

        culling.SetVisible(false);
        culling.SetLabelNear(false);
        culling.SetLabelNear(true);
        Assert.IsFalse(_label.activeSelf);

        culling.SetVisible(true);
        Assert.IsTrue(_label.activeSelf);
    }

    [Test]
    public void ReturningToViewKeepsAFarLabelHidden()
    {
        var culling = MakeCulling();

        culling.SetLabelNear(false);
        culling.SetVisible(false);
        culling.SetVisible(true);

        Assert.IsFalse(_label.activeSelf);
        Assert.IsTrue(culling.IsVisible);
    }

    [Test]
    [Category("Performance")]
    public void LabelNearToggleDoesNotAllocate()
    {
        var culling = MakeCulling();
        bool near = false;
        AllocationAssert.Zero(() =>
        {
            culling.SetLabelNear(near);
            near = !near;
        }, 64, "VisualCullingComponent.SetLabelNear");
    }
}
