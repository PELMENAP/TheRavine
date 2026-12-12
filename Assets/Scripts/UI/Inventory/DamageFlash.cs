using System;
using LitMotion;
using UnityEngine;
using UnityEngine.UI;

namespace TheRavine.Inventory
{
    public sealed class DamageFlash : IDisposable
    {
        private const float Duration = 0.35f;
        private const float PeakAlpha = 0.22f;

        private static readonly Color Tint = new(0.651f, 0.267f, 0.267f, 1f);

        private readonly GameObject root;
        private readonly CanvasGroup group;
        private readonly Action done;
        private MotionHandle handle;

        public DamageFlash()
        {
            root = new GameObject("DamageFlash");
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 490;

            group = root.AddComponent<CanvasGroup>();
            group.alpha = 0f;
            group.blocksRaycasts = false;
            group.interactable = false;

            var fill = new GameObject("Tint", typeof(RectTransform));
            var rect = (RectTransform)fill.transform;
            rect.SetParent(root.transform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;

            var image = fill.AddComponent<Image>();
            image.color = Tint;
            image.raycastTarget = false;

            done = Hide;
            root.SetActive(false);
        }

        public void Show()
        {
            handle.TryCancel();
            group.alpha = PeakAlpha;
            root.SetActive(true);
            handle = LMotion.Create(PeakAlpha, 0f, Duration)
                .WithEase(Ease.OutQuad)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .WithOnComplete(done)
                .Bind(group, static (alpha, g) => g.alpha = alpha);
        }

        private void Hide()
        {
            handle = default;
            group.alpha = 0f;
            root.SetActive(false);
        }

        public void Dispose()
        {
            handle.TryCancel();
            if (root != null) UnityEngine.Object.Destroy(root);
        }
    }
}
