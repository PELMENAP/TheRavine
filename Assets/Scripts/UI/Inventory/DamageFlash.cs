using System;
using LitMotion;
using UnityEngine;
using UnityEngine.UIElements;

namespace TheRavine.Inventory
{
    public sealed class DamageFlash : IDisposable
    {
        private const float Duration = 0.35f;
        private const float PeakAlpha = 0.22f;

        private readonly VisualElement root;
        private readonly Action done;
        private MotionHandle handle;

        public DamageFlash(VisualElement parent)
        {
            root = UiKit.Box(parent, "hud-damage");
            root.pickingMode = PickingMode.Ignore;
            done = Hide;
            UiKit.Show(root, false);
        }

        public void Show()
        {
            handle.TryCancel();
            root.style.opacity = PeakAlpha;
            UiKit.Show(root, true);
            handle = LMotion.Create(PeakAlpha, 0f, Duration)
                .WithEase(Ease.OutQuad)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .WithOnComplete(done)
                .Bind(root, static (alpha, g) => g.style.opacity = alpha);
        }

        private void Hide()
        {
            handle = default;
            root.style.opacity = 0f;
            UiKit.Show(root, false);
        }

        public void Dispose()
        {
            handle.TryCancel();
            root.RemoveFromHierarchy();
        }
    }
}
