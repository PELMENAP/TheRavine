using System;
using System.Collections.Generic;
using UnityEngine;

namespace TheRavine.Extensions
{
    public class GestureLibraryView : MonoBehaviour
    {

        [Header("Scroll View")]
        [SerializeField] private RectTransform _content;
        [SerializeField] private GestureEntryItem _itemPrefab;

        private GestureRepository _repository;
        private readonly List<GestureEntryItem> _items = new();
        private readonly List<int> _samples = new();

        public event Action<string> Selected;

        public void Initialize(GestureRepository repository)
        {
            _repository = repository;
            _repository.OnEntryAdded += HandleEntriesChanged;
            _repository.OnEntryRemoved += HandleEntriesChanged;

            Refresh();
        }

        private void OnDestroy()
        {
            if (_repository == null) return;

            _repository.OnEntryAdded -= HandleEntriesChanged;
            _repository.OnEntryRemoved -= HandleEntriesChanged;
        }

        private void HandleEntriesChanged(int index) => Refresh();

        // One row per name; every row gets the current indices of its samples.
        private void Refresh()
        {
            IReadOnlyList<Gesture> entries = _repository.Entries;

            for (int i = 0; i < entries.Count; i++)
            {
                string gestureName = entries[i].Name;
                if (_items.Exists(item => item.GestureName == gestureName)) continue;

                GestureEntryItem added = Instantiate(_itemPrefab, _content);
                added.Initialize(gestureName, _repository, OnSelected);
                _items.Add(added);
            }

            for (int i = _items.Count - 1; i >= 0; i--)
            {
                GestureEntryItem item = _items[i];
                _samples.Clear();
                for (int e = 0; e < entries.Count; e++)
                    if (entries[e].Name == item.GestureName) _samples.Add(e);

                if (_samples.Count > 0)
                {
                    item.SetSamples(_samples);
                    continue;
                }
                _items.RemoveAt(i);
                Destroy(item.gameObject);
            }
        }

        private void OnSelected(string gestureName) => Selected?.Invoke(gestureName);
    }
}
