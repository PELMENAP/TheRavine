using UnityEngine.UI;
using UnityEngine;
using TMPro;

namespace TheRavine.InventoryElements
{
    public class UIInventoryItem : MonoBehaviour
    {
        public CanvasGroup _canvasGroup;
        public RectTransform _rectTransform;
        [SerializeField] private Image _imageIcon;
        [SerializeField] private TextMeshProUGUI _textAmount;
        // --ravine-ink-secondary, --ravine-signal-refusal
        [SerializeField] private Color flawedIcon = new Color32(163, 160, 148, 255);
        [SerializeField] private Color flawedNotch = new Color32(208, 146, 92, 255);
        [SerializeField, Min(1f)] private float notchSize = 8f;

        private Image notch;
        private Color soundIcon;
        private int shownQuality = ItemQuality.Sound.Key;

        public IInventoryItem item { get; private set; }

        public void Refresh(InventorySlot slot)
        {
            if(_imageIcon == null) return;
            if (slot.isEmpty)
            {
                Cleanup();
                return;
            }
            item = slot.item;
            _imageIcon.sprite = item.info.spriteIcon;
            Mark(slot.quality);
            _imageIcon.gameObject.SetActive(true);
            var textAmountEnabled = slot.amount > 1;
            _textAmount.gameObject.SetActive(textAmountEnabled);
            if (textAmountEnabled) _textAmount.text = $"{slot.amount}";
        }

        // A flawed unit has a duller icon and a notch in the corner; the colours of the image keep every slot in one batch.
        public void Mark(ItemQuality quality)
        {
            int key = quality.Key;
            if (key == shownQuality) return;
            bool wasSound = shownQuality == ItemQuality.Sound.Key;
            shownQuality = key;
            if (wasSound) soundIcon = _imageIcon.color;
            _imageIcon.color = quality.IsSound ? soundIcon : flawedIcon;
            if (notch == null) notch = NewNotch();
            notch.enabled = !quality.IsSound;
        }

        private Image NewNotch()
        {
            var corner = (RectTransform)new GameObject("Flaw", typeof(RectTransform)).transform;
            corner.SetParent(transform, false);
            corner.anchorMin = corner.anchorMax = corner.pivot = Vector2.zero;
            corner.anchoredPosition = new Vector2(notchSize, notchSize);
            corner.sizeDelta = new Vector2(notchSize, notchSize);
            var image = corner.gameObject.AddComponent<Image>();
            image.color = flawedNotch;
            image.raycastTarget = false;
            return image;
        }

        private void Cleanup()
        {
            Mark(ItemQuality.Sound);
            _textAmount.gameObject.SetActive(false);
            _imageIcon.gameObject.SetActive(false);
        }
    }
}