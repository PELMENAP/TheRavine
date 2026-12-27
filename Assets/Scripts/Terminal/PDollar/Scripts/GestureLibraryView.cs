using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace TheRavine.Extensions
{
    public class GestureLibraryView : MonoBehaviour
    {
        private GestureRepository repository;
        private ScrollView list;
        private readonly List<GestureEntryItem.Row> pool = new();
        private readonly HashSet<string> names = new();
        public event Action<string> Selected;

        public void Initialize(GestureRepository source, VisualElement parent)
        {
            repository = source;
            list = UiKit.Scroll(parent);
            repository.OnEntryAdded += Refresh;
            repository.OnEntryRemoved += Refresh;
            Refresh();
        }

        public void Release()
        {
            if (repository == null) return;
            repository.OnEntryAdded -= Refresh;
            repository.OnEntryRemoved -= Refresh;
            repository = null;
        }

        public void Refresh(int index = 0)
        {
            names.Clear();
            int used = 0;
            foreach (Gesture gesture in repository.Entries)
            {
                if (!names.Add(gesture.Name)) continue;
                if (used == pool.Count) pool.Add(new GestureEntryItem.Row(list, repository, name => Selected?.Invoke(name)));
                var row = pool[used++];
                UiKit.Show(row.Root, true);
                row.Bind(gesture.Name);
            }
            for (; used < pool.Count; used++) UiKit.Show(pool[used].Root, false);
        }
    }
}
