using System.Collections.Generic;
using UnityEngine;

using TheRavine.InventoryElements;

namespace TheRavine.Inventory
{
    public class InventoryTester
    {
        private readonly UIInventorySlot[] uiSlots;
        private EventDrivenInventoryProxy inventoryProxy;
        private readonly InfoManager infoManager;

        public InventoryTester(UIInventorySlot[] uiSlots, InfoManager infoManager, EventDrivenInventoryProxy inventoryProxy)
        {
            this.uiSlots = uiSlots;
            this.infoManager = infoManager;

            this.inventoryProxy = inventoryProxy;
            inventoryProxy.OnInventoryStateChangedEvent += OnInventoryStateChanged;
        }

        public void FillSlots(bool filling) { }

        public void SetDataFromSerializableList(SerializableInventorySlot[] data)
        {
            if (data == null) 
            {
                return;
            }

            for (int i = uiSlots.Length; i < data.Length; i++)
                if (data[i] != null && !data[i].isEmpty)
                    throw new System.IO.InvalidDataException("Saved inventory exceeds the available layout");

            var inventorySlots = new List<InventorySlot>(uiSlots.Length);

            for (int i = 0; i < uiSlots.Length; i++)
            {
                var slot = new InventorySlot(uiSlots[i].Kind);

                if (i < data.Length)
                {
                    var slotData = data[i];
                    if (slotData != null && !slotData.isEmpty && !string.IsNullOrEmpty(slotData.title) && slotData.amount > 0)
                    {
                        var item = infoManager.GetInventoryItem(slotData.title, slotData.amount);
                        if (item == null) throw new System.IO.InvalidDataException("Saved inventory item unavailable");
                        item.state.quality = QualityOf(slotData);
                        slot.SetItem(item);
                    }
                }

                inventorySlots.Add(slot);
            }

            inventoryProxy._inventory.ReplaceSlots(inventorySlots);
            RefreshAllSlots();
        }

        private static ItemQuality QualityOf(SerializableInventorySlot slot)
            => ItemQuality.IsValid(slot.flaw, slot.defect) ? new ItemQuality(slot.flaw, slot.defect) : ItemQuality.Sound;

        public SerializableInventorySlot[] Serialize() => inventoryProxy.GetSerializable();

        public bool SetLegacyData(SerializableInventorySlot[] data)
        {
            if (data == null) return false;
            var kinds = new SlotKind[uiSlots.Length];
            for (int i = 0; i < kinds.Length; i++) kinds[i] = uiSlots[i].Kind;
            var restored = new InventoryModel(kinds);
            for (int i = 0; i < data.Length; i++)
            {
                var slot = data[i];
                if (slot == null) return false;
                if (slot.isEmpty) continue;
                var item = infoManager.GetInventoryItem(slot.title, slot.amount);
                if (item == null) return false;
                item.state.quality = QualityOf(slot);
                if (!restored.TryToAdd(item)) return false;
            }
            inventoryProxy._inventory.ReplaceSlots(new List<InventorySlot>(restored.Slots));
            RefreshAllSlots();
            return true;
        }

        private void OnInventoryStateChanged(object sender)
        {
            RefreshAllSlots();
        }
        private void RefreshAllSlots()
        {
            var slots = inventoryProxy.Slots;
            int count = Mathf.Min(slots.Count, uiSlots.Length);
            for (int i = 0; i < count; i++)
            {
                uiSlots[i].SetSlot(slots[i], i);
                uiSlots[i].Refresh();
            }
        }

        public void Dispose()
        {
            inventoryProxy.OnInventoryStateChangedEvent -= OnInventoryStateChanged;
        }
    }
}
