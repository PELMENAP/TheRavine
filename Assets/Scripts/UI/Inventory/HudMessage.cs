using System;
using LitMotion;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheRavine.Inventory
{
    public sealed class HudMessage : IDisposable
    {
        private const float FadeFraction = 0.2f;
        private const float FontSize = 18f;
        // Above the hotbar: the body in the middle of the screen stays free.
        private const float ScreenHeight = 0.27f;

        private readonly GameObject root;
        private readonly CanvasGroup group;
        private readonly TextMeshProUGUI label;
        private readonly Action done;
        private MotionHandle handle;

        public bool IsShowing { get; private set; }
        public int Revision { get; private set; }

        public HudMessage()
        {
            root = new GameObject("HudMessage");
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 480;
            var scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;

            group = root.AddComponent<CanvasGroup>();
            group.alpha = 0f;
            group.blocksRaycasts = false;
            group.interactable = false;

            var labelObject = new GameObject("Text", typeof(RectTransform));
            var rect = (RectTransform)labelObject.transform;
            rect.SetParent(root.transform, false);
            rect.anchorMin = new Vector2(0.5f, ScreenHeight);
            rect.anchorMax = new Vector2(0.5f, ScreenHeight);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(720f, 64f);

            label = labelObject.AddComponent<TextMeshProUGUI>();
            label.alignment = TextAlignmentOptions.Center;
            label.fontSize = FontSize;
            label.color = new Color(0.918f, 0.902f, 0.855f, 1f);
            label.richText = false;
            label.raycastTarget = false;

            done = Hide;
            root.SetActive(false);
        }

        // Every line shown is kept in the event log, but for one that only describes what lies in the cells now.
        public void Show(string text, float seconds, bool keep = true)
        {
            if (keep) EventJournal.Add(text, true);
            handle.TryCancel();
            label.text = text;
            group.alpha = 1f;
            root.SetActive(true);
            IsShowing = true;
            Revision++;
            handle = LMotion.Create(0f, 1f, Mathf.Max(seconds, 0.1f))
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .WithOnComplete(done)
                .Bind(group, static (t, g) => g.alpha = t < 1f - FadeFraction ? 1f : (1f - t) / FadeFraction);
        }

        public void Hide()
        {
            handle.TryCancel();
            handle = default;
            IsShowing = false;
            group.alpha = 0f;
            root.SetActive(false);
        }

        public void Dispose()
        {
            handle.TryCancel();
            IsShowing = false;
            if (root != null) UnityEngine.Object.Destroy(root);
        }
    }
}
