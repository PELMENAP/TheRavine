using UnityEngine;
using UnityEngine.UIElements;

namespace TheRavine.InventoryElements
{
    public class UIInventorySlot : MonoBehaviour
    {
        public VisualElement View { get; private set; }

        public void Build(VisualElement parent, string zone, string key = null)
        {
            View = UiKit.Box(parent, "inventory-slot");
            View.userData = this;
            View.AddToClassList(zone);
            UiKit.Brackets(View);
            if (_uiInventoryItem == null) _uiInventoryItem = gameObject.AddComponent<UIInventoryItem>();
            _uiInventoryItem.Build(View);
            if (key != null) UiKit.Text(View, key, "inventory-key");
            Refresh();
        }

        public UIInventoryItem _uiInventoryItem;
        public InventorySlot slot { get; private set; }
        public int index;
        [SerializeField] private SlotKind kind = SlotKind.Bag;
        public SlotKind Kind => kind;
        public void SetKind(SlotKind newKind) => kind = newKind;
        public void SetSlot(InventorySlot newSlot, int index)
        {
            slot = newSlot;
            this.index = index;
        }
        public void Refresh()
        {
            if (slot != null)
                _uiInventoryItem.Refresh(slot);
        }
    }
}
