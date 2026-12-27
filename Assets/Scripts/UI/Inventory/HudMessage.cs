using System;
using LitMotion;
using UnityEngine;
using UnityEngine.UIElements;

namespace TheRavine.Inventory
{
    public sealed class HudMessage : IDisposable
    {
        private const float FadeFraction = 0.2f;
        private readonly UiLayer layer;
        private readonly Label label;
        private readonly Action done;
        private MotionHandle handle;

        public bool IsShowing { get; private set; }
        public int Revision { get; private set; }

        public HudMessage(VisualElement parent = null)
        {
            if (parent == null)
            {
                layer = new UiLayer("Overlay", 480);
                parent = layer.Root;
            }
            label = UiStyle.Reading(UiKit.Text(parent, "", "hud-message"));
            done = Hide;
            UiKit.Show(label, false);
        }

        // Every line shown is kept in the event log, but for one that only describes what lies in the cells now.
        public void Show(string text, float seconds, bool keep = true)
        {
            if (keep) EventJournal.Add(text, true);
            handle.TryCancel();
            UiKit.Set(label, text);
            label.style.opacity = 1f;
            UiKit.Show(label, true);
            IsShowing = true;
            Revision++;
            handle = LMotion.Create(0f, 1f, Mathf.Max(seconds, 0.1f))
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .WithOnComplete(done)
                .Bind(label, static (t, g) => g.style.opacity = t < 1f - FadeFraction ? 1f : (1f - t) / FadeFraction);
        }

        public void Hide()
        {
            handle.TryCancel();
            handle = default;
            IsShowing = false;
            label.style.opacity = 0f;
            UiKit.Show(label, false);
        }

        public void Dispose()
        {
            handle.TryCancel();
            IsShowing = false;
            label.RemoveFromHierarchy();
            layer?.Dispose();
        }
    }
}
