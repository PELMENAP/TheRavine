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
        public enum Priority { Hint, World, ActionResult, Danger }
        public static bool MayShow(Priority rank, object inventory) =>
            UiFocus.Free || rank == Priority.ActionResult && UiFocus.Owns(inventory);

        private const int MaxLines = 4;
        private const float FadeFraction = 0.25f;

        private sealed class Entry
        {
            public Label Label;
            public TweenHandle Handle;
            public Action Complete;
            public bool Active;
            public Priority Rank;
            public int Order;
        }

        private readonly UiLayer layer;
        private readonly VisualElement feed;
        private readonly List<Entry> entries = new(MaxLines);
        private int activeCount;

        public object InventoryOwner { private get; set; }
        public bool IsShowing => activeCount > 0;
        public int Revision { get; private set; }

        public HudMessage(VisualElement parent = null)
        {
            if (parent == null)
            {
                layer = new UiLayer("Overlay", 480);
                parent = layer.Root;
            }
            UiFocus.Changed += Hide;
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
        public void Show(string text, float seconds, bool keep = true, Priority rank = Priority.ActionResult)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (keep) EventJournal.Add(text, true);

            if (!MayShow(rank, InventoryOwner)) return;
            Entry slot = PickSlot(text, rank);
            if (slot == null) return;
            slot.Rank = rank;
            slot.Order = Revision;
            bool wasActive = slot.Active;
            slot.Handle.TryCancel();
            slot.Active = true;
            if (!wasActive) activeCount++;

            slot.Label.text = text;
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

        private Entry PickSlot(string text, Priority rank)
        {
            Entry lowest = null, free = null;
            foreach (var item in entries)
            {
                if (!item.Active) { free = item; continue; }
                if (item.Label.text == text) return item.Rank > rank ? null : item;
                if (lowest == null || item.Rank < lowest.Rank || item.Rank == lowest.Rank && item.Order < lowest.Order)
                    lowest = item;
            }
            return free ?? (lowest.Rank <= rank ? lowest : null);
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
            UiFocus.Changed -= Hide;
            feed.RemoveFromHierarchy();
            layer?.Dispose();
        }
    }
}
