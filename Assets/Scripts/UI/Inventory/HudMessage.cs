using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace TheRavine.Inventory
{
    // Terminal-style stacked feed in the bottom-left corner: newest entry at the bottom,
    // older lines stay readable without overlapping and each fades out on its own timer.
    public sealed class HudMessage : IDisposable
    {
        private const int MaxLines = 4;
        private const float FadeFraction = 0.25f;

        private sealed class Entry
        {
            public Label Label;
            public TweenHandle Handle;
            public Action Complete;
            public bool Active;
        }

        private readonly UiLayer layer;
        private readonly VisualElement feed;
        private readonly List<Entry> entries = new(MaxLines);
        private int activeCount;

        public bool IsShowing => activeCount > 0;
        public int Revision { get; private set; }

        public HudMessage(VisualElement parent = null)
        {
            if (parent == null)
            {
                layer = new UiLayer("Overlay", 480);
                parent = layer.Root;
            }
            feed = UiKit.Box(parent, "hud-feed");
            feed.pickingMode = PickingMode.Ignore;
            for (int i = 0; i < MaxLines; i++)
            {
                var label = UiStyle.Reading(UiKit.Text(feed, "", "hud-message"));
                label.pickingMode = PickingMode.Ignore;
                UiKit.Show(label, false);
                var entry = new Entry { Label = label };
                entry.Complete = () => HideEntry(entry);
                entries.Add(entry);
            }
        }

        // Every line shown is kept in the event log, but for one that only describes what lies in the cells now.
        public void Show(string text, float seconds, bool keep = true)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (keep) EventJournal.Add(text, true);

            Entry slot = PickSlot();
            bool wasActive = slot.Active;
            slot.Handle.TryCancel();
            slot.Active = true;
            if (!wasActive) activeCount++;

            UiKit.Set(slot.Label, text);
            slot.Label.style.opacity = 1f;
            slot.Label.BringToFront();
            UiKit.Show(slot.Label, true);
            Revision++;

            slot.Handle = RavineTween.Create(0f, 1f, Mathf.Max(seconds, 0.1f))
                .IgnoreTimeScale()
                .WithOnComplete(slot.Complete)
                .Bind(slot.Label, static (t, g) => g.style.opacity = t < 1f - FadeFraction ? 1f : (1f - t) / FadeFraction);
        }

        public void Hide()
        {
            for (int i = 0; i < entries.Count; i++) HideEntry(entries[i]);
        }

        private Entry PickSlot()
        {
            for (int i = 0; i < entries.Count; i++)
                if (!entries[i].Active) return entries[i];

            // All slots busy: reuse the oldest (first child in visual order).
            VisualElement first = feed.childCount > 0 ? feed[0] : null;
            for (int i = 0; i < entries.Count; i++)
                if (entries[i].Label == first) return entries[i];
            return entries[0];
        }

        private void HideEntry(Entry entry)
        {
            if (entry == null) return;
            entry.Handle.TryCancel();
            entry.Handle = default;
            if (entry.Active)
            {
                entry.Active = false;
                activeCount = Mathf.Max(0, activeCount - 1);
            }
            entry.Label.style.opacity = 0f;
            UiKit.Show(entry.Label, false);
        }

        public void Dispose()
        {
            Hide();
            feed.RemoveFromHierarchy();
            layer?.Dispose();
        }
    }
}
