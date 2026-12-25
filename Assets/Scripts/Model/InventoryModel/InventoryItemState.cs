using System;

[Serializable]
public class InventoryItemState : IInventoryItemState
{
    public int itemAmount;
    public bool isItemEquipped;
    public byte itemFlaw;
    public byte itemDefect;
    public int amount { get => itemAmount; set => itemAmount = value; }
    public bool isEquipped { get => isItemEquipped; set => isItemEquipped = value; }

    public ItemQuality quality
    {
        get => new(itemFlaw, itemDefect);
        set
        {
            itemFlaw = value.Flaw;
            itemDefect = value.Defect;
        }
    }

    public InventoryItemState()
    {
        itemAmount = 0;
        isItemEquipped = false;
    }
}
