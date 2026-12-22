using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TheRavine.Extensions
{
    // One gesture of the library: a drawing of one sample, the name and the sample number.
    // A click shows the next sample and selects the name; the button deletes the sample on show.
    public class GestureEntryItem : MonoBehaviour, IPointerClickHandler
    {
        [SerializeField] private TextMeshProUGUI _nameText;
        [SerializeField] private Button _deleteButton;
        [SerializeField, Min(0f)] private float _previewSize = 44f;

        private readonly List<int> _samples = new();
        private GestureRepository _repository;
        private GesturePreview _preview;
        private Action<string> _onSelect;
        private int _shown;

        public string GestureName { get; private set; }

        public void Initialize(string gestureName, GestureRepository repository, Action<string> onSelect)
        {
            GestureName = gestureName;
            _repository = repository;
            _onSelect = onSelect;
            _nameText.richText = false;
            _deleteButton.onClick.AddListener(HandleDelete);
            CreatePreview();
        }

        // Indices into the repository, never empty. A new sample is put on show.
        public void SetSamples(List<int> samples)
        {
            bool grown = _samples.Count > 0 && samples.Count > _samples.Count;
            _samples.Clear();
            _samples.AddRange(samples);
            _shown = grown ? _samples.Count - 1 : Mathf.Min(_shown, _samples.Count - 1);
            Refresh();
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            _shown = (_shown + 1) % _samples.Count;
            Refresh();
            _onSelect?.Invoke(GestureName);
        }

        private void Refresh()
        {
            _nameText.text = $"{GestureName}  {_shown + 1}/{_samples.Count}";
            _preview.Show(_repository.Entries[_samples[_shown]]);
        }

        private void CreatePreview()
        {
            var holder = new GameObject("Preview", typeof(RectTransform)) { layer = gameObject.layer };
            var rect = (RectTransform)holder.transform;
            rect.SetParent(transform, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 0.5f);
            rect.anchoredPosition = new Vector2(4f, 0f);
            rect.sizeDelta = new Vector2(_previewSize, _previewSize);

            _preview = holder.AddComponent<GesturePreview>();
            _preview.color = _nameText.color;
            _preview.raycastTarget = false;

            Vector4 margin = _nameText.margin;
            margin.x += _previewSize + 4f;
            _nameText.margin = margin;
        }

        private void OnDestroy()
        {
            _deleteButton.onClick.RemoveListener(HandleDelete);
        }

        private void HandleDelete()
        {
            _repository.RemoveAt(_samples[_shown]);
        }
    }
}
