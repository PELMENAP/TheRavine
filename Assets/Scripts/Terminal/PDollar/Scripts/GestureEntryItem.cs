using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace TheRavine.Extensions
{
    public sealed class GestureEntryItem : MonoBehaviour
    {
        public sealed class Row
        {
            public readonly VisualElement Root;
            private readonly GesturePreview preview;
            private readonly Button select;
            private readonly GestureRepository repository;
            private readonly List<int> samples = new();
            private int shown;
            private string name;

            public Row(VisualElement parent, GestureRepository repository, Action<string> selected)
            {
                this.repository = repository;
                Root = UiKit.Box(parent, "gesture-row");
                preview = UiKit.Add(Root, new GesturePreview(), "gesture-preview");
                select = UiKit.Press(Root, "", () =>
                {
                    shown = (shown + 1) % samples.Count;
                    Refresh();
                    selected(name);
                });
                select.AddToClassList("ui-grow");
                UiKit.Press(Root, "−", () => repository.RemoveAt(samples[shown]));
            }

            public void Bind(string gestureName)
            {
                int previous = samples.Count;
                samples.Clear();
                for (int i = 0; i < repository.Entries.Count; i++)
                    if (repository.Entries[i].Name == gestureName) samples.Add(i);
                if (name != gestureName) shown = 0;
                else if (samples.Count > previous) shown = samples.Count - 1;
                name = gestureName;
                shown = Math.Min(shown, samples.Count - 1);
                Refresh();
            }

            private void Refresh()
            {
                UiKit.Set(select, $"{name}  {shown + 1}/{samples.Count}");
                preview.Show(repository.Entries[samples[shown]].Points);
            }
        }
    }
}
